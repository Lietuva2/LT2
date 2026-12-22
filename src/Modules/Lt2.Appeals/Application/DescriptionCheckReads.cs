using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// "Tikrintini aprašymai" (design 8.13.3, owner 2026-12-16): bills whose description was made or last checked before their
/// Svarstymas or before their adopted law reached the site. The descriptions are this module's, the points the Parliament
/// module's (<see cref="IBillCheckpoints"/>); which bills are due and their order is <see cref="DescriptionCheckRules"/>.
/// </summary>
internal sealed class DescriptionCheckReads(IDbContextFactory<AppealsDb> contexts, AppealReads reads, IBillCheckpoints checkpoints)
{
    /// <summary>The most bills the list shows, like each of the queue's lists (owner, 2026-11-18).</summary>
    public const int Limit = 100;

    public async Task<DescriptionChecks> ListAsync(CancellationToken cancellationToken)
    {
        var due = await DueAsync(cancellationToken);
        var shown = due.Take(Limit).ToList();
        var facts = await reads.BillsAsync(shown.Select(d => d.Record.BillNumber).ToList(), cancellationToken);
        var rows = shown.Select(d => new DescriptionCheck(
            facts.GetValueOrDefault(d.Record.BillNumber) ?? new BillFacts(d.Record.BillNumber, d.Record.BillNumber),
            d.Record.PlainTitle,
            d.Record.DescriptionSource ?? DescriptionSources.Moderator,
            d.Record.DescriptionAt,
            d.Record.DescriptionCheckedAt,
            d.Due.Checkpoint,
            d.Due.Since,
            d.Points.ActKind,
            d.Points.ActNumber,
            d.Points.ActUrl,
            d.Record.Status == BillRecordStatuses.Closed)).ToList();
        return new DescriptionChecks(rows, due.Count);
    }

    /// <summary>How many bills the list holds (the tab's count, design 8.3): decided as the list decides, without its rows.</summary>
    public async Task<int> CountAsync(CancellationToken cancellationToken) => (await DueAsync(cancellationToken)).Count;

    private sealed record Listed(BillRecord Record, BillCheckpoints Points, DescriptionCheckRules.Due Due);

    /// <summary>The due bills in the list's order: the one filter of the list and of its count.</summary>
    private async Task<List<Listed>> DueAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var described = await db.BillRecords.AsNoTracking().Shown()
            .Where(r => r.Description != "")
            .ToListAsync(cancellationToken);
        var points = await checkpoints.ForBillsAsync(described.Select(r => r.BillNumber).ToList(), cancellationToken);
        var due = described
            .Select(r => points.GetValueOrDefault(r.BillNumber) is { } p
                && DescriptionCheckRules.Of(r.Status, r.Description, r.DescriptionAt, r.DescriptionCheckedAt, p.ConsideredAt, p.ActPublishedOn, p.ActReadAt) is { } d
                    ? new Listed(r, p, d)
                    : null)
            .OfType<Listed>();
        return DescriptionCheckRules.Order(due, l => l.Due.Since, l => l.Record.BillNumber).ToList();
    }
}
