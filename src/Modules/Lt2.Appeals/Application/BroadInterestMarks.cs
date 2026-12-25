using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary><see cref="IBroadInterestMarks"/>, and the one reading of the mark "Aktualus daugeliui" (design 8.13.4) within the module.</summary>
internal sealed class BroadInterestMarks(IDbContextFactory<AppealsDb> contexts) : IBroadInterestMarks
{
    public async Task<IReadOnlySet<string>> MarkedAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await OfAsync(db, cancellationToken);
    }

    /// <summary>The bills whose page shows the mark.</summary>
    public static async Task<HashSet<string>> OfAsync(AppealsDb db, CancellationToken cancellationToken) =>
        (await db.BillRecords
            .Where(r => r.BroadInterest == true && r.Description != "" && r.Status != BillRecordStatuses.Rejected)
            .Select(r => r.BillNumber)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
}
