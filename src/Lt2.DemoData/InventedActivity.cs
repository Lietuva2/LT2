using Lt2.Appeals;
using Lt2.Appeals.Application;
using Lt2.Appeals.Domain;
using Lt2.Notifications.Digests;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.DemoData;

/// <summary>One invented "Man svarbu" mark, with when it was given.</summary>
public sealed record InventedMark(Guid UserId, DateTimeOffset At);

/// <summary>One invented argument on a real bill (the trial, design 8.26.5), with when it was written and its marks.</summary>
public sealed record InventedArgument(Guid AuthorUserId, string Side, string Text, DateTimeOffset At, IReadOnlyList<InventedMark> Marks);

/// <summary>One invented comment under an argument (by its place in <see cref="InventedActivitySpec.Arguments"/>), with its "Sutinku".</summary>
public sealed record InventedComment(Guid Id, int Argument, Guid AuthorUserId, string Text, DateTimeOffset At, IReadOnlyList<Guid> Agreements);

/// <summary>
/// Invented members' activity on one real bill (the trial, design 8.26.5): sides, arguments with marks, comments. Never a
/// description: a real bill's description is a moderator's or the AI's, and stays as it is.
/// </summary>
public sealed record InventedActivitySpec(
    string BillNumber,
    DateTimeOffset OpenedAt,
    IReadOnlyList<InventedPosition> Positions,
    IReadOnlyList<InventedArgument> Arguments,
    IReadOnlyList<InventedComment> Comments);

/// <summary>One bill of an invented past summary, as its numbers were at the summary's time (design 8.26.5, the trial).</summary>
public sealed record InventedSnapshot(
    Guid RecordId,
    string BillNumber,
    int For,
    int ForOlderThan30Days,
    int Against,
    int AgainstOlderThan30Days,
    int ForReasons,
    int AgainstReasons,
    IReadOnlyList<DigestReason> Reasons);

/// <summary>
/// The trial's invented members' activity on real Seimas bills (<c>--demo-activity</c>, design 8.26.5), under its refusals,
/// written through the Appeals module's model under the bill's lock. Only a bill nobody real took part in is touched: every
/// position, argument and comment on it must be by an invented account (an identifier starting with <see cref="IdPrefix"/>).
/// The daily aggregates are the module's own (<see cref="IAppealsMaintenance.AggregateDayAsync"/>).
/// </summary>
public static class InventedActivity
{
    /// <summary>How every invented demonstration account's identifier starts (the fixed identifiers of the demonstration).</summary>
    public const string IdPrefix = "0193b000-";

    /// <summary>
    /// Writes the invented activity on the bill's open record, creating the record (empty description, the default threshold)
    /// when it has none. An open record with no real participant is used as it is, its description untouched; its opening is
    /// moved back to <see cref="InventedActivitySpec.OpenedAt"/> when that is earlier, so the invented sides can have been
    /// taken over weeks. Returns <see cref="InventedRecordOutcome.AlreadyThere"/> when the first invented side is there, and
    /// <see cref="InventedRecordOutcome.BillTaken"/> when a real account took part or the record is not open.
    /// </summary>
    public static async Task<(InventedRecordOutcome Outcome, Guid? RecordId)> AddToBillAsync(
        DemoModules modules, InventedActivitySpec spec, bool newRecordOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Positions.Any(p => !Sides.IsSide(p.Side)) || spec.Arguments.Any(r => !Sides.IsSide(r.Side)))
        {
            throw new ArgumentException("Every side is for or against.", nameof(spec));
        }

        if (spec.Positions.Count == 0)
        {
            throw new ArgumentException("Invented activity has at least one side.", nameof(spec));
        }

        if (spec.Positions.Select(p => p.UserId).Concat(spec.Arguments.Select(a => a.AuthorUserId)).Concat(spec.Comments.Select(c => c.AuthorUserId))
            .Any(id => !IsInvented(id)))
        {
            throw new ArgumentException($"Invented accounts' identifiers start with {IdPrefix}.", nameof(spec));
        }

