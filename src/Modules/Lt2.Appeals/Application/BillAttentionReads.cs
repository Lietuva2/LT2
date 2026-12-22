using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;

namespace Lt2.Appeals.Application;

/// <summary>
/// How much people want a bill described: members' asks (design 8.13.2), participants, published arguments and followers.
/// Only the numbers the bill's page shows, never who.
/// </summary>
internal sealed record BillAttention(int Asks, int Participants, int Arguments, int Followers);

/// <summary>
/// The numbers both of the moderators' lists of descriptions order by (design 8.3): "Projektai be aprašymo"
/// (<see cref="UndescribedBillReads"/>) and the AI texts nobody has read on "Tikrintini aprašymai" (<see cref="DescriptionCheckReads"/>).
/// </summary>
internal sealed class BillAttentionReads(AppealReads reads, IFollowerCounts followers)
{
    /// <summary>Each bill's numbers, by its number; <paramref name="bills"/> holds each bill's record, or null without one.</summary>
    public async Task<IReadOnlyDictionary<string, BillAttention>> OfAsync(
        AppealsDb db, IReadOnlyDictionary<string, Guid?> bills, IReadOnlyDictionary<string, int> asks, CancellationToken cancellationToken)
    {
        var recordIds = bills.Values.OfType<Guid>().ToList();
        var counts = await reads.CountsAsync(db, recordIds, cancellationToken);
        var arguments = await AppealReads.ArgumentCountsAsync(db, recordIds, cancellationToken);
        var following = await followers.BillsAsync(bills.Keys.ToList(), cancellationToken);
        return bills.ToDictionary(
            b => b.Key,
            b => new BillAttention(
                asks.GetValueOrDefault(b.Key),
                b.Value is { } id ? (counts.GetValueOrDefault(id) ?? SideCounts.None).Total : 0,
                b.Value is { } record ? arguments.GetValueOrDefault(record) : 0,
                following.GetValueOrDefault(b.Key)),
            StringComparer.Ordinal);
    }
}
