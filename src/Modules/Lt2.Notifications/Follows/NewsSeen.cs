using Lt2.Notifications.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// <c>notify.news_seen</c> (design 8.35.4): one piece of news that stood on a member's screen, in "Naujienos" or on its bill's page, by its code
/// (<see cref="NewsCodes"/>), which names nothing by itself. Private: shown to nobody, withheld from the read-only role, exported and deleted with the
/// account, and deleted after <see cref="NewsSeenRules.Kept"/>, when the news itself is gone from the page.
/// </summary>
internal sealed class NewsSeen
{
    public Guid UserId { get; set; }

    public Guid Code { get; set; }

    public DateTimeOffset SeenAt { get; set; }
}

/// <summary>
/// The code of a piece of news (design 8.35.4): half a SHA-256 of what it is, the same on "Naujienos" and in the follow emails' records
/// (<see cref="BillEvent"/>), so an email can leave out what the person has seen. A text is itself wherever it is told of.
/// </summary>
internal static class NewsCodes
{
    public static Guid Of(BillEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return e.Kind is BillEventKinds.Statement or BillEventKinds.Member ? Text(Guid.Parse(e.Key)) : Of(e.Kind, e.BillNumber, e.Key);
    }

    /// <param name="kind">One of <see cref="BillEventKinds"/>, with the key its event has (<see cref="FollowRules"/>).</param>
    public static Guid Of(string kind, string billNumber, string key) => SeenTexts.Hash($"{kind}|{billNumber.ToUpperInvariant()}|{key}");

    /// <summary>An argument, a comment or an organisation's position.</summary>
    public static Guid Text(Guid id) => SeenTexts.CodeOf(id);
}

/// <summary>Design 8.35.4 as pure functions.</summary>
internal static class NewsSeenRules
{
    /// <summary>As long as the news stand on the page (<see cref="FeedRules.Period"/>): they are seen after they happen, so none outlives its record.</summary>
    public static readonly TimeSpan Kept = FeedRules.Period;

    /// <summary>The records one account may have; what comes beyond them is not kept, since nobody has that much news in the period.</summary>
    public const int MostKept = 5000;

    /// <summary>How long the links of one visit keep its marks; a page opened later from the same address is a new visit.</summary>
    public static readonly TimeSpan Visit = TimeSpan.FromHours(1);

    /// <summary>When the visit began: what a link of the page says, or now, in whole milliseconds as the address has it.</summary>
    public static DateTimeOffset VisitOf(DateTimeOffset? asked, DateTimeOffset now) =>
        asked is { } at && at <= now && at > now - Visit ? at : DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds());

    /// <summary>What was seen before the visit: what stands on the screen during it keeps its mark until the next one.</summary>
    public static IReadOnlySet<Guid> Before(IReadOnlyDictionary<Guid, DateTimeOffset> seen, DateTimeOffset visit) =>
        seen.Where(s => s.Value < visit).Select(s => s.Key).ToHashSet();

    /// <summary>
    /// Whether "Neskaityta" stands beside a piece of news: none of it has been seen, and something else has. On the first visit everything
    /// would have it, which would say nothing.
    /// </summary>
    public static bool IsNew(IReadOnlyCollection<Guid> codes, IReadOnlySet<Guid> seen)
    {
        ArgumentNullException.ThrowIfNull(seen);
        return seen.Count > 0 && IsUnseen(codes, seen);
    }

    /// <summary>Whether any of it is still unseen: proposals registered later the same day join the news that was there.</summary>
    public static bool IsUnseen(IReadOnlyCollection<Guid> codes, IReadOnlySet<Guid> seen) => codes.Any(c => !seen.Contains(c));
}

/// <summary>Keeps what a member has seen in "Naujienos" (design 8.35.4).</summary>
internal sealed class NewsSeenStore(IDbContextFactory<NotificationsDb> contexts, TimeProvider clock)
{
    /// <summary>What the member has seen, and when.</summary>
    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> OfMemberAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.NewsSeen.AsNoTracking().Where(s => s.UserId == userId).ToDictionaryAsync(s => s.Code, s => s.SeenAt, ct);
    }

    /// <summary>A code already kept gets the later moment, for a text changed since it was first seen; the codes are not checked against the news, since only the person's own page reads them.</summary>
    public async Task KeepAsync(Guid userId, IReadOnlyCollection<Guid> codes, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))", ["lt2.news.seen:" + userId.ToString("N")], ct);
        var room = NewsSeenRules.MostKept - await db.NewsSeen.CountAsync(s => s.UserId == userId, ct);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO notify.news_seen (user_id, code, seen_at) SELECT {0}, c, {1} FROM unnest({2}) AS c ON CONFLICT (user_id, code) DO UPDATE SET seen_at = greatest(notify.news_seen.seen_at, excluded.seen_at)",
            [userId, clock.GetUtcNow(), codes.Distinct().Take(Math.Max(room, 0)).ToArray()], ct);
        await transaction.CommitAsync(ct);
    }
}
