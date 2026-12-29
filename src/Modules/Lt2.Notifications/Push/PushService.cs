using System.Data.Common;
using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Outbox;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lt2.Notifications.Push;

/// <summary>
/// The devices a member turned phone notifications on in (design 8.34): seen, added and removed by the person alone. What is sent
/// to them is written by <c>NoticeDelivery</c> and sent by <see cref="PushDispatcher"/>.
/// </summary>
internal sealed class PushService(
    IDbContextFactory<NotificationsDb> contexts, IParticipants participants, PushKeys keys, PushNotes notes, TimeProvider clock) : IPushNotices
{
    /// <summary>One transaction advisory lock, by its key.</summary>
    internal const string LockSql = "SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))";

    /// <summary>The key of one person's lock: their devices are added, renewed, removed and erased one request at a time.</summary>
    internal static string PersonLock(Guid userId) => "lt2.push:" + userId.ToString("N");

    public string? PublicKey => keys.PublicKey;

    public async Task<IReadOnlyList<PushDeviceInfo>> DevicesAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.PushDevices.AsNoTracking().Where(d => d.UserId == userId).OrderBy(d => d.AddedAt).ThenBy(d => d.Id)
            .Select(d => new PushDeviceInfo(d.Id, d.Service, d.AddedAt)).ToListAsync(cancellationToken);
    }

    public async Task<Result<Unit>> AddAsync(
        Guid userId, string? endpoint, string? p256dh, string? auth, string? replaces, CancellationToken cancellationToken)
    {
        if (keys.PublicKey is null)
        {
            return Error.Conflict("push.not-offered");
        }

        if (PushRules.ServiceOf(endpoint) is not { } service)
        {
            return Error.Validation("push.browser-unsupported");
        }

        var publicKey = PushRules.Key(p256dh);
        var secret = PushRules.Key(auth);
        if (!WebPush.AreKeys(publicKey, secret))
        {
            return Error.Validation("push.subscription-invalid");
        }

        var id = PushRules.DeviceId(endpoint!);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The person's lock for the count, then the browser's: two accounts turning one browser on at once take turns.
        await db.Database.ExecuteSqlRawAsync(LockSql, [PersonLock(userId)], cancellationToken);
        await db.Database.ExecuteSqlRawAsync(LockSql, ["lt2.push.device:" + id], cancellationToken);

        // Asked under the person's lock: an account being deleted holds it until it is gone.
        if (await participants.FindAsync(userId, cancellationToken) is null)
        {
            return Error.Forbidden("member.required");
        }

        PushDevice? was = null;
        if (replaces is not null)
        {
            // What waits is moved to the new address, so in turn with whoever takes waiting notifications back (a withdrawn consent):
            // they find a person's by the device it waits for, and would miss one moved while they look. Taken after the person's
            // lock, as the account's deletion takes them.
            await db.Database.ExecuteSqlRawAsync(OutboxWriter.DeliveryLockSql, cancellationToken);

            // A browser telling its new address by itself, not a person turning notifications on: only for a device that is theirs
            // still. One removed meanwhile (a lost phone) stays removed. The row's lock holds off a run writing to it, and a removal.
            was = (await db.PushDevices.FromSqlRaw("SELECT * FROM notify.push_device WHERE id = {0} AND user_id = {1} FOR UPDATE", replaces, userId)
                .AsNoTracking().ToListAsync(cancellationToken)).SingleOrDefault();
            if (was is null)
            {
                return Result.Ok();
            }
        }

        var existing = await db.PushDevices.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (existing is { } same && same.UserId == userId)
        {
            // The same browser again: its keys as they are now, nothing said twice.
            same.P256dh = publicKey!;
            same.Auth = secret!;
            same.RefusedSince = null;
            same.EarlierIds = Earlier(was, same);
            await db.SaveChangesAsync(cancellationToken);
            await ReplaceAsync(db, was, id, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result.Ok();
        }

        if (existing is not null)
        {
            // One browser tells one account: another account's device in it, and what waits for that account, are gone.
            await db.PushDevices.Where(d => d.Id == id).ExecuteDeleteAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        var now = clock.GetUtcNow();
        var device = new PushDevice { Id = id, UserId = userId, Endpoint = endpoint!, P256dh = publicKey!, Auth = secret!, Service = service, AddedAt = was?.AddedAt ?? now, EarlierIds = Earlier(was) };
        if (was is not null)
        {
            // The same browser under another address: the same device to the person, so nothing is said and nothing waiting is lost.
            db.PushDevices.Add(device);
            await db.SaveChangesAsync(cancellationToken);
            await ReplaceAsync(db, was, id, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result.Ok();
        }

        var over = await db.PushDevices.Where(d => d.UserId == userId).OrderByDescending(d => d.AddedAt).ThenBy(d => d.Id)
            .Skip(PushRules.MaxDevices - 1).Select(d => d.Id).ToListAsync(cancellationToken);
        if (over.Count > 0)
        {
            await db.PushDevices.Where(d => over.Contains(d.Id)).ExecuteDeleteAsync(cancellationToken);
        }

        db.PushDevices.Add(device);
        db.PushMessages.Add(MessageFor(id, notes.Welcome(), keys.Site, now, [], welcome: true));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    /// <summary>The ids by which a list opened earlier may still name the device: the one it replaces, and those either had before.</summary>
    private static string[] Earlier(PushDevice? was, PushDevice? now = null)
    {
        var kept = now?.EarlierIds ?? [];
        return was is null || was.Id == now?.Id ? kept : [.. new[] { was.Id }.Concat(was.EarlierIds).Concat(kept).Distinct().Take(PushRules.EarlierIds)];
    }

    /// <summary>The device the browser was goes, and what waited for it waits for the one it is now.</summary>
    private static async Task ReplaceAsync(NotificationsDb db, PushDevice? was, string id, CancellationToken cancellationToken)
    {
        if (was is null || was.Id == id)
        {
            return;
        }

        await db.PushMessages.Where(m => m.DeviceId == was.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.DeviceId, id), cancellationToken);
        await db.PushDevices.Where(d => d.Id == was.Id).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task RemoveAsync(Guid userId, string id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // After a change of the browser's address that is under way, so the device is found under the id it has by then.
        await db.Database.ExecuteSqlRawAsync(LockSql, [PersonLock(userId)], cancellationToken);
        await db.PushDevices.Where(d => d.UserId == userId && (d.Id == id || d.EarlierIds.Contains(id))).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>A notification for one device about the given <paramref name="things"/>, due at once; news outside the hours waits for the morning, a <paramref name="welcome"/> does not.</summary>
    public static PushMessage MessageFor(string deviceId, PushNote note, string site, DateTimeOffset now, IReadOnlyList<OutboxMessage> things, bool welcome = false)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(things);
        var id = Guid.CreateVersion7(now);
        return new PushMessage
        {
            Id = id,
            DeviceId = deviceId,
            Payload = note.Json(site, id.ToString("N")),
            Kinds = things.Select(t => t.Kind).Distinct(StringComparer.Ordinal).ToList(),
            AboutMembers = things.SelectMany(t => t.AboutMembers).Distinct(StringComparer.Ordinal).ToList(),
            Welcome = welcome,
            CreatedAt = now,
            DueAt = now,
            ExpiresAt = now + PushRules.Lifetime,
        };
    }
}

/// <summary>
/// <see cref="IAccountData"/> for the devices (design 8.34): the export says which push service and since when, not the browser's
/// address and keys, which are secrets towards it; all of it goes with the account, with what waits to be sent.
/// </summary>
internal sealed class PushAccountData(IDbContextFactory<NotificationsDb> contexts) : IAccountData
{
    public string Section => "phoneNotices";

    public async Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.PushDevices.AsNoTracking().Where(d => d.UserId == userId).OrderBy(d => d.AddedAt)
            .Select(d => new { service = d.Service, addedAt = d.AddedAt }).ToListAsync(cancellationToken);
    }

    public async Task EraseAsync(Guid userId, DbTransaction transaction, CancellationToken cancellationToken)
    {
        if (transaction is not NpgsqlTransaction { Connection: { } connection } npgsql)
        {
            throw new ArgumentException("Erasing needs a PostgreSQL transaction.", nameof(transaction));
        }

        // The lock first, in a statement of its own: a browser being added or renewed at this moment is then seen by the deletion,
        // and one that comes after finds no account.
        await using (var locked = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", connection, npgsql))
        {
            locked.Parameters.AddWithValue("key", PushService.PersonLock(userId));
            await locked.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = new NpgsqlCommand("DELETE FROM notify.push_device WHERE user_id = @user", connection, npgsql);
        command.Parameters.AddWithValue("user", userId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
