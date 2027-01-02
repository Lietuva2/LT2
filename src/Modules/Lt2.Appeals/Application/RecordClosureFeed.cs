using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// <see cref="IRecordClosureFeed"/> for the follow emails (design 8.1 step 6, 8.6): the records closed in a window
/// without a final vote, soon after the decision. A record reopened since, or hidden
/// by the moderators, is not closed now and is left out. Nothing about who closed it leaves the module.
/// </summary>
internal sealed class RecordClosureFeed(IDbContextFactory<AppealsDb> contexts) : IRecordClosureFeed
{
    public async Task<IReadOnlyList<RecordClosureFacts>> ClosedAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var closed = await db.BillRecords.AsNoTracking()
            .Where(r => r.Status == BillRecordStatuses.Closed
                && ClosingReasons.WithoutVote.Contains(r.ClosedReason!)
                && r.ClosedAt >= from && r.ClosedAt < to
                && r.ClosedDecidedOn != null && r.ClosedSourceUrl != null)
            .OrderBy(r => r.ClosedAt)
            .Select(r => new { r.BillNumber, r.ClosedReason, r.ClosedDecidedOn, r.ClosedSourceUrl, r.ClosedAt })
            .ToListAsync(cancellationToken);
        return closed.Where(r => RecordClosureFacts.IsNews(r.ClosedDecidedOn!.Value, r.ClosedAt!.Value))
            .Select(r => new RecordClosureFacts(r.BillNumber, r.ClosedReason!, r.ClosedDecidedOn!.Value, r.ClosedSourceUrl!, r.ClosedAt!.Value)).ToList();
    }

    public async Task<IReadOnlySet<string>> ClosedNowAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        var numbers = billNumbers.Select(AppealReads.NormaliseBillNumber).Distinct().ToList();
        if (numbers.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await db.BillRecords.AsNoTracking().Where(r => numbers.Contains(r.BillNumber) && r.Status == BillRecordStatuses.Closed)
            .Select(r => r.BillNumber).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
    }
}
