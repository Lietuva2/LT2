using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.MpMail;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Lt2.Notifications.Alerts;

/// <summary>
/// Emails that do not go: what <c>/health/email</c> says, but for a silent worker. A worker that is silent sends no alert either,
/// so only the outside monitor can tell of it.
/// </summary>
internal sealed class EmailsStoppedSource(IOutboxHealth outbox) : IAlertSource
{
    public string Kind => AlertKinds.EmailsStopped;

    public async Task<AlertReading> ReadAsync(CancellationToken cancellationToken)
    {
        var stopped = (await outbox.StoppedAsync(cancellationToken)).Where(w => w != EmailAlertCodes.Worker).ToArray();
        return new AlertReading(Kind, stopped.Length > 0 ? AlertStates.Raised : AlertStates.Clear, stopped);
    }
}

/// <summary>The MPs' addresses put on the suppression list by a refusal in the last day (design 8.19.6), beside the emails that went.</summary>
internal sealed class BouncesSource(IDbContextFactory<NotificationsDb> contexts, TimeProvider clock) : IAlertSource
{
    public string Kind => AlertKinds.Bounces;

    public async Task<AlertReading> ReadAsync(CancellationToken cancellationToken)
    {
        var since = clock.GetUtcNow() - AlertRules.BounceWindow;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var bounced = await db.Suppressions.LongCountAsync(s => s.Reason == "bounced" && s.CreatedAt > since, cancellationToken);
        var sent = await db.StreamSends.LongCountAsync(s => s.Stream == MpMailKinds.Stream && s.SentAt > since, cancellationToken);
        return new AlertReading(
            Kind, AlertRules.ManyBounce(bounced, sent) ? AlertStates.Raised : AlertStates.Clear, AlertText.Number(bounced), AlertText.Number(bounced + sent));
    }
}

/// <summary>
/// The runs that read the draft agendas (design 8.4): the watcher and the documents' reader. One that is switched off keeps no
/// record of its runs, so with both off there is nothing to look at, and an alert raised before that ends.
/// </summary>
internal sealed class AgendaFailingSource(IDbContextFactory<NotificationsDb> contexts) : IAlertSource
{
    private static readonly string[] Names = [PulseNames.AgendaWatch, PulseNames.AgendaDocuments];

    public string Kind => AlertKinds.AgendaFailing;

    public async Task<AlertReading> ReadAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var runs = await db.Pulses.AsNoTracking().Where(p => Names.Contains(p.Name)).ToListAsync(cancellationToken);
        return runs.Count == 0
            ? new AlertReading(Kind, AlertStates.Off)
            : AlertRules.FailingSince(runs) is { } since
                ? new AlertReading(Kind, AlertStates.Raised, VilniusTime.Minute(since))
                : new AlertReading(Kind, AlertStates.Clear);
    }
}

/// <summary>The backup script's word that a backup was made; unknown until the first.</summary>
internal sealed class BackupMissedSource(IDbContextFactory<NotificationsDb> contexts, TimeProvider clock) : IAlertSource
{
    public string Kind => AlertKinds.BackupMissed;

    public async Task<AlertReading> ReadAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var pulse = await db.Pulses.AsNoTracking().FirstOrDefaultAsync(p => p.Name == PulseNames.Backup, cancellationToken);
        return pulse?.GoodAt is not { } made
            ? new AlertReading(Kind, AlertStates.Unknown)
            : new AlertReading(Kind, AlertRules.BackupIsLate(made, clock.GetUtcNow()) ? AlertStates.Raised : AlertStates.Clear, VilniusTime.Minute(made));
    }
}

/// <summary>When the certificate the site serves ends; null when it has no public address of its own.</summary>
internal interface ISiteCertificate
{
    Task<DateTimeOffset?> EndsAtAsync(CancellationToken cancellationToken);
}

/// <summary>The certificate of the site's own address (design 9.4), read at most once an hour.</summary>
internal sealed class CertificateSource(ISiteCertificate certificate, TimeProvider clock) : IAlertSource
{
    public string Kind => AlertKinds.Certificate;

    public async Task<AlertReading> ReadAsync(CancellationToken cancellationToken) =>
        await certificate.EndsAtAsync(cancellationToken) is not { } endsAt
            ? new AlertReading(Kind, AlertStates.Unknown)
            : new AlertReading(Kind, AlertRules.EndsSoon(endsAt, clock.GetUtcNow()) ? AlertStates.Raised : AlertStates.Clear, VilniusTime.Minute(endsAt));
}

/// <summary>
/// Reads the certificate by starting a TLS connection to the site's own configured address (<c>Site:Address</c>), and to nothing
/// else. The connection is always refused once the certificate is seen, so nothing is ever sent over one that was not checked.
/// </summary>
internal sealed class SiteCertificate(IOptions<SiteOptions> site, TimeProvider clock) : ISiteCertificate
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(15);

    private (DateTimeOffset ReadAt, DateTimeOffset EndsAt)? _last;

    public async Task<DateTimeOffset?> EndsAtAsync(CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(site.Value.Address, UriKind.Absolute, out var address) || !IsPublic(address))
        {
            return null;
        }

        var now = clock.GetUtcNow();
        if (_last is { } last && now - last.ReadAt < KeepFor)
        {
            return last.EndsAt;
        }

        var endsAt = await ReadAsync(address, cancellationToken);
        if (endsAt is { } read)
        {
            _last = (now, read);
        }

        return endsAt;
    }

    /// <summary>When the certificate served at the address ends; null when it serves none.</summary>
    internal static async Task<DateTimeOffset?> ReadAsync(Uri address, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Within);
        DateTimeOffset? endsAt = null;
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(address.IdnHost, address.Port, timeout.Token);
        await using var tls = new SslStream(tcp.GetStream());
        try
        {
            await tls.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = address.IdnHost,
                    RemoteCertificateValidationCallback = (_, served, _, _) =>
                    {
                        endsAt = served is null ? null : new DateTimeOffset(((System.Security.Cryptography.X509Certificates.X509Certificate2)served).NotAfter);
                        return false;
                    },
                },
                timeout.Token);
        }
        catch (AuthenticationException) when (endsAt is not null)
        {
            // Refused on purpose: only the date was wanted.
        }

        return endsAt?.ToUniversalTime();
    }

    /// <summary>Not this machine: a local stack's own certificate is nobody's to renew.</summary>
    internal static bool IsPublic(Uri address) =>
        address.Scheme == Uri.UriSchemeHttps
        && !address.IsLoopback
        && !address.IdnHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        && !address.IdnHost.EndsWith(".test", StringComparison.OrdinalIgnoreCase);
}
