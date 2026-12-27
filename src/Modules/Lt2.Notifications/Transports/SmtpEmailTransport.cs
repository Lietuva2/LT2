using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using Lt2.Notifications.Outbox;

namespace Lt2.Notifications.Transports;

internal sealed class SmtpOptions
{
    public const string Section = "Email:Smtp";

    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 1025;

    /// <summary><c>None</c> (local Mailpit), <c>StartTls</c> or <c>SslOnConnect</c>.</summary>
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.None;

    public string? UserName { get; set; }

    public string? Password { get; set; }

    public string FromAddress { get; set; } = "prisijungimas@lt2.localhost";

    public string FromName { get; set; } = "Lietuva 2.0";
}

/// <summary>
/// The MP stream (design 8.19.3): its own sender address (<c>Email:Mp:FromAddress</c>) and, when <c>Email:Mp:Smtp:Host</c> is
/// set, its own SMTP account (<c>Email:Mp:Smtp</c>); otherwise the common account. Deployment configuration, like the rest of
/// <c>Email</c>.
/// </summary>
internal sealed class MpStreamOptions
{
    public const string Section = "Email:Mp";

    public string FromAddress { get; set; } = "suvestines@lt2.localhost";

    public string FromName { get; set; } = "Lietuva 2.0";

    public SmtpOptions? Smtp { get; set; }
}

/// <summary>
/// The notices stream (design 8.19.3): everything to members and the team that is not a code or an account-security email, from
/// its own sender address (<c>Email:Notices:FromAddress</c>) and, when <c>Email:Notices:Smtp:Host</c> is set, its own SMTP account
/// (<c>Email:Notices:Smtp</c>); otherwise the common account. A flood of notices then cannot stop sign-in codes.
/// </summary>
internal sealed class NoticesStreamOptions
{
    public const string Section = "Email:Notices";

    public string FromAddress { get; set; } = "pranesimai@lt2.localhost";

    public string FromName { get; set; } = "Lietuva 2.0";

    public SmtpOptions? Smtp { get; set; }
}

/// <summary>
/// The alerts stream (design 9.4): from its own sender address (<c>Email:Alerts:FromAddress</c>) and, when
/// <c>Email:Alerts:Smtp:Host</c> is set, over its own SMTP account (<c>Email:Alerts:Smtp</c>); otherwise the common account, where
/// an alert that emails have stopped waits with them.
/// </summary>
internal sealed class AlertsStreamOptions
{
    public const string Section = "Email:Alerts";

    public string FromAddress { get; set; } = "ispejimai@lt2.localhost";

    public string FromName { get; set; } = "Lietuva 2.0";

    public SmtpOptions? Smtp { get; set; }
}

