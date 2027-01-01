using Lt2.SharedKernel;
using Microsoft.Extensions.Caching.Memory;

namespace Lt2.Notifications.Follows;

/// <summary>
/// What happened lately on the open bills, for under a member's own news (design 8.35.1): public and the same for everyone, so it is read once a minute for
/// all of them. Which of it one member gets is <see cref="FeedRules.NotOwn"/>'s.
/// </summary>
internal sealed class ActiveBills(BillEvents events, IBillCatalogue bills, IOpenBills open, IMemoryCache cache, TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>The cache entry's key; a test removes it to read afresh without waiting.</summary>
    public const string CacheKey = "news:active-bills";

    /// <summary>In the order of <see cref="FeedRules.Active"/>.</summary>
    public async Task<IReadOnlyList<BillFeedEntry<NewsItem>>> NewestAsync(CancellationToken ct) => (await cache.GetOrCreateAsync(CacheKey, entry =>
    {
        entry.AbsoluteExpirationRelativeToNow = Lifetime;
        return ReadAsync(ct);
    }))!;

    private async Task<IReadOnlyList<BillFeedEntry<NewsItem>>> ReadAsync(CancellationToken ct)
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
