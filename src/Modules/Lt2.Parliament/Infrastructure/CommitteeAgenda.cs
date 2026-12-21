using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Infrastructure;

/// <summary>The committees' agendas for other modules (design 8.32): each bill's next day on its main committee's agenda.</summary>
internal sealed class CommitteeAgenda(IDbContextFactory<ParliamentDb> contexts) : ICommitteeAgenda
{
    public async Task<IReadOnlyDictionary<string, BillCommitteeDay>> NextForBillsAsync(IReadOnlyCollection<string> numbers, DateOnly from, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await NextAsync(db, numbers, from, null, cancellationToken);
    }

    /// <summary>
    /// Each given bill's first day in [<paramref name="from"/>, <paramref name="to"/>] (no end when null) on the agenda of its main
    /// committee, with the start of that committee's first sitting that day when the open data lists one.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<string, BillCommitteeDay>> NextAsync(
        ParliamentDb db, IReadOnlyCollection<string> numbers, DateOnly from, DateOnly? to, CancellationToken cancellationToken)
    {
        var wanted = numbers.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return new Dictionary<string, BillCommitteeDay>();
        }

        var first = from; // "from" is a query keyword inside the query below
        var rows = await (from i in db.CommitteeItems.AsNoTracking()
                          join b in db.Bills on i.BillId equals b.Id
                          join o in db.Bodies on i.BodyId equals o.Id
                          where i.GoneAt == null && b.LeadCommitteeId == i.BodyId && i.Day >= first && (to == null || i.Day <= to) && wanted.Contains(b.Number)
                          select new { b.Number, i.BodyId, o.Slug, o.Name, i.Day, i.Stage, i.FirstSeen }).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return new Dictionary<string, BillCommitteeDay>();
        }

        var next = rows.GroupBy(r => r.Number, StringComparer.Ordinal).Select(g => g.OrderBy(r => r.Day).First()).ToList();
        var bodies = next.Select(r => r.BodyId).Distinct().ToList();
        var days = next.Select(r => r.Day).Distinct().ToList();
        var start = VilniusTime.StartOf(days.Min());
        var end = VilniusTime.StartOf(days.Max().AddDays(1));
        var sittings = (await db.CommitteeSittings.AsNoTracking()
                .Where(s => s.GoneAt == null && !s.Cancelled && s.StartsAt >= start && s.StartsAt < end && bodies.Contains(s.BodyId))
                .Select(s => new { s.BodyId, s.StartsAt })
                .ToListAsync(cancellationToken))
            .GroupBy(s => (s.BodyId, VilniusTime.DateOf(s.StartsAt)))
            .ToDictionary(g => g.Key, g => g.Min(s => s.StartsAt));
        return next.ToDictionary(
            r => r.Number,
            r => new BillCommitteeDay(r.Number, r.Slug, r.Name, r.Day, sittings.TryGetValue((r.BodyId, r.Day), out var at) ? at : null, r.Stage, r.FirstSeen),
            StringComparer.Ordinal);
    }
}
