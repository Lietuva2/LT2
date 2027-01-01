using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Infrastructure;

/// <summary><see cref="IBillCommittees"/>: the bill's main committee as its page names it, and the committees the past sittings' agendas gave it to.</summary>
internal sealed class BillCommitteeReads(IDbContextFactory<ParliamentDb> contexts) : IBillCommittees
{
    public async Task<IReadOnlyDictionary<string, BillCommittees>> OfAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        if (billNumbers.Count == 0)
        {
            return new Dictionary<string, BillCommittees>();
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var main = await (from b in db.Bills.AsNoTracking()
                          join o in db.Bodies on b.LeadCommitteeId equals o.Id
                          where billNumbers.Contains(b.Number)
                          select new { b.Number, o.Slug }).ToDictionaryAsync(b => b.Number, b => b.Slug, StringComparer.Ordinal, cancellationToken);
        var had = await (from c in db.BillCommittees.AsNoTracking()
                         join b in db.Bills on c.BillId equals b.Id
                         join o in db.Bodies on c.BodyId equals o.Id
                         where billNumbers.Contains(b.Number)
                         select new { b.Number, o.Slug }).ToListAsync(cancellationToken);
        return main.Select(m => (m.Key, Slug: m.Value)).Concat(had.Select(h => (Key: h.Number, h.Slug)))
            .GroupBy(c => c.Key, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => new BillCommittees(main.GetValueOrDefault(g.Key), g.Select(c => c.Slug).ToHashSet(StringComparer.Ordinal)),
                StringComparer.Ordinal);
    }
}