        await using var scope = modules.Scope();
        await using var db = await InventedRecord.Context(scope, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.BillAsync(db, spec.BillNumber, cancellationToken);
        var existing = await AppealReads.FindRecordAsync(db, spec.BillNumber, tracking: true, cancellationToken);
        if (existing is not null)
        {
            var first = spec.Positions[0].UserId;
            if (await db.Positions.AnyAsync(p => p.RecordId == existing.Id && p.UserId == first, cancellationToken))
            {
                return (InventedRecordOutcome.AlreadyThere, existing.Id);
            }

            var pattern = IdPrefix + "%";
            var real = await db.Positions.AnyAsync(p => p.RecordId == existing.Id && !EF.Functions.Like(p.UserId.ToString(), pattern), cancellationToken)
                || await db.Reasons.AnyAsync(r => r.RecordId == existing.Id && !EF.Functions.Like(r.AuthorUserId.ToString(), pattern), cancellationToken)
                || await db.Comments.AnyAsync(c => c.BillNumber == existing.BillNumber && c.AuthorUserId != null && !EF.Functions.Like(c.AuthorUserId.ToString()!, pattern), cancellationToken);
            if (real || newRecordOnly || existing.Status != BillRecordStatuses.Open)
            {
                return (InventedRecordOutcome.BillTaken, null);
            }
        }

        var published = existing?.PublishedAt ?? existing?.OpenedAt;
        var opened = published is { } p0 && p0 < spec.OpenedAt ? p0 : spec.OpenedAt;
        Guid recordId;
        if (existing is null)
        {
            recordId = Guid.CreateVersion7(spec.OpenedAt);
            db.BillRecords.Add(new BillRecord
            {
                Id = recordId,
                BillNumber = AppealReads.NormaliseBillNumber(spec.BillNumber),
                Description = "",
                Status = BillRecordStatuses.Open,
                OpenedAt = opened,
                PublishedAt = opened,
                ThresholdSetBy = ThresholdSetters.Default,
                ChangedAt = opened,
            });
        }
        else
        {
            recordId = existing.Id;
            existing.OpenedAt = existing.OpenedAt < opened ? existing.OpenedAt : opened;
            existing.PublishedAt = (existing.PublishedAt ?? existing.OpenedAt) < opened ? existing.PublishedAt ?? existing.OpenedAt : opened;
        }

        await db.SaveChangesAsync(cancellationToken);
        await InventedRecord.AddRangeAsync(db, spec.Positions.Select(p =>
        {
            var at = Latest(p.TakenAt ?? opened, opened, p.MemberSince);
            return new Position { RecordId = recordId, UserId = p.UserId, Side = p.Side, CreatedAt = at, ChangedAt = at, MemberSince = p.MemberSince };
        }), cancellationToken);

        var reasonIds = new List<Guid>();
        foreach (var r in spec.Arguments)
        {
            var at = Latest(r.At, opened, opened);
            var reasonId = Guid.CreateVersion7(at);
            reasonIds.Add(reasonId);
            db.Reasons.Add(InventedRecord.PublishedReason(reasonId, recordId, r.Side, r.AuthorUserId, r.Text, at));
            await db.SaveChangesAsync(cancellationToken);

            // Nobody marks their own argument (owner, 2026-11-17), the invented members neither; a mark comes after its argument.
            await InventedRecord.AddRangeAsync(db, r.Marks.Where(m => m.UserId != r.AuthorUserId).DistinctBy(m => m.UserId)
                .Select(m => new Endorsement { ReasonId = reasonId, UserId = m.UserId, RecordId = recordId, CreatedAt = Latest(m.At, at.AddMinutes(1), at) }), cancellationToken);
        }

        foreach (var c in spec.Comments.Where(c => c.Argument >= 0 && c.Argument < reasonIds.Count))
        {
            var at = Latest(c.At, Latest(spec.Arguments[c.Argument].At, opened, opened).AddMinutes(5), opened);
            if (await db.Comments.AnyAsync(x => x.Id == c.Id, cancellationToken))
            {
                continue;
            }

            db.Comments.Add(new Comment
            {
                Id = c.Id,
                TargetKind = CommentKinds.Reason,
                TargetId = reasonIds[c.Argument],
                BillNumber = AppealReads.NormaliseBillNumber(spec.BillNumber),
                SpeaksAs = CommentVoices.Person,
                AuthorUserId = c.AuthorUserId,
                Text = c.Text,
                Status = CommentStatuses.Published,
                CreatedAt = at,
            });
            db.CommentAgreements.AddRange(c.Agreements.Where(a => a != c.AuthorUserId).Distinct()
                .Select(person => new CommentAgreement { CommentId = c.Id, UserId = person, CreatedAt = at.AddHours(3) }));
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (InventedRecordOutcome.Created, recordId);
    }

    /// <summary>
    /// Design 5.3 for the invented records: the daily aggregate of every day from the earliest record's opening to today, by the
    /// module's own daily job (<see cref="IAppealsMaintenance.AggregateDayAsync"/>, which writes every record's day that is due),
    /// so the trend chart has the weeks the invented sides were taken over. Returns the rows written.
    /// </summary>
    public static async Task<int> AggregateDaysAsync(DemoModules modules, IReadOnlyCollection<Guid> recordIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(recordIds);
        await using var scope = modules.Scope();
        DateTimeOffset? earliest;
        await using (var db = await InventedRecord.Context(scope, cancellationToken))
        {
            var ids = recordIds.ToList();
            earliest = await db.BillRecords.AsNoTracking().Where(r => ids.Contains(r.Id) && r.PublishedAt != null).MinAsync(r => r.PublishedAt, cancellationToken);
        }

        if (earliest is not { } from)
        {
            return 0;
        }

        var maintenance = DemoModules.Get<IAppealsMaintenance>(scope);
        var today = VilniusTime.DateOf(modules.Clock.GetUtcNow());
        var written = 0;
        for (var day = VilniusTime.DateOf(from); day <= today; day = day.AddDays(1))
        {
            written += await maintenance.AggregateDayAsync(day, cancellationToken);
        }

        return written;
    }

    /// <summary>
    /// The invented records' numbers as they were at <paramref name="at"/> (design 8.26.5, the trial's invented past
    /// summaries): sides taken before it ("older than 30 days" by <see cref="CountRules.EstablishedBefore"/> at that moment), the
    /// published arguments written before it and, per side, the summary's number of them (<see cref="DigestRules.ReasonsPerSide"/>)
    /// with the most counted marks given before it (only marks of people asking for the argument's side count, design 8.2).
    /// Records with no side yet are left out.
    /// </summary>
    public static async Task<IReadOnlyList<InventedSnapshot>> SnapshotAsync(
        DemoModules modules, IReadOnlyCollection<Guid> recordIds, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(recordIds);
        var ids = recordIds.ToList();
        var established = CountRules.EstablishedBefore(at);
        await using var scope = modules.Scope();
        await using var db = await InventedRecord.Context(scope, cancellationToken);
        var bills = await db.BillRecords.AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.BillNumber, cancellationToken);
        var counts = await db.Positions.AsNoTracking()
            .Where(p => ids.Contains(p.RecordId) && p.CreatedAt < at)
            .GroupBy(p => new { p.RecordId, p.Side })
            .Select(g => new { g.Key.RecordId, g.Key.Side, Total = g.Count(), Older = g.Count(p => p.MemberSince <= established) })
            .ToListAsync(cancellationToken);
        var reasons = await db.Reasons.AsNoTracking()
            .Where(r => ids.Contains(r.RecordId) && r.Status == ReasonStatuses.Published && r.CreatedAt < at)
            .Select(r => new
            {
                r.RecordId,
                r.Side,
                r.Text,
                Marks = db.Endorsements.Count(e => e.ReasonId == r.Id && e.CreatedAt < at
                    && db.Positions.Any(p => p.RecordId == e.RecordId && p.UserId == e.UserId && p.Side == r.Side)),
            })
            .ToListAsync(cancellationToken);

        return counts.Select(c => c.RecordId).Distinct().Select(record =>
            {
                int Count(string side, bool older) => counts.Where(c => c.RecordId == record && c.Side == side).Sum(c => older ? c.Older : c.Total);
                var mine = reasons.Where(r => r.RecordId == record).ToList();
                var top = Sides.All.SelectMany(side => mine.Where(r => r.Side == side).OrderByDescending(r => r.Marks).ThenBy(r => r.Text, StringComparer.Ordinal)
                    .Take(DigestRules.ReasonsPerSide).Select(r => new DigestReason(side, r.Text, r.Marks))).ToList();
                return new InventedSnapshot(
                    record, bills[record], Count(Sides.For, false), Count(Sides.For, true), Count(Sides.Against, false), Count(Sides.Against, true),
                    mine.Count(r => r.Side == Sides.For), mine.Count(r => r.Side == Sides.Against), top);
            })
            .ToList();
    }

    /// <summary>Whether an account's identifier is one of the demonstration's fixed ones.</summary>
    public static bool IsInvented(Guid id) => id.ToString().StartsWith(IdPrefix, StringComparison.Ordinal);

    private static DateTimeOffset Latest(DateTimeOffset a, DateTimeOffset b, DateTimeOffset c) =>
        a > b ? (a > c ? a : c) : (b > c ? b : c);
}
