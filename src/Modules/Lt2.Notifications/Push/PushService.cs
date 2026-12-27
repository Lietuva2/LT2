using System.Data.Common;
using Lt2.Notifications.Infrastructure;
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
    public string? PublicKey => keys.PublicKey;

    public async Task<IReadOnlyList<PushDeviceInfo>> DevicesAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.PushDevices.AsNoTracking().Where(d => d.UserId == userId).OrderBy(d => d.AddedAt).ThenBy(d => d.Id)
            .Select(d => new PushDeviceInfo(d.Id, d.Service, d.AddedAt)).ToListAsync(cancellationToken);
    }

    public async Task<Result<Unit>> AddAsync(Guid userId, string? endpoint, string? p256dh, string? auth, CancellationToken cancellationToken)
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

        if (await participants.FindAsync(userId, cancellationToken) is null)
        {
            return Error.Forbidden("member.required");
        }

        var id = PushRules.DeviceId(endpoint!);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The person's lock for the count, then the browser's: two accounts turning one browser on at once take turns.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))", ["lt2.push:" + userId.ToString("N")], cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))", ["lt2.push.device:" + id], cancellationToken);
        var existing = await db.PushDevices.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (existing is { } same && same.UserId == userId)
        {
            // The same browser again: its keys as they are now, nothing said twice.
            same.P256dh = publicKey!;
            same.Auth = secret!;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result.Ok();
        }

        if (existing is not null)
        {
            // One browser tells one account: another account's device in it, and what waits for that account, are gone.
            await db.PushDevices.Where(d => d.Id == id).ExecuteDeleteAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        var over = await db.PushDevices.Where(d => d.UserId == userId).OrderByDescending(d => d.AddedAt).ThenBy(d => d.Id)
            .Skip(PushRules.MaxDevices - 1).Select(d => d.Id).ToListAsync(cancellationToken);
        if (over.Count > 0)
        {
            await db.PushDevices.Where(d => over.Contains(d.Id)).ExecuteDeleteAsync(cancellationToken);
        }

        var now = clock.GetUtcNow();
        db.PushDevices.Add(new PushDevice { Id = id, UserId = userId, Endpoint = endpoint!, P256dh = publicKey!, Auth = secret!, Service = service, AddedAt = now });
        db.PushMessages.Add(MessageFor(id, notes.Welcome(), keys.Site, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task RemoveAsync(Guid userId, string id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.PushDevices.Where(d => d.UserId == userId && d.Id == id).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>A notification for one device, due at once.</summary>
    public static PushMessage MessageFor(string deviceId, PushNote note, string site, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(note);
        var id = Guid.CreateVersion7(now);
        return new PushMessage
        {
            Id = id,
            DeviceId = deviceId,
            Payload = note.Json(site, id.ToString("N")),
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

        await using var command = new NpgsqlCommand("DELETE FROM notify.push_device WHERE user_id = @user", connection, npgsql);
        command.Parameters.AddWithValue("user", userId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