/// <summary>
/// Sends email over SMTP with MailKit. Locally this delivers to the Mailpit container. A connection (the dispatcher keeps one
/// from batch to batch while messages are due) holds one SMTP connection per account, made when its first message is sent and
/// made again, once, if the server dropped it; notices, MP mail and alerts go on their own streams (design 8.19.3) with their own
/// sender address, over the common account's connection unless they have an account of their own.
/// </summary>
internal sealed class SmtpEmailTransport(
    IOptions<SmtpOptions> options, IOptions<MpStreamOptions> mp, IOptions<NoticesStreamOptions> notices, IOptions<AlertsStreamOptions> alerts) : IEmailTransport
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        await using var connection = new AccountConnections(options.Value, mp.Value, notices.Value, alerts.Value);
        await connection.SendAsync(message, cancellationToken);
    }

    public Task<IEmailConnection> ConnectAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IEmailConnection>(new AccountConnections(options.Value, mp.Value, notices.Value, alerts.Value));

    /// <summary>
    /// One SMTP connection per account, made on first use: the streams that fall back to the common account share its connection,
    /// so a sender never has two open to one account (the provider limits them), each stream with its own sender address.
    /// </summary>
    private sealed class AccountConnections(SmtpOptions common, MpStreamOptions mp, NoticesStreamOptions notices, AlertsStreamOptions alerts) : IEmailConnection
    {
        private SmtpConnection? _common;
        private SmtpConnection? _notices;
        private SmtpConnection? _mp;
        private SmtpConnection? _alerts;

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(message);
            return message.Stream switch
            {
                EmailStreams.Mp => Of(mp.Smtp, ref _mp).SendAsync(message, mp.FromName, mp.FromAddress, cancellationToken),
                EmailStreams.Notices => Of(notices.Smtp, ref _notices).SendAsync(message, notices.FromName, notices.FromAddress, cancellationToken),
                EmailStreams.Alerts => Of(alerts.Smtp, ref _alerts).SendAsync(message, alerts.FromName, alerts.FromAddress, cancellationToken),
                _ => Common().SendAsync(message, common.FromName, common.FromAddress, cancellationToken),
            };
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var connection in new[] { _common, _notices, _mp, _alerts })
            {
                if (connection is not null)
                {
                    await connection.DisposeAsync();
                }
            }
        }

        private SmtpConnection Common() => _common ??= new SmtpConnection(common);

        /// <summary>The connection to a stream's own SMTP account when its host is set, else the common one.</summary>
        private SmtpConnection Of(SmtpOptions? own, ref SmtpConnection? connection) =>
            string.IsNullOrWhiteSpace(own?.Host) ? Common() : connection ??= new SmtpConnection(own);
    }

    private sealed class SmtpConnection(SmtpOptions settings) : IAsyncDisposable
    {
        private readonly SmtpClient _client = new();

        public async Task SendAsync(EmailMessage message, string fromName, string fromAddress, CancellationToken cancellationToken)
        {
            using var mime = new MimeMessage();
            mime.From.Add(new MailboxAddress(fromName, fromAddress));
            mime.To.Add(MailboxAddress.Parse(message.To));
            mime.Subject = message.Subject;
            foreach (var (name, value) in message.Headers ?? new Dictionary<string, string>())
            {
                mime.Headers.Add(name, value);
            }

            mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();

            var kept = _client.IsConnected;
            if (!kept)
            {
                await ConnectAsync(cancellationToken);
            }

            try
            {
                await _client.SendAsync(new SmtpSendRequest(mime), cancellationToken);
            }
            catch (Exception ex) when (kept && Dropped(ex))
            {
                // The server closed a connection kept from earlier messages (an idle timeout, a cap on messages a connection):
                // connect again, once. A drop before the server's last reply could mean it took the message; it is then sent
                // twice, as it would be by the outbox's retry.
                await CloseAsync();
                await ConnectAsync(cancellationToken);
                await _client.SendAsync(new SmtpSendRequest(mime), cancellationToken);
            }
        }

        /// <summary>A failure that says the connection is gone, not that the server refused anything.</summary>
        private static bool Dropped(Exception error) =>
            error is MailKit.ServiceNotConnectedException or MailKit.Net.Smtp.SmtpProtocolException or IOException;

        private async Task ConnectAsync(CancellationToken cancellationToken)
        {
            await _client.ConnectAsync(settings.Host, settings.Port, settings.Security, cancellationToken);
            if (!string.IsNullOrEmpty(settings.UserName))
            {
                await _client.AuthenticateAsync(settings.UserName, settings.Password ?? "", cancellationToken);
            }
        }

        private async Task CloseAsync()
        {
            if (_client.IsConnected)
            {
                try
                {
                    await _client.DisconnectAsync(quit: true);
                }
#pragma warning disable CA1031 // Saying goodbye to a server that already went away changes nothing.
                catch (Exception ex) when (ex is IOException or MailKit.ProtocolException or MailKit.CommandException)
#pragma warning restore CA1031
                {
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await CloseAsync();
            _client.Dispose();
        }
    }
}

/// <summary>The default <see cref="IEmailConnection"/>: each message on its own, through <see cref="IEmailTransport.SendAsync"/>.</summary>
internal sealed class MessageByMessage(IEmailTransport transport) : IEmailConnection
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) => transport.SendAsync(message, cancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
