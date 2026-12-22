using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// "Projektai be aprašymo" (design 8.3, owner 2026-11-25): where a description is most wanted, and so what the summary job
/// writes first (<see cref="DescriptionSummaries"/>, 8.13). Composed in memory like the active list of <c>/projektai</c>
/// (<see cref="AppealsService"/>): the active bills and their planned dates are the Parliament module's
/// (<see cref="IPlannedAgenda"/>), the numbers <see cref="BillAttentionReads"/>', the records and members' asks for a
/// description (8.13.2) this module's. Inclusion and order are <see cref="UndescribedRules"/>. Holds only numbers the
/// bill's page shows, never who.
/// </summary>
internal sealed class UndescribedBillReads(
    IDbContextFactory<AppealsDb> contexts, AppealReads reads, BillRecords records, IPlannedAgenda agenda, BillAttentionReads attention)
{
    /// <summary>The most bills the list shows, like each of the queue's lists (owner, 2026-11-18).</summary>
    public const int Limit = 100;

    public async Task<UndescribedBills> ListAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var ordered = await OrderedAsync(db, cancellationToken);
        return new UndescribedBills(ordered.Take(Limit).ToList(), ordered.Count);
    }

    /// <summary>How many bills the list holds (the tab's count, design 8.3): decided as the list decides, without its rows.</summary>
    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await ListedAsync(db, cancellationToken)).Count;
    }

    /// <summary>Every bill on the list, in its order, uncut.</summary>
    public async Task<IReadOnlyList<UndescribedBill>> OrderedAsync(AppealsDb db, CancellationToken cancellationToken)
    {
        var listed = await ListedAsync(db, cancellationToken);
        var planned = await agenda.ForBillsAsync(listed.Select(b => b.Bill.Number).ToList(), cancellationToken);
        var rows = listed.Select(b => new UndescribedBill(
            b.Bill,
            b.Attention.Participants,
            b.Attention.Arguments,
            b.Attention.Followers,
            planned.GetValueOrDefault(b.Bill.Number),
            b.Attention.Asks,
            b.Finished));
        return UndescribedRules.Order(rows, r => r.Asks, r => r.Participants, r => r.Arguments, r => r.Followers, r => r.Planned?.Date, r => r.Bill.Number);
    }

    /// <summary>A bill on the list and the numbers that put it there.</summary>
    private sealed record Listed(BillFacts Bill, bool Finished, BillAttention Attention);

    /// <summary>The bills on the list, unordered: the one filter of the list and of its count.</summary>
    private async Task<List<Listed>> ListedAsync(AppealsDb db, CancellationToken cancellationToken)
    {
        // Active bills (design 8.12.1), and every bill members asked a description for (8.13.2), a finished one too.
        var active = await records.ActiveAsync(db, cancellationToken);
        var activeNumbers = active.Select(b => b.Number).ToHashSet(StringComparer.Ordinal);
        var asks = await DescriptionAsks.CountsAsync(db, cancellationToken);
        var askedElsewhere = asks.Keys.Where(n => !activeNumbers.Contains(n)).ToList();
        var finished = await reads.BillsAsync(askedElsewhere, cancellationToken);
        var candidates = active.Concat(askedElsewhere.Select(n => finished.GetValueOrDefault(n)).OfType<BillFacts>()).ToList();

        var numbers = candidates.Select(b => b.Number).ToList();
        var recordsOnBills = await db.BillRecords.AsNoTracking()
            .Where(a => numbers.Contains(a.BillNumber))
            .ToDictionaryAsync(a => a.BillNumber, StringComparer.Ordinal, cancellationToken);

        // Without a record, or with an open or closed one without a description; a hidden record is not listed.
        var wanted = candidates
            .Where(b => recordsOnBills.GetValueOrDefault(b.Number) is not { } r || (RecordRules.IsShown(r.Status) && r.Description.Length == 0))
            .ToList();
        var numbersOf = await attention.OfAsync(
            db, wanted.ToDictionary(b => b.Number, b => recordsOnBills.GetValueOrDefault(b.Number)?.Id, StringComparer.Ordinal), asks, cancellationToken);
        return wanted
            .Select(b => new Listed(
                b,
                !activeNumbers.Contains(b.Number) || recordsOnBills.GetValueOrDefault(b.Number)?.Status == BillRecordStatuses.Closed,
                numbersOf[b.Number]))
            .Where(b => UndescribedRules.IsListed(b.Attention.Asks, !b.Finished, b.Attention.Participants, b.Attention.Arguments, b.Attention.Followers))
            .ToList();
    }
}
