using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary><see cref="IOpenBills"/>: the same bills, mark and activity as the list of bills has (design 8.12.1, 8.12.5).</summary>
internal sealed class OpenBills(IDbContextFactory<AppealsDb> contexts, AppealReads reads, BillRecords bills, IFollowerCounts followers) : IOpenBills
{
    public async Task<IReadOnlyList<OpenBill>> AmongAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        if (billNumbers.Count == 0)
        {
            return [];
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var asked = billNumbers.ToHashSet(StringComparer.Ordinal);
        var active = (await bills.ActiveAsync(db, cancellationToken)).Select(b => b.Number).Where(asked.Contains).ToList();
        var records = await db.BillRecords.AsNoTracking().Where(r => active.Contains(r.BillNumber)).ToDictionaryAsync(r => r.BillNumber, StringComparer.Ordinal, cancellationToken);
        var offered = active.Where(n => !records.TryGetValue(n, out var r) || r.Status == BillRecordStatuses.Open).ToList();
        var states = await reads.RowStatesAsync(db, offered.Select(n => records.GetValueOrDefault(n)).OfType<BillRecord>().ToList(), cancellationToken);
        var following = await followers.BillsAsync(offered, cancellationToken);
        return offered.Select(n =>
        {
            var record = records.GetValueOrDefault(n);
            var state = states.Of(record);
            return new OpenBill(
                n, record is not null && AppealReads.BroadInterestOf(record) is not null, BillListRules.Activity(state.Counts.Total, state.Arguments, following.GetValueOrDefault(n)));
        }).ToList();
    }
}
