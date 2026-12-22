using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// "Tikrintini aprašymai" (design 8.13.3, owner 2026-12-16, 2026-12-22): descriptions a person should read. First those that
/// may be out of date, made or last checked before their Svarstymas or before their adopted law reached the site; then the AI
/// texts nobody has read. The descriptions are this module's, the points the Parliament module's
/// (<see cref="IBillCheckpoints"/>); which bills are listed and why is <see cref="DescriptionCheckRules"/>, the order of the AI
/// texts that of "Projektai be aprašymo" (<see cref="UndescribedRules.Order"/>).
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
        var outdated = DescriptionCheckRules.Order(listed.Where(l => l.Due is not null), l => l.Due!.Since, l => l.Record.BillNumber);
        var unread = await UnreadAsync(db, listed.Where(l => l.Due is null).ToList(), cancellationToken);
        var shown = outdated.Select(l => (Listed: l, Numbers: (Unread?)null)).Concat(unread.Select(u => (u.Listed, Numbers: (Unread?)u))).Take(Limit).ToList();
        var facts = await reads.BillsAsync(shown.Select(s => s.Listed.Record.BillNumber).ToList(), cancellationToken);
        var rows = shown.Select(s =>
        {
            var (record, points, due) = s.Listed;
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
                s.Numbers is { } n ? new UnreadDescription(n.Attention.Asks, n.Attention.Participants, n.Attention.Arguments, n.Attention.Followers, n.Planned) : null);
        }).ToList();
        return new DescriptionChecks(rows, listed.Count);
    }

    /// <summary>How many bills the list holds (the tab's count, design 8.3): decided as the list decides, without its rows.</summary>
    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await ListedAsync(db, cancellationToken)).Count;
    }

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
        return described
            .Select(r =>
            {
                var p = points.GetValueOrDefault(r.BillNumber);
                return new Listed(
                    r,
                    p,
                    p is null ? null : DescriptionCheckRules.Of(r.Status, r.Description, r.DescriptionAt, r.DescriptionCheckedAt, p.ConsideredAt, p.ActPublishedOn, p.ActReadAt));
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
