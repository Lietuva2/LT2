using System.Text.Json;
using Lt2.Notifications.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Lt2.Notifications.Alerts;

/// <summary><see cref="IAlertChoices"/>: a row of <c>notify.alert_receiver</c> per account that chose something.</summary>
internal sealed class AlertChoices(IDbContextFactory<NotificationsDb> contexts, IStaffAddresses staff, IOutbox outbox, IAuditLog audit, TimeProvider clock) : IAlertChoices
{
    public async Task<AlertsInfo> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var alerts = await db.Alerts.AsNoTracking().ToDictionaryAsync(a => a.Kind, cancellationToken);
        var receivers = await db.AlertReceivers.AsNoTracking().ToListAsync(cancellationToken);
        var active = await staff.AddressesByAccountAsync(cancellationToken);
        var received = receivers.Where(r => active.ContainsKey(r.UserId)).SelectMany(r => r.Kinds).ToHashSet();
        return new AlertsInfo(
            [.. AlertKinds.All.Select(k => alerts.TryGetValue(k, out var a)
                ? new AlertInfo(k, a.State, a.Since, a.CheckedAt, a.Detail, received.Contains(k))
                : new AlertInfo(k, AlertStates.Unknown, null, null, null, received.Contains(k)))],
            receivers.FirstOrDefault(r => r.UserId == userId)?.Kinds ?? []);
    }

    public async Task<Result<Unit>> ChooseAsync(IReadOnlyList<string> kinds, StaffActor person, CancellationToken cancellationToken)
    {
        if (AlertRules.Chosen(kinds) is not { } chosen)
        {
            return Error.Validation("alerts.kind-unknown", "kinds");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(AlertCheck.LockSql, cancellationToken);
        var receiver = await db.AlertReceivers.FirstOrDefaultAsync(r => r.UserId == person.UserId, cancellationToken);
        var before = receiver?.Kinds ?? [];
        if (before.SequenceEqual(chosen))
        {
            return Result.Ok();
        }

        foreach (var kind in before.Except(chosen))
        {
            await outbox.WithdrawAsync(AlertCheck.ReplaceKey(kind, person.UserId), transaction.GetDbTransaction(), cancellationToken);
        }

        if (receiver is null)
        {
            db.AlertReceivers.Add(receiver = new AlertReceiver { UserId = person.UserId });
        }

        if (chosen.Length == 0)
        {
            db.AlertReceivers.Remove(receiver);
        }

        (receiver.Kinds, receiver.ChangedAt) = (chosen, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(
            new AuditEntry("alerts.chosen", person.UserId, person.Role, "alerts",
                JsonSerializer.SerializeToElement(new { kinds = chosen }, JsonSerializerOptions.Web), person.IpHash),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<Unit>> TestAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!(await staff.AddressesByAccountAsync(cancellationToken)).TryGetValue(userId, out var address))
        {
            return Error.Forbidden("forbidden");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(AlertCheck.LockSql, cancellationToken);
        var receiver = await db.AlertReceivers.AsNoTracking().FirstOrDefaultAsync(r => r.UserId == userId, cancellationToken);
        var key = $"alert-test:{userId:N}";
        await outbox.WithdrawAsync(key, transaction.GetDbTransaction(), cancellationToken);
        await outbox.EnqueueAsync(
            OutboxMessage.Create(MessageKinds.AlertTestEmail, new AlertTestEmail(address, receiver?.Kinds ?? [])) with { ReplaceKey = key },
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }
}
