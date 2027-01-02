using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Infrastructure;

/// <summary><see cref="IBillInitiators"/> (design 7.2) over <c>parliament.bill_initiator</c>.</summary>
internal sealed class BillInitiatorReads(IDbContextFactory<ParliamentDb> contexts) : IBillInitiators
{
    public async Task<IReadOnlyList<long>> OfBillAsync(string billNumber, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from i in db.BillInitiators.AsNoTracking()
                      join b in db.Bills on i.BillId equals b.Id
                      join p in db.People on i.PersonId equals (Guid?)p.Id
                      where b.Number == billNumber
                      orderby i.Position
                      select p.SeimasPersonId)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<long>>> OfBillsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        if (billNumbers.Count == 0)
        {
            return new Dictionary<string, IReadOnlyList<long>>();
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from i in db.BillInitiators.AsNoTracking()
                          join b in db.Bills on i.BillId equals b.Id
                          join p in db.People on i.PersonId equals (Guid?)p.Id
                          where billNumbers.Contains(b.Number)
                          orderby i.Position
                          select new { b.Number, p.SeimasPersonId })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.Number, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<long>)g.Select(r => r.SeimasPersonId).ToList(), StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<string>> BillsOfAsync(long seimasPersonId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from i in db.BillInitiators.AsNoTracking()
                      join b in db.Bills on i.BillId equals b.Id
                      join p in db.People on i.PersonId equals (Guid?)p.Id
                      where p.SeimasPersonId == seimasPersonId
                      orderby b.Number
                      select b.Number)
            .ToListAsync(cancellationToken);
    }
}
