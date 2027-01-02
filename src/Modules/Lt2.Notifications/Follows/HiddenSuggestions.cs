using Lt2.Notifications.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// <c>notify.hidden_suggestion</c> (design 8.35.5): a bill the member marked "Man neaktualu" where "Veikla" suggested it, so that it is not suggested to
/// them again. Private: shown to nobody, withheld from the read-only role, exported and deleted with the account. Following the bill takes the mark away.
/// </summary>
internal sealed class HiddenSuggestion
{
    public Guid UserId { get; set; }

    public string BillNumber { get; set; } = "";

    public DateTimeOffset HiddenAt { get; set; }
}

/// <summary>Keeps the bills a member does not want suggested (design 8.35.5). There are no more of them than there are bills.</summary>
internal sealed class HiddenSuggestionStore(IDbContextFactory<NotificationsDb> contexts, IParticipants participants, IBillCatalogue bills, TimeProvider clock)
{
    public async Task<IReadOnlyList<string>> OfMemberAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.HiddenSuggestions.AsNoTracking().Where(h => h.UserId == userId).Select(h => h.BillNumber).ToListAsync(ct);
    }

    /// <summary>Hiding again changes nothing.</summary>
    public async Task<Result<Unit>> HideAsync(Guid userId, string number, CancellationToken ct)
    {
        if (await bills.FindAsync(number.Trim().ToUpperInvariant(), ct) is not { } bill)
        {
            return Error.NotFound("bill.not-found");
        }

        await using var db = await contexts.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))", [NewsSeenStore.PersonLock(userId)], ct);

        // Asked under the person's lock: an account being deleted holds it until it is gone.
        if (await participants.FindAsync(userId, ct) is null)
        {
            return Error.Forbidden("member.required");
        }

        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO notify.hidden_suggestion (user_id, bill_number, hidden_at) VALUES ({0}, {1}, {2}) ON CONFLICT (user_id, bill_number) DO NOTHING",
            [userId, bill.Number, clock.GetUtcNow()], ct);
        await transaction.CommitAsync(ct);
        return Result.Ok();
    }

    public async Task<Result<Unit>> ShowAsync(Guid userId, string number, CancellationToken ct)
    {
        var key = number.Trim().ToUpperInvariant();
        await using var db = await contexts.CreateDbContextAsync(ct);
        await db.HiddenSuggestions.Where(h => h.UserId == userId && h.BillNumber == key).ExecuteDeleteAsync(ct);
        return Result.Ok();
    }
}
