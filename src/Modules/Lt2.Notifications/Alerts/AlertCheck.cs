using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Templates;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

namespace Lt2.Notifications.Alerts;

/// <summary>
/// Reads every <see cref="IAlertSource"/> and writes, in one transaction, what each alert says now and the emails that calls for
/// (<see cref="AlertRules.Take"/>), to the moderators and administrators who chose that alert. An alert's email takes the place of an earlier one about
/// it still waiting, so after an outage a receiver gets the last word, not a pile.
/// </summary>
internal sealed class AlertCheck(
    IEnumerable<IAlertSource> sources,
    IDbContextFactory<NotificationsDb> contexts,
    IStaffAddresses staff,
    IOutbox outbox,
    IStringLocalizer<EmailTemplates> l,
    TimeProvider clock,
    ILogger<AlertCheck> logger) : IAlertCheck
{
    internal const string LockSql = "SELECT pg_advisory_xact_lock(hashtextextended('lt2.alerts', 0))";

    /// <summary>What a later email to the receiver about the alert takes the place of.</summary>
    internal static string ReplaceKey(string kind, Guid userId) => $"alert:{kind}:{userId:N}";

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var readings = new List<AlertReading>();
        foreach (var source in sources)
        {
            readings.Add(await ReadAsync(source, cancellationToken));
        }

        var addresses = await staff.AddressesByAccountAsync(cancellationToken);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(LockSql, cancellationToken);
        var alerts = await db.Alerts.ToDictionaryAsync(a => a.Kind, cancellationToken);
        var receivers = await db.AlertReceivers.AsNoTracking().OrderBy(r => r.UserId).ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var written = 0;
        foreach (var reading in readings)
        {
            if (!alerts.TryGetValue(reading.Kind, out var alert))
            {
                db.Alerts.Add(alert = new Alert { Kind = reading.Kind });
            }

            // What an over email says of the alert is taken before the alert forgets it.
            var (since, detail) = (alert.Since, alert.Detail);
            if (AlertRules.Take(alert, reading.State, reading.State == AlertStates.Raised ? AlertText.Detail(l, reading) : null, now) is not { } step)
            {
                continue;
            }

            logger.LogWarning("Alert {Kind}: {Step}", alert.Kind, step);
            var email = step == AlertSteps.Over
                ? new AlertEmail("", alert.Kind, step, since, alert.Since, detail ?? "")
                : new AlertEmail("", alert.Kind, step, alert.Since, null, alert.Detail ?? "");
            foreach (var receiver in receivers.Where(r => r.Kinds.Contains(alert.Kind)))
            {
                // A choice made in a role since taken away stays, and sends nothing.
                if (!addresses.TryGetValue(receiver.UserId, out var address))
                {
                    continue;
                }

                var key = ReplaceKey(alert.Kind, receiver.UserId);
                await outbox.WithdrawAsync(key, transaction.GetDbTransaction(), cancellationToken);
                await outbox.EnqueueAsync(
                    OutboxMessage.Create(MessageKinds.AlertEmail, email with { To = address }) with { ReplaceKey = key },
                    transaction.GetDbTransaction(),
                    cancellationToken);
                written++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return written;
    }

    private async Task<AlertReading> ReadAsync(IAlertSource source, CancellationToken cancellationToken)
    {
        try
        {
            return await source.ReadAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // One thing that cannot be looked at must not hide the others.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogWarning(ex, "Alert {Kind} could not be checked", source.Kind);
            return new AlertReading(source.Kind, AlertStates.Unknown);
        }
    }
}

/// <summary>An alert's reading as a sentence, for the email and the staff's page.</summary>
internal static class AlertText
{
    public static string Number(long n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string Detail(IStringLocalizer<EmailTemplates> l, AlertReading reading)
    {
        if (reading.Kind == AlertKinds.EmailsStopped)
        {
            return string.Join(' ', reading.Values.Select(w => l["Alert.Email." + w].Value));
        }

        return reading.Values is [null, ..]
            ? l["Alert.Never." + reading.Kind]
            : l.Format("Alert.Detail." + reading.Kind, [.. reading.Values.Select(object (v) => v ?? "")]);
    }
}
