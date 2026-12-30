using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.BillTexts;
using Lt2.Parliament.Import.Parsing;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Infrastructure;

/// <summary>
/// Design 7.2 (owner, 2026-12-16): the acts the Seimas adopted from bills, found as the bill's page finds its act. For each
/// bill, of the acts adopted on a day of one of its adoption-stage results, the latest such day first (a law adopted again
/// after a veto), matched by <see cref="LegalActMatch"/> against that day's bills with such a result. One read for many bills.
/// </summary>
internal static class LegalActLookup
{
    /// <summary>The act of each bill in <paramref name="adoptionDays"/> (its adoption-stage result days, Vilnius) that has one.</summary>
    public static async Task<IReadOnlyDictionary<string, LegalAct>> ForBillsAsync(
        ParliamentDb db, IReadOnlyDictionary<string, IReadOnlyList<DateOnly>> adoptionDays, CancellationToken cancellationToken)
    {
        var days = adoptionDays.Values.SelectMany(d => d).Distinct().ToList();
        if (days.Count == 0)
        {
            return new Dictionary<string, LegalAct>(StringComparer.Ordinal);
        }

        var acts = await db.LegalActs.AsNoTracking().Where(a => days.Contains(a.AdoptedOn)).ToListAsync(cancellationToken);
        if (acts.Count == 0)
        {
            return new Dictionary<string, LegalAct>(StringComparer.Ordinal);
        }

        var actDays = acts.Select(a => a.AdoptedOn).ToHashSet();
        var since = VilniusTime.StartOf(actDays.Min());
        var until = VilniusTime.StartOf(actDays.Max().AddDays(1));
        var adopted = await (from v in db.Votes.AsNoTracking()
                             join l in db.VoteBills.AsNoTracking() on v.Id equals l.VoteId
                             join b in db.Bills.AsNoTracking() on l.BillId equals b.Id
                             where v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption && v.HeldAt >= since && v.HeldAt < until
                             select new { v.HeldAt, b.Number, b.Title }).ToListAsync(cancellationToken);
        var billsOfDay = adopted.GroupBy(r => VilniusTime.DateOf(r.HeldAt))
            .ToDictionary(g => g.Key, g => g.Select(r => (r.Number, r.Title)).Distinct().ToList());
        var actsOfDay = acts.GroupBy(a => a.AdoptedOn).ToDictionary(g => g.Key, g => g.ToList());

        // Design 7.2, "How a bill ended": where e-seimas names the act adopted from the bill, that act or none; titles only decide
        // for the others.
        var numbers = adoptionDays.Keys.ToList();
        var named = await (from o in db.BillOutcomes.AsNoTracking()
                           join b in db.Bills.AsNoTracking() on o.BillId equals b.Id
                           where o.ActNumber != null && numbers.Contains(b.Number)
                           select new { b.Number, o.ActNumber }).ToDictionaryAsync(o => o.Number, o => o.ActNumber!, StringComparer.Ordinal, cancellationToken);

        var found = new Dictionary<string, LegalAct>(StringComparer.Ordinal);
        foreach (var (number, ofBill) in adoptionDays)
        {
            if (named.TryGetValue(number, out var actNumber))
            {
                if (acts.Where(a => a.Number == actNumber).MaxBy(a => a.AdoptedOn) is { } act)
                {
                    found[number] = act;
                }

                continue;
            }

            foreach (var day in ofBill.Distinct().OrderDescending())
            {
                if (!actsOfDay.TryGetValue(day, out var ofDay) || !billsOfDay.TryGetValue(day, out var bills))
                {
                    continue;
                }

                if (LegalActMatch.Match(number, bills, ofDay.Select(a => (a.Id, a.Title)).ToList()) is { } id)
                {
                    found[number] = ofDay.First(a => a.Id == id);
                    break;
                }
            }
        }

        return found;
    }
}

/// <summary>
/// Design 8.13.3 (owner, 2026-12-16): the points after which a bill's description is checked again: its latest
/// consideration-stage result, the act adopted from it, with the day the act was published and when the site first read it, and
/// the bill's current version, with when it took the place of an earlier one.
/// </summary>
internal sealed class BillCheckpointReads(IDbContextFactory<ParliamentDb> contexts) : IBillCheckpoints
{
    public async Task<IReadOnlyDictionary<string, BillCheckpoints>> ForBillsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken)
    {
        var list = numbers.Distinct(StringComparer.Ordinal).ToList();
        if (list.Count == 0)
        {
            return new Dictionary<string, BillCheckpoints>(StringComparer.Ordinal);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var results = await (from b in db.Bills.AsNoTracking()
                             join l in db.VoteBills.AsNoTracking() on b.Id equals l.BillId
                             join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                             where list.Contains(b.Number) && v.Kind == VoteKind.StageResult
                                 && (v.Stage == BillStage.Consideration || v.Stage == BillStage.Adoption)
                             select new { b.Number, v.Stage, v.HeldAt }).ToListAsync(cancellationToken);
        var considered = results.Where(r => r.Stage == BillStage.Consideration)
            .GroupBy(r => r.Number).ToDictionary(g => g.Key, g => g.Max(r => r.HeldAt), StringComparer.Ordinal);
        var adoptionDays = results.Where(r => r.Stage == BillStage.Adoption)
            .GroupBy(r => r.Number)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<DateOnly>)g.Select(r => VilniusTime.DateOf(r.HeldAt)).Distinct().ToList(), StringComparer.Ordinal);
        var acts = await LegalActLookup.ForBillsAsync(db, adoptionDays, cancellationToken);

        var versions = await db.Bills.AsNoTracking().Where(b => list.Contains(b.Number) && b.ESeimasUrl != null)
            .Select(b => new { b.Number, b.ESeimasUrl, b.VersionChangedAt }).ToDictionaryAsync(b => b.Number, StringComparer.Ordinal, cancellationToken);

        var found = new Dictionary<string, BillCheckpoints>(StringComparer.Ordinal);
        foreach (var number in list)
        {
            var at = considered.TryGetValue(number, out var c) ? c : (DateTimeOffset?)null;
            // Only a published act is the text adopted (design 8.13.3).
            var act = acts.GetValueOrDefault(number) is { PublishedOn: not null } published ? published : null;
            // Only a document the check can read (design 8.13.3).
            var version = versions.GetValueOrDefault(number) is { } v && BillTextPages.BillDocumentId(v.ESeimasUrl) is not null ? v : null;
            if (at is null && act is null && version is null)
            {
                continue;
            }

            found[number] = new BillCheckpoints(
                number, at, act?.PublishedOn, act?.PublishedReadAt, act?.Kind, act?.Number, act?.Url, act?.Id, version?.ESeimasUrl, version?.VersionChangedAt);
        }

        return found;
    }
}
