using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Lt2.Appeals.Application;

/// <summary>
/// <see cref="ISimilarBills"/> (design 8.35.5). The tagged bills are public and the same for everyone, so they are read once a minute for all; whose
/// followed bills they are compared with is neither kept nor logged.
/// </summary>
internal sealed class SimilarBills(IDbContextFactory<AppealsDb> contexts, BillRecords bills, IBillCommittees committees, IMemoryCache cache) : ISimilarBills
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>The cache entry's key; a test removes it to read afresh without waiting.</summary>
    public const string CacheKey = "appeals:tagged-bills";

    /// <param name="ByNumber">Every tagged bill shown, finished ones too: a member may follow one.</param>
    private sealed record Tagged(IReadOnlyDictionary<string, TaggedBill> ByNumber, IReadOnlyList<TaggedBill> Open, IReadOnlyDictionary<string, double> Weights);

    public async Task<IReadOnlyList<SimilarBill>> ToAsync(
        IReadOnlyCollection<string> followed, IReadOnlyCollection<string> except, int take, CancellationToken cancellationToken)
    {
        if (followed.Count == 0)
        {
            return [];
        }

        var all = await cache.GetOrCreateAsync(CacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            return ReadAsync(cancellationToken);
        });
        var own = followed.Select(AppealReads.NormaliseBillNumber).ToHashSet(StringComparer.Ordinal);
        var without = except.Select(AppealReads.NormaliseBillNumber).Concat(own).ToHashSet(StringComparer.Ordinal);
        return SimilarBillRules.Of(own.Select(n => all!.ByNumber.GetValueOrDefault(n)).OfType<TaggedBill>().ToList(), all!.Open, all.Weights, without, take);
    }

    private async Task<Tagged> ReadAsync(CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var rows = await BillTags.Tagged(db).Select(r => new { r.BillNumber, r.Status, r.Tags, r.BroadInterest, r.RelatedBills }).ToListAsync(ct);
        var of = rows.Count == 0 ? new Dictionary<string, BillCommittees>() : await committees.OfAsync(rows.Select(r => r.BillNumber).ToList(), ct);
        var byNumber = rows.ToDictionary(
            r => r.BillNumber,
            r => new TaggedBill(r.BillNumber, r.Tags, r.BroadInterest == true, r.RelatedBills, of.GetValueOrDefault(r.BillNumber)?.Main, of.GetValueOrDefault(r.BillNumber)?.All),
            StringComparer.Ordinal);
        var active = (await bills.ActiveAsync(db, ct)).Select(b => b.Number).ToHashSet(StringComparer.Ordinal);
        var open = rows.Where(r => r.Status == BillRecordStatuses.Open && active.Contains(r.BillNumber)).Select(r => byNumber[r.BillNumber]).ToList();
        return new Tagged(byNumber, open, SimilarBillRules.Weights(byNumber.Values.ToList()));
    }
}
