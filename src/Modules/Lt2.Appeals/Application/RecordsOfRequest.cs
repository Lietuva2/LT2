using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// A bill's record (<see cref="AppealReads.FindRecordAsync"/>, untracked) as one request reads it (design 9.5): while the web
/// host renders a bill's page, the module's reads for the page, its islands and the summaries' lines each look the record up,
/// and the first read of each bill serves the others. Scoped, so nothing is kept between requests (in the worker, a job's
/// scope has no request and reads afresh). Only a GET or HEAD request shares its reads: no read of a GET writes a record
/// (a record is created or changed only by a write, <see cref="BillRecords.EnsureAsync"/>); any other request reads afresh
/// each time, so nothing it changed is hidden from what it reads after. The shared read runs on a context of its own with
/// the request's cancellation; each caller waits with its own token and gets its own copy of the row. A read that failed or
/// was cancelled is not kept. A read that changes the record (tracked) never comes here.
/// </summary>
internal sealed class RecordsOfRequest(IDbContextFactory<AppealsDb> contexts, IHttpContextAccessor? accessor)
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, Task<BillRecord?>> reads = new(StringComparer.Ordinal);

    /// <summary>The bill's record (open, closed or hidden), untracked; null while the bill has none.</summary>
    /// <param name="db">The caller's context, read with when the request does not share its reads.</param>
    public async Task<BillRecord?> FindAsync(AppealsDb db, string billNumber, CancellationToken cancellationToken)
    {
        if (accessor?.HttpContext is not { } context || !(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
        {
            return await AppealReads.FindRecordAsync(db, billNumber, tracking: false, cancellationToken);
        }

        var number = AppealReads.NormaliseBillNumber(billNumber);
        Task<BillRecord?> shared;
        lock (gate)
        {
            if (!reads.TryGetValue(number, out shared!) || shared.IsFaulted || shared.IsCanceled)
            {
                shared = ReadAsync(number, context.RequestAborted);
                reads[number] = shared;
            }
        }

        var record = await (cancellationToken.CanBeCanceled ? shared.WaitAsync(cancellationToken) : shared);
        return record?.Copy();
    }

    private async Task<BillRecord?> ReadAsync(string number, CancellationToken aborted)
    {
        await using var db = await contexts.CreateDbContextAsync(aborted);
        return await AppealReads.FindRecordAsync(db, number, tracking: false, aborted);
    }
}
