using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// "Tikrintini aprašymai" (design 8.13.3, owner 2026-12-16, 2026-12-22): descriptions a person should read. First those that
/// may be out of date, made or last checked before their Svarstymas, a newer version of the bill or their adopted law reached the site; then the AI
/// texts nobody has read. The descriptions are this module's, the points the Parliament module's
/// (<see cref="IBillCheckpoints"/>); which bills are listed and why is <see cref="DescriptionCheckRules"/>, the order of the AI
/// texts that of "Projektai be aprašymo" (<see cref="UndescribedRules.Order"/>). The first kind is also the queue of the check
/// job (<see cref="DescriptionCheckRun"/>), whose word on a bill still due is shown with it.
/// </summary>
internal sealed class DescriptionCheckReads(
    IDbContextFactory<AppealsDb> contexts, AppealReads reads, IBillCheckpoints checkpoints, IPlannedAgenda agenda, BillAttentionReads attention)
{
    /// <summary>The most bills the list shows, like each of the queue's lists (owner, 2026-11-18).</summary>
    public const int Limit = 100;

    public async Task<DescriptionChecks> ListAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var listed = await ListedAsync(db, cancellationToken);
        var outdated = Outdated(listed);
        var unread = await UnreadAsync(db, listed.Where(l => l.Due is null).ToList(), cancellationToken);
        var shown = outdated.Select(l => (Listed: l, Numbers: (Unread?)null)).Concat(unread.Select(u => (u.Listed, Numbers: (Unread?)u))).Take(Limit).ToList();
        var facts = await reads.BillsAsync(shown.Select(s => s.Listed.Record.BillNumber).ToList(), cancellationToken);
        var attempts = await AttemptsAsync(db, shown.Where(s => s.Listed.Due is not null).Select(s => s.Listed.Record.BillNumber).ToList(), cancellationToken);
        var rows = shown.Select(s =>
        {
            var (record, points, due) = s.Listed;
            var note = Note(due, attempts.GetValueOrDefault(record.BillNumber));
            return new DescriptionCheck(
                facts.GetValueOrDefault(record.BillNumber) ?? new BillFacts(record.BillNumber, record.BillNumber),
                record.PlainTitle,
                record.DescriptionSource ?? DescriptionSources.Moderator,
                record.DescriptionAt,
                record.DescriptionCheckedAt,
                due?.Checkpoint ?? DescriptionCheckpoints.Unread,
                due?.Since,
                points?.ActKind,
                points?.ActNumber,
                points?.ActUrl,
                record.Status == BillRecordStatuses.Closed,
                s.Numbers is { } n ? new UnreadDescription(n.Attention.Asks, n.Attention.Participants, n.Attention.Arguments, n.Attention.Followers, n.Planned) : null,
                note?.Note,
                note?.Findings);
        }).ToList();
        return new DescriptionChecks(rows, listed.Count);
    }

    /// <summary>How many bills the list holds (the tab's count, design 8.3): decided as the list decides, without its rows.</summary>
    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await ListedAsync(db, cancellationToken)).Count;
    }

    /// <summary>A description due a check, for the check job: the record, the bill's points and why it is due.</summary>
    internal sealed record DueCheck(BillRecord Record, BillCheckpoints Points, DescriptionCheckRules.Due Due, DescriptionCheckAttempt? Attempt);

    /// <summary>The descriptions that may be out of date, in the list's order, each with the job's last try.</summary>
    public async Task<IReadOnlyList<DueCheck>> DueAsync(AppealsDb db, CancellationToken cancellationToken)
    {
        var due = Outdated(await ListedAsync(db, cancellationToken));
        var attempts = await AttemptsAsync(db, due.Select(l => l.Record.BillNumber).ToList(), cancellationToken);
        return due.Select(l => new DueCheck(l.Record, l.Points!, l.Due!, attempts.GetValueOrDefault(l.Record.BillNumber))).ToList();
    }

    /// <summary>Why the description of a record is due a check now, or null: the rule of the list, for one record.</summary>
    public async Task<DescriptionCheckRules.Due?> DueAsync(AppealsDb db, BillRecord record, CancellationToken cancellationToken)
    {
        if (record.Description.Length == 0)
        {
            return null;
        }

        var points = await checkpoints.ForBillsAsync([record.BillNumber], cancellationToken);
        return Due(record, points.GetValueOrDefault(record.BillNumber), await AddressedAsync(db, [record], cancellationToken));
    }

    /// <summary>
    /// Whether a description made from a bill's text was compared with a newer one since (<see cref="DescriptionCheckRules.ComparedSince"/>),
    /// for the bill's page: once it was, it stays so (<see cref="BillRecord.DescriptionComparedAt"/>). Most descriptions were not looked at
    /// since they got their address, and are answered by that alone.
    /// </summary>
    public async Task<bool> IsComparedAsync(AppealsDb db, BillRecord record, CancellationToken cancellationToken)
    {
        if (record.DescriptionComparedAt is not null)
        {
            return true;
        }

        if (record.Description.Length == 0
            || (await AddressedAsync(db, [record], cancellationToken)).GetValueOrDefault(record.Id) is not { } at
            || !(DescriptionCheckRules.Later(record.DescriptionAt, record.DescriptionCheckedAt) > at))
        {
            return false;
        }

        return (await checkpoints.ForBillsAsync([record.BillNumber], cancellationToken)).GetValueOrDefault(record.BillNumber) is { } p
            && DescriptionCheckRules.ComparedSince(
                at, record.DescriptionAt, record.DescriptionCheckedAt, p.ConsideredAt, p.ActPublishedOn, p.ActReadAt, VersionsOf(record, p, at));
    }

    /// <summary>After a look at the description, its new day or check already on the record: keeps that it was compared with a newer text, if it was.</summary>
    public async Task KeepComparedAsync(AppealsDb db, BillRecord record, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await IsComparedAsync(db, record, cancellationToken))
        {
            record.DescriptionComparedAt ??= now;
        }
    }

    /// <summary>When each description made from a bill's text was given it (<see cref="DescriptionCheckRules.AddressedAt"/>), from the history; none for another document's.</summary>
    private static async Task<Dictionary<Guid, DateTimeOffset?>> AddressedAsync(AppealsDb db, IReadOnlyCollection<BillRecord> records, CancellationToken cancellationToken)
    {
        var ids = records.Where(r => BillTextAddresses.IsBillText(r.DescriptionUrl)).Select(r => r.Id).ToList();
        return ids.Count == 0
            ? []
            : (await db.Revisions.AsNoTracking()
                .Where(r => r.EntityKind == "record" && r.Field == "description_url" && ids.Contains(r.EntityId))
                .Select(r => new { r.EntityId, r.OldValue, r.NewValue, r.ChangedAt })
                .ToListAsync(cancellationToken))
                .GroupBy(r => r.EntityId)
                .ToDictionary(g => g.Key, g => DescriptionCheckRules.AddressedAt(g.Select(r => (r.OldValue, r.NewValue, r.ChangedAt))));
    }

    private static DescriptionCheckRules.Versions? VersionsOf(BillRecord record, BillCheckpoints points, DateTimeOffset? addressedAt) =>
        points.VersionUrl is { } current ? new(record.DescriptionUrl, addressedAt, current, points.VersionChangedAt) : null;

    /// <summary>Whether the record is still due the very check taken: the same point and, for a published act, the same act.</summary>
    public async Task<bool> IsSameAsync(AppealsDb db, DueCheck taken, BillRecord record, CancellationToken cancellationToken)
    {
        var points = (await checkpoints.ForBillsAsync([record.BillNumber], cancellationToken)).GetValueOrDefault(record.BillNumber);
        return Due(record, points, await AddressedAsync(db, [record], cancellationToken)) == taken.Due && (taken.Due.Checkpoint != DescriptionCheckpoints.Act || points?.ActId == taken.Points.ActId);
    }

    /// <summary>What the check job said of a description still due a check, for the moderators' part beside the description on the bill's page; null when nothing.</summary>
    public async Task<(string Note, string? Findings)?> NoteAsync(AppealsDb db, BillRecord record, CancellationToken cancellationToken)
    {
        var attempt = await db.DescriptionCheckAttempts.AsNoTracking().FirstOrDefaultAsync(a => a.BillNumber == record.BillNumber, cancellationToken);
        return attempt is null ? null : Note(await DueAsync(db, record, cancellationToken), attempt);
    }

    private static (string Note, string? Findings)? Note(DescriptionCheckRules.Due? due, DescriptionCheckAttempt? attempt) =>
        due is not null && DescriptionCheckRules.Note(due, attempt?.Outcome, attempt?.TriedAt) is { } note ? (note, attempt!.Findings) : null;

    private static async Task<Dictionary<string, DescriptionCheckAttempt>> AttemptsAsync(AppealsDb db, List<string> numbers, CancellationToken cancellationToken) =>
        await db.DescriptionCheckAttempts.AsNoTracking()
            .Where(a => numbers.Contains(a.BillNumber))
            .ToDictionaryAsync(a => a.BillNumber, StringComparer.Ordinal, cancellationToken);

    private static IReadOnlyList<Listed> Outdated(IEnumerable<Listed> listed) =>
        DescriptionCheckRules.Order(listed.Where(l => l.Due is not null), l => l.Due!.Since, l => l.Record.BillNumber);

    private static DescriptionCheckRules.Due? Due(BillRecord r, BillCheckpoints? p, Dictionary<Guid, DateTimeOffset?> addressed) =>
        p is null ? null : DescriptionCheckRules.Of(
            r.Status, r.Description, r.DescriptionAt, r.DescriptionCheckedAt, p.ConsideredAt, p.ActPublishedOn, p.ActReadAt, VersionsOf(r, p, addressed.GetValueOrDefault(r.Id)));

    /// <summary>A description on the list: due a check against newer text, or (without <c>Due</c>) an AI text nobody has read.</summary>
    private sealed record Listed(BillRecord Record, BillCheckpoints? Points, DescriptionCheckRules.Due? Due);

    private sealed record Unread(Listed Listed, BillAttention Attention, PlannedDate? Planned);

    /// <summary>The bills on the list, unordered: the one filter of the list and of its count.</summary>
    private async Task<List<Listed>> ListedAsync(AppealsDb db, CancellationToken cancellationToken)
    {
        var described = await db.BillRecords.AsNoTracking().Shown()
            .Where(r => r.Description != "")
            .ToListAsync(cancellationToken);
        var points = await checkpoints.ForBillsAsync(described.Select(r => r.BillNumber).ToList(), cancellationToken);
        var addressed = await AddressedAsync(db, described, cancellationToken);
        return described
            .Select(r =>
            {
                var p = points.GetValueOrDefault(r.BillNumber);
                return new Listed(r, p, Due(r, p, addressed));
            })
            .Where(l => l.Due is not null || DescriptionCheckRules.IsUnread(l.Record.Status, l.Record.Description, l.Record.DescriptionSource))
            .ToList();
    }

    /// <summary>The AI texts nobody has read, those people want most first: the order of "Projektai be aprašymo".</summary>
    private async Task<IReadOnlyList<Unread>> UnreadAsync(AppealsDb db, IReadOnlyList<Listed> unread, CancellationToken cancellationToken)
    {
        var numbers = unread.Select(l => l.Record.BillNumber).ToList();
        var asks = await DescriptionAsks.CountsAsync(db, cancellationToken);
        var numbersOf = await attention.OfAsync(db, unread.ToDictionary(l => l.Record.BillNumber, l => (Guid?)l.Record.Id, StringComparer.Ordinal), asks, cancellationToken);
        var planned = await agenda.ForBillsAsync(numbers, cancellationToken);
        return UndescribedRules.Order(
            unread.Select(l => new Unread(l, numbersOf[l.Record.BillNumber], planned.GetValueOrDefault(l.Record.BillNumber))),
            u => u.Attention.Asks, u => u.Attention.Participants, u => u.Attention.Arguments, u => u.Attention.Followers, u => u.Planned?.Date, u => u.Listed.Record.BillNumber);
    }
}
