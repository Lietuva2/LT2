using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Lt2.Appeals.Application;

/// <summary>
/// The daily aggregate (design 5.3 <c>daily_stat</c>): per record and Vilnius day, the counts per side and for accounts
/// older than 30 days at the end of the day, and the share of that day's new positions taken by accounts younger than
/// 30 days. The only source of trends: no per-person history exists. Today's row is rewritten on every run; a finished
/// day's row is written once after the day ends (<see cref="DailyStatRules.ShouldWrite"/>).
/// </summary>
internal sealed class AppealsMaintenance(
    IDbContextFactory<AppealsDb> contexts, AppealReads reads, BillRecords records, IBillCatalogue bills, IAuditLog audit, ISettings settings, TimeProvider clock) : IAppealsMaintenance
{
    public async Task<int> AggregateDayAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var start = VilniusTime.StartOf(day);
        var end = VilniusTime.StartOf(day.AddDays(1));
        var now = clock.GetUtcNow();
        var asOf = end < now ? end : now;
        var established = CountRules.EstablishedBefore(asOf);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var appeals = await db.BillRecords.AsNoTracking().Shown()
            .Where(a => a.PublishedAt != null && a.PublishedAt < end && (a.ClosedAt == null || a.ClosedAt >= start))
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);
        var computed = await db.DailyStats.AsNoTracking()
            .Where(d => d.Day == day && appeals.Contains(d.RecordId))
            .ToDictionaryAsync(d => d.RecordId, d => d.ComputedAt, cancellationToken);
        var due = appeals.Where(id => DailyStatRules.ShouldWrite(end, now, computed.GetValueOrDefault(id))).ToList();
        if (due.Count == 0)
        {
            return 0;
        }

        // One query for every record due, not one per record.
        var rows = await db.Positions.AsNoTracking()
            .Where(p => due.Contains(p.RecordId) && p.CreatedAt < asOf)
            .GroupBy(p => new { p.RecordId, p.Side })
            .Select(g => new
            {
                g.Key.RecordId,
                g.Key.Side,
                Total = g.Count(),
                Older = g.Count(p => p.MemberSince <= established),
                New = g.Count(p => p.CreatedAt >= start),
                NewYoung = g.Count(p => p.CreatedAt >= start && p.MemberSince > established),
            })
            .ToListAsync(cancellationToken);
        var byRecord = rows.ToLookup(r => r.RecordId);
        var stats = due.Select(recordId =>
        {
            var mine = byRecord[recordId].ToList();
            var forRow = mine.FirstOrDefault(r => r.Side == Sides.For);
            var againstRow = mine.FirstOrDefault(r => r.Side == Sides.Against);
            return new
            {
                RecordId = recordId,
                For = forRow?.Total ?? 0,
                Against = againstRow?.Total ?? 0,
                ForOlder = forRow?.Older ?? 0,
                AgainstOlder = againstRow?.Older ?? 0,
                Share = SurgeRules.NewAccountShare(mine.Sum(r => r.New), mine.Sum(r => r.NewYoung)),
            };
        }).ToList();

        // Every due row in one statement, in one transaction: a run writes the whole day or nothing.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO appeals.daily_stat (record_id, day, for_count, against_count, for_older_than30days, against_older_than30days, new_account_share, computed_at)
            SELECT s.record_id, @day, s.for_count, s.against_count, s.for_older, s.against_older, s.share, @now
            FROM unnest(@records, @for, @against, @forOlder, @againstOlder, @share) AS s(record_id, for_count, against_count, for_older, against_older, share)
            ON CONFLICT (record_id, day) DO UPDATE SET
              for_count = EXCLUDED.for_count, against_count = EXCLUDED.against_count,
              for_older_than30days = EXCLUDED.for_older_than30days, against_older_than30days = EXCLUDED.against_older_than30days,
              new_account_share = EXCLUDED.new_account_share, computed_at = EXCLUDED.computed_at
            """,
            [
                new NpgsqlParameter("day", NpgsqlDbType.Date) { Value = day },
                new NpgsqlParameter("now", NpgsqlDbType.TimestampTz) { Value = now },
                new NpgsqlParameter("records", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = stats.Select(s => s.RecordId).ToArray() },
                new NpgsqlParameter("for", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = stats.Select(s => s.For).ToArray() },
                new NpgsqlParameter("against", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = stats.Select(s => s.Against).ToArray() },
                new NpgsqlParameter("forOlder", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = stats.Select(s => s.ForOlder).ToArray() },
                new NpgsqlParameter("againstOlder", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = stats.Select(s => s.AgainstOlder).ToArray() },
                new NpgsqlParameter("share", NpgsqlDbType.Array | NpgsqlDbType.Numeric) { Value = stats.Select(s => s.Share).ToArray() },
            ],
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return due.Count;
    }

    public async Task<int> CloseFinishedAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var open = await db.BillRecords.AsNoTracking().Where(a => a.Status == BillRecordStatuses.Open)
            .Select(a => new { a.Id, a.BillNumber, a.LastAutomaticRejectionAt }).ToListAsync(cancellationToken);
        var rejections = await bills.RejectionsAsync(open.Select(r => r.BillNumber).ToList(), cancellationToken);
        var finals = await bills.FinalVotesAsync(open.Select(r => r.BillNumber).ToList(), cancellationToken);
        var startedAt = clock.GetUtcNow();
        var closed = 0;
        foreach (var candidate in open)
        {
            // A rejection already handled (closed on, or overruled by a reopen) takes no lock; only a final vote can close it now.
            var pending = ClosingRules.IsPendingRejection(candidate.LastAutomaticRejectionAt, rejections.GetValueOrDefault(candidate.BillNumber), startedAt);
            if (!pending && !finals.ContainsKey(candidate.BillNumber))
            {
                continue;
            }

            // Under the bill's lock, as every write to a record (design 6.8).
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await AdvisoryLocks.BillAsync(db, candidate.BillNumber, cancellationToken);
            var record = await db.BillRecords.SingleOrDefaultAsync(a => a.Id == candidate.Id, cancellationToken);
            if (record?.Status != BillRecordStatuses.Open)
            {
                continue;
            }

            var final = await bills.FinalVoteAsync(record.BillNumber, cancellationToken);
            var rejection = final is null ? await records.PendingRejectionAsync(record, record.BillNumber, cancellationToken) : null;
            if (!ClosingRules.ShouldClose(record.Status, final?.VoteId, rejection is not null))
            {
                continue;
            }

            // Frozen now: once the status is closed no side can be taken or changed, and the page shows these numbers.
            var counts = (await reads.CountsAsync(db, [record.Id], cancellationToken))[record.Id];
            var now = clock.GetUtcNow();
            var reason = ClosingReasons.Vote;
            DateOnly? decidedOn = null;
            if (rejection is not null)
            {
                reason = ClosingReasons.Rejected;
                decidedOn = VilniusTime.DateOf(rejection.HeldAt);
                record.LastAutomaticRejectionAt = rejection.HeldAt;
            }

            ClosingRules.Close(record, counts, now, reason, final?.VoteId, decidedOn, rejection?.SourceUrl);
            await db.SaveChangesAsync(cancellationToken);
            var details = rejection is null
                ? System.Text.Json.JsonSerializer.SerializeToElement(new { bill = record.BillNumber, reason, vote = final!.VoteId }, System.Text.Json.JsonSerializerOptions.Web)
                : System.Text.Json.JsonSerializer.SerializeToElement(new { bill = record.BillNumber, reason, vote = rejection.VoteId, decidedOn, sourceUrl = rejection.SourceUrl }, System.Text.Json.JsonSerializerOptions.Web);
            await audit.WriteAsync(
                new AuditEntry("record.closed", null, "system", "record:" + record.Id, details),
                Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(transaction),
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            closed++;
        }

        return closed;
    }

    public async Task<int> CountConfirmedAsync(CancellationToken cancellationToken)
    {
        // Design 6.6: with confirming switched off the numbers are not shown, and are not counted anew either.
        // Read past the cache: this is the worker, and the switch is turned in the web.
        if (await settings.CommittedConfirmedMinimumAsync(cancellationToken) is not { } minimum)
        {
            return 0;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await ConfirmedCounts.CountAsync(db, minimum, cancellationToken);
    }
}
