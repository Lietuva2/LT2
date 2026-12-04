using System.Data.Common;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lt2.Parliament.Infrastructure;

/// <summary><see cref="IPlannedAgenda"/>: the current planned date of bills, the moderator's row first.</summary>
internal sealed class PlannedAgenda(IDbContextFactory<ParliamentDb> contexts, TimeProvider clock) : IPlannedAgenda
{
    public async Task<IReadOnlyDictionary<string, PlannedDate>> ForBillsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken)
    {
        var list = numbers.ToList();
        var today = Today();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // Rows that are gone count for when the date first came: a stage changed on the same day keeps the day's first moment.
        var rows = await db.PlannedItems.AsNoTracking()
            .Where(p => list.Contains(p.BillNumber) && p.PlannedDate >= today)
            .ToListAsync(cancellationToken);
        // A bill's planned date is the first of its days (owner, 2026-12-04): the one a follower needs to hear about first.
        return rows.Where(p => p.GoneAt == null)
            .GroupBy(p => p.BillNumber)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var current = Days(g)[0];
                    var since = rows.Where(r => r.BillNumber == current.BillNumber && r.PlannedDate == current.PlannedDate).Min(r => r.FirstSeen);
                    return ToDate(current) with { Since = since };
                },
                StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<PlannedDate>> BetweenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        // The same order as ForBillsAsync: rows outside the window are left out first, then each bill's days are chosen, so a
        // moderator's row whose date has passed does not hide a newer date from the agenda page. A bill on two days' agendas
        // (svarstymas on Tuesday, priėmimas on Thursday) is on both (owner, 2026-12-04).
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.PlannedItems.AsNoTracking()
            .Where(p => p.GoneAt == null && p.PlannedDate >= from && p.PlannedDate <= to)
            .ToListAsync(cancellationToken);
        return rows.GroupBy(p => p.BillNumber)
            .SelectMany(g => Days(g).Select(day => ToDate(day) with { Position = PositionOf(day, g) }))
            .OrderBy(p => p.Date).ThenBy(p => p.BillNumber, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyDictionary<DateOnly, string>> DayDocumentsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        // Design 8.4, 8.11.1 (owner, 2026-12-04): each entered day's own agenda document, the one its last entry named (an
        // approved day keeps it). One command.
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var entered = await db.AgendaEntries.AsNoTracking()
            .Where(e => e.PlannedDate >= from && e.PlannedDate <= to)
            .Select(e => new { e.PlannedDate, e.SourceUrl, e.EnteredAt })
            .ToListAsync(cancellationToken);
        return entered.GroupBy(e => e.PlannedDate).ToDictionary(g => g.Key, g => g.MaxBy(e => e.EnteredAt)!.SourceUrl);
    }

    public async Task<IReadOnlyList<ApprovedDayChanges>> ApprovedChangesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        // The draft is the day's entered and watched rows in force when the approved agenda first came: those it took off
        // then (gone_at at or after its first row) and any still in force; the approved bills are its rows in force.
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.PlannedItems.AsNoTracking()
            .Where(p => p.PlannedDate >= from && p.PlannedDate <= to && p.Source != PlannedSources.Moderator)
            .Select(p => new { p.BillNumber, p.PlannedDate, p.Source, p.FirstSeen, p.GoneAt })
            .ToListAsync(cancellationToken);
        var changes = new List<ApprovedDayChanges>();
        foreach (var day in rows.GroupBy(r => r.PlannedDate).OrderBy(g => g.Key))
        {
            var approvedRows = day.Where(r => r.Source == PlannedSources.Approved).ToList();
            if (approvedRows.Count == 0)
            {
                continue;
            }

            var since = approvedRows.Min(r => r.FirstSeen);
            var draft = day.Where(r => r.Source is PlannedSources.Entry or PlannedSources.Agenda && (r.GoneAt is null || r.GoneAt >= since))
                .Select(r => r.BillNumber).Distinct().ToList();
            var approved = approvedRows.Where(r => r.GoneAt is null).Select(r => r.BillNumber).Distinct().ToList();
            if (ApprovedAgendaRules.Changes(draft, approved) is { } change)
            {
                changes.Add(new ApprovedDayChanges(day.Key, change.Added, change.Dropped));
            }
        }

        return changes;
    }

    public async Task CorrectAsync(string number, DateOnly date, string? stage, Guid moderatorUserId, string note, DbTransaction transaction, CancellationToken cancellationToken)
    {
        if (transaction is not NpgsqlTransaction { Connection: { } connection } npgsql)
        {
            throw new ArgumentException("A correction needs a PostgreSQL transaction.", nameof(transaction));
        }

        var now = clock.GetUtcNow();
        await using (var gone = new NpgsqlCommand(
            "UPDATE parliament.planned_item SET gone_at = @now WHERE bill_number = @bill AND source = 'moderator' AND gone_at IS NULL", connection, npgsql))
        {
            gone.Parameters.AddWithValue("now", now);
            gone.Parameters.AddWithValue("bill", number);
            await gone.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO parliament.planned_item (id, bill_number, planned_date, stage, source_url, source, first_seen, last_seen, confirmed_by, note)
            VALUES (@id, @bill, @date, @stage, NULL, 'moderator', @now, @now, @by, @note)
            """,
            connection,
            npgsql);
        insert.Parameters.AddWithValue("id", Ids.New(clock));
        insert.Parameters.AddWithValue("bill", number);
        insert.Parameters.AddWithValue("date", date);
        insert.Parameters.AddWithValue("stage", (object?)stage ?? DBNull.Value);
        insert.Parameters.AddWithValue("now", now);
        insert.Parameters.AddWithValue("by", moderatorUserId);
        insert.Parameters.AddWithValue("note", note);
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// The days of one bill, from its rows in force, the earliest first (design 8.4; owner, 2026-12-04: a bill on two days'
    /// agendas is on both). A moderator's row decides alone: its day only. Otherwise each day an approved agenda lists it, and
    /// the days of the source seen last of the entered agenda and the watcher (between them the one seen last wins, so a bill
    /// moved by one is not kept at its old day by the other), on the days no approved agenda decides; within a day the row
    /// seen last. Never empty for rows that are not.
    /// </summary>
    internal static IReadOnlyList<PlannedItem> Days(IEnumerable<PlannedItem> rows)
    {
        var list = rows.ToList();
        if (list.Where(p => p.Source == PlannedSources.Moderator).MaxBy(p => p.LastSeen) is { } corrected)
        {
            return [corrected];
        }

        var approved = list.Where(p => p.Source == PlannedSources.Approved).ToList();
        var approvedDays = approved.Select(p => p.PlannedDate).ToHashSet();
        var drafts = list.Where(p => p.Source != PlannedSources.Approved && !approvedDays.Contains(p.PlannedDate)).ToList();
        var lastSource = drafts.MaxBy(p => p.LastSeen)?.Source;
        return approved.Concat(drafts.Where(p => p.Source == lastSource))
            .GroupBy(p => p.PlannedDate)
            .Select(day => day.MaxBy(p => p.LastSeen)!)
            .OrderBy(p => p.PlannedDate)
            .ToList();
    }

    /// <summary>
    /// The current row's place in its day (design 8.11.1, "The order within a day"): its own, or for a moderator's row, which
    /// has none, the place of the bill's other row of the same day, the one seen last.
    /// </summary>
    internal static int? PositionOf(PlannedItem current, IEnumerable<PlannedItem> rows) =>
        current.Position ?? rows
            .Where(r => r.PlannedDate == current.PlannedDate && r.Position is not null)
            .OrderByDescending(r => r.Source == PlannedSources.Approved)
            .ThenByDescending(r => r.LastSeen)
            .Select(r => r.Position)
            .FirstOrDefault();

    private static PlannedDate ToDate(PlannedItem p) => new(
        p.BillNumber, p.PlannedDate, p.Stage, p.SourceUrl, p.Source == PlannedSources.Moderator, p.Source == PlannedSources.Entry, p.Source == PlannedSources.Approved);

    private DateOnly Today() => VilniusTime.Today(clock);
}
