using Lt2.Notifications.Follows;
using Lt2.Notifications.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Rhythm;

/// <summary>Design 8.24.2 as pure functions: which new arguments on followed bills an email counts.</summary>
internal static class ArgumentCountRules
{
    /// <summary>The bills an email lists at most; the others' arguments come in a later one.</summary>
    public const int Bills = 10;

    /// <summary>From when a follower's email counts a bill's arguments: their last visit to its page that left nothing unseen, or where an earlier email stopped when that is later.</summary>
    public static DateTimeOffset Since(DateTimeOffset lastSeenAt, DateTimeOffset? toldAt) => toldAt is { } told && told > lastSeenAt ? told : lastSeenAt;

    /// <summary>
    /// One person's counts: per followed bill the arguments made public after <see cref="Since"/>, never their own nor one of the <paramref name="seen"/> (design 8.35.4); the bills with the
    /// most first, then by number, at most <see cref="Bills"/> of them, and whether there are more.
    /// </summary>
    public static (IReadOnlyList<(string BillNumber, int Count)> Listed, bool More) Of(
        Guid userId, IEnumerable<Follow> follows, ILookup<string, PublishedArgument> arguments, IReadOnlySet<Guid> seen)
    {
        ArgumentNullException.ThrowIfNull(follows);
        ArgumentNullException.ThrowIfNull(arguments);
        var counted = follows
            .Select(f => (BillNumber: f.Key, Count: arguments[f.Key].Count(a => a.PublishedAt > Since(f.LastSeenAt, f.ArgumentsToldAt) && a.AuthorUserId != userId && !seen.Contains(a.Id))))
            .Where(b => b.Count > 0)
            .OrderByDescending(b => b.Count).ThenBy(b => b.BillNumber, StringComparer.Ordinal)
            .ToList();
        return (counted.Take(Bills).ToList(), counted.Count > Bills);
    }
}

/// <summary>
/// How many arguments are new on the bills a person follows, added to an email that goes to them anyway (design 8.24.2); never a
/// reason for one. Each argument is counted in one email at most: the follow keeps up to when they were counted.
/// </summary>
internal sealed class ArgumentCounts(IBillNews news, IBillCatalogue bills, IReadableTitles titles)
{
    /// <summary>
    /// The counts for the given people, those with none left out, marked as told in <paramref name="db"/>'s transaction. The window
    /// ends <see cref="FollowRules.CommentsMargin"/> before the run, since an argument is stamped before its transaction commits.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, NewArguments>> TakeAsync(NotificationsDb db, IReadOnlyCollection<Guid> people, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var until = now - FollowRules.CommentsMargin;
        var follows = await db.Follows.AsNoTracking().Where(f => f.Kind == FollowKinds.Bill && people.Contains(f.UserId)).ToListAsync(cancellationToken);
        var arguments = (await news.ArgumentsAsync(follows.Select(f => f.Key).Distinct().ToList(), now - FollowRules.EventLookBack, until, cancellationToken))
            .ToLookup(a => a.BillNumber, StringComparer.Ordinal);
        if (arguments.Count == 0)
        {
            return new Dictionary<Guid, NewArguments>();
        }

        var codes = arguments.SelectMany(a => a).ToDictionary(a => NewsCodes.Text(a.Id), a => a.Id);
        var seen = (await db.NewsSeen.AsNoTracking().Where(s => people.Contains(s.UserId) && codes.Keys.Contains(s.Code)).Select(s => new { s.UserId, s.Code }).ToListAsync(cancellationToken))
            .ToLookup(s => s.UserId, s => codes[s.Code]);
        var counts = follows.GroupBy(f => f.UserId).Select(p => (UserId: p.Key, Counted: ArgumentCountRules.Of(p.Key, p, arguments, seen[p.Key].ToHashSet()))).Where(p => p.Counted.Listed.Count > 0).ToList();
        var told = counts.SelectMany(p => p.Counted.Listed.Select(b => (p.UserId, b.BillNumber))).ToList();
        var named = await bills.FindManyAsync(titles, told.Select(t => t.BillNumber).Distinct().ToList(), cancellationToken);

        // A follow being changed right now (its page opened, unfollowed) is passed over rather than waited for: at worst counted once more.
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE notify.follow f SET arguments_told_at = {0}
            FROM (SELECT o.user_id, o.key FROM notify.follow o JOIN unnest({1}, {2}) AS t(user_id, key) ON o.user_id = t.user_id AND o.key = t.key
                  WHERE o.kind = {3} FOR UPDATE OF o SKIP LOCKED) t
            WHERE f.user_id = t.user_id AND f.kind = {3} AND f.key = t.key
            """,
            [until, told.Select(t => t.UserId).ToArray(), told.Select(t => t.BillNumber).ToArray(), FollowKinds.Bill],
            cancellationToken);
        return counts.ToDictionary(
            p => p.UserId,
            p => new NewArguments(
                p.Counted.Listed.Select(b => new NewArgumentsLine(b.BillNumber, named.GetValueOrDefault(b.BillNumber)?.Title ?? b.BillNumber, b.Count, FollowEvents.BillPath(b.BillNumber))).ToList(),
                p.Counted.More));
    }
}
