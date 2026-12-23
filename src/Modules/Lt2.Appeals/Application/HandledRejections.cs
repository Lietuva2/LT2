using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary><see cref="IHandledRejections"/>: a record a moderator reopened (design 8.1 step 6) keeps the rejection it was reopened after.</summary>
internal sealed class HandledRejections(IDbContextFactory<AppealsDb> contexts) : IHandledRejections
{
    public async Task<IReadOnlyDictionary<string, DateTimeOffset>> ReopenedAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        var numbers = billNumbers.Select(AppealReads.NormaliseBillNumber).Distinct().ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // A closed record handled its rejection by closing: that one holds.
        return await db.BillRecords.AsNoTracking()
            .Where(r => numbers.Contains(r.BillNumber) && r.Status != BillRecordStatuses.Closed && r.LastAutomaticRejectionAt != null)
            .ToDictionaryAsync(r => r.BillNumber, r => r.LastAutomaticRejectionAt!.Value, cancellationToken);
    }
}
