using Lt2.SharedKernel;
using Microsoft.Extensions.Caching.Memory;

namespace Lt2.Notifications.Follows;

/// <summary>An open bill with what happened on it lately, and what its place among the others depends on.</summary>
internal sealed record ActiveBill(BillFeedEntry<NewsItem> Entry, OpenBill Open);

/// <summary>
/// What happened lately on the open bills, for under a member's own news (design 8.35.1): public and the same for everyone, so it is read once a minute for
/// all of them. Which of it one member gets is <see cref="FeedRules.NotOwn"/>'s.
/// </summary>
internal sealed class ActiveBills(BillEvents events, IBillCatalogue bills, IOpenBills open, IMemoryCache cache, TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>The cache entry's key; a test removes it to read afresh without waiting.</summary>
    public const string CacheKey = "news:active-bills";

    /// <summary>One reading at a time: the others that come when it has expired wait for it and take its answer.</summary>
    private static readonly SemaphoreSlim Reading = new(1, 1);

    /// <summary>In the order of <see cref="FeedRules.Active"/>.</summary>
    public async Task<IReadOnlyList<ActiveBill>> NewestAsync(CancellationToken ct)
    {
        if (cache.TryGetValue(CacheKey, out IReadOnlyList<ActiveBill>? kept))
        {
            return kept!;
        }

        await Reading.WaitAsync(ct);
        try
        {
            return cache.TryGetValue(CacheKey, out kept) ? kept! : cache.Set(CacheKey, await ReadAsync(ct), Lifetime);
        }
        finally
        {
            Reading.Release();
        }
    }

    private async Task<IReadOnlyList<ActiveBill>> ReadAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var since = now - FeedRules.Period;
        var numbers = (await bills.ActiveAsync(ct)).Select(b => b.Number).ToList();
        if (numbers.Count == 0)
        {
            return [];
        }

        var news = await events.OfBillsAsync(numbers, since, now, ct);
        news.AddRange(await events.ResponsesAsync(null, numbers, [], since, now, ct));
        var ordered = FeedRules.Ordered(news, since, now);
        var offered = await open.AmongAsync(ordered.Select(n => n.BillNumber).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), ct);
        return FeedRules.Active(ordered, offered.ToDictionary(b => b.Number, StringComparer.OrdinalIgnoreCase));
    }
}
