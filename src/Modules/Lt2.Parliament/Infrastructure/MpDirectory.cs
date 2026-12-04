using Lt2.Parliament.Statistics;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Infrastructure;

/// <summary><see cref="IMpDirectory"/>: sitting MPs of the current term, their parties, and the sitting days.</summary>
internal sealed class MpDirectory(IDbContextFactory<ParliamentDb> contexts, TimeProvider clock) : IMpDirectory, IMpMailAddresses
{
    public async Task<IReadOnlyList<MpRecipient>> SittingMpsAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var term = await CurrentTerm.FindAsync(db, cancellationToken);
        return term is null ? [] : await SittingAsync(db, term.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<MpRecipient>> SittingMpsAsync(int currentTermId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await SittingAsync(db, currentTermId, cancellationToken);
    }

    private async Task<IReadOnlyList<MpRecipient>> SittingAsync(ParliamentDb db, int termId, CancellationToken cancellationToken)
    {
        var rows = await (from m in db.Mandates.AsNoTracking().Where(CurrentTerm.SittingOn(VilniusTime.Today(clock)))
                          join p in db.People.AsNoTracking() on m.PersonId equals p.Id
                          where m.TermId == termId
                          select new
                          {
                              p.Id,
                              p.SeimasPersonId,
                              p.Slug,
                              p.FirstName,
                              p.LastName,
                              m.NominatingParty,
                          })
            .ToListAsync(cancellationToken);

        // The one definition of an official address (design 8.5.1), also for the summaries' recipients (design 8.4).
        var people = rows.Select(r => r.Id).ToList();
        var contacts = await (from c in db.Contacts.AsNoTracking()
                              join p in db.People.AsNoTracking() on c.PersonId equals p.Id
                              where people.Contains(c.PersonId) && c.Kind == OfficialAddresses.EmailKind
                              select new { p.SeimasPersonId, c.Kind, c.Value })
            .ToListAsync(cancellationToken);
        var owners = OfficialAddresses.Owned(contacts.Select(c => (c.SeimasPersonId, c.Kind, c.Value))).Values.ToHashSet();
        return rows
            .OrderBy(r => r.LastName, StringComparer.Create(new System.Globalization.CultureInfo("lt-LT"), false))
            .Select(r => new MpRecipient(r.Slug, r.FirstName, r.LastName, r.NominatingParty, owners.Contains(r.SeimasPersonId), r.SeimasPersonId))
            .ToList();
    }

    /// <summary>Design 8.19.1: any stored response marked synthetic (the fact ParliamentMaintenance reads); real rows beside it do not matter.</summary>
    public async Task<bool> HoldsInventedDataAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.RawDocuments.AsNoTracking().AnyAsync(d => d.Synthetic, cancellationToken);
    }

    /// <summary>
    /// <see cref="IMpMailAddresses"/> (design 8.19.3): the official addresses of the given sitting MPs, by the one definition,
    /// for sending only. The address goes nowhere else from here.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, string>> OfficialAddressesForSendingAsync(IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seimasPersonIds);
        if (seimasPersonIds.Count == 0)
        {
            return new Dictionary<long, string>();
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var term = await CurrentTerm.FindAsync(db, cancellationToken);
        if (term is null)
        {
            return new Dictionary<long, string>();
        }

        // Every sitting MP's email contacts (about 141 rows), so an address two of them list belongs to nobody.
        var sitting = db.Mandates.AsNoTracking().Where(CurrentTerm.SittingOn(VilniusTime.Today(clock))).Where(m => m.TermId == term.Id).Select(m => m.PersonId);
        var listed = await (from c in db.Contacts.AsNoTracking()
                            join p in db.People.AsNoTracking() on c.PersonId equals p.Id
                            where sitting.Contains(c.PersonId) && c.Kind == OfficialAddresses.EmailKind
                            select new { p.SeimasPersonId, c.Kind, c.Value })
            .ToListAsync(cancellationToken);
        var wanted = seimasPersonIds.ToHashSet();
        return OfficialAddresses.Owned(listed.Select(c => (c.SeimasPersonId, c.Kind, c.Value)))
            .Where(o => wanted.Contains(o.Value))
            .ToDictionary(o => o.Value, o => o.Key);
    }

    public async Task<MpFacts?> OfficialAddressOwnerAsync(string email, CancellationToken cancellationToken)
    {
        if (OfficialAddresses.Normalise(email) is not { } address)
        {
            return null;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var term = await CurrentTerm.FindAsync(db, cancellationToken);
        if (term is null)
        {
            return null;
        }

        // The email contacts of every sitting MP of the term (about 141 rows), compared in memory by the one definition: an
        // address two or more of them list belongs to nobody.
        var sitting = db.Mandates.AsNoTracking().Where(CurrentTerm.SittingOn(VilniusTime.Today(clock))).Where(m => m.TermId == term.Id).Select(m => m.PersonId);
        var listed = await (from c in db.Contacts.AsNoTracking()
                            join p in db.People.AsNoTracking() on c.PersonId equals p.Id
                            where sitting.Contains(c.PersonId) && c.Kind == OfficialAddresses.EmailKind
                            select new { p.SeimasPersonId, p.Slug, p.FirstName, p.LastName, c.Kind, c.Value })
            .ToListAsync(cancellationToken);
        var owner = OfficialAddresses.Owner(listed.Select(c => (c.SeimasPersonId, c.Kind, c.Value)), address);
        return owner is { } id && listed.First(c => c.SeimasPersonId == id) is var mp
            ? new MpFacts(mp.SeimasPersonId, mp.Slug, mp.FirstName, mp.LastName)
            : null;
    }

    public async Task<IReadOnlyList<string>> PartiesAsync(CancellationToken cancellationToken)
    {
        var mps = await SittingMpsAsync(cancellationToken);
        return mps.Select(m => m.Party).OfType<string>().Where(p => p.Length > 0).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Create(new System.Globalization.CultureInfo("lt-LT"), false))
            .ToList();
    }

    public async Task<IReadOnlyList<DateOnly>> SittingDaysAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var planned = await db.PlannedItems.AsNoTracking()
            .Where(p => p.GoneAt == null && p.PlannedDate >= from && p.PlannedDate <= to)
            .Select(p => p.PlannedDate)
            .Distinct()
            .ToListAsync(cancellationToken);
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(-1);
        var end = new DateTimeOffset(to.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(2);
        // Sittings that started: one the Seimas has not started is dated only by its proposed agenda, and its day is in the
        // planned items once the day's agenda is approved (design 8.4).
        var held = (await db.Sittings.AsNoTracking().Where(s => s.StartsAt >= start && s.StartsAt < end).Select(s => s.StartsAt!.Value).ToListAsync(cancellationToken))
            .Select(s => VilniusTime.DateOf(s))
            .Where(d => d >= from && d <= to);
        return planned.Concat(held).Distinct().Order().ToList();
    }

    public async Task<MpFacts?> FindMpAsync(string slug, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // Only people with a mandate: an MP's profile exists for them (design 7.3).
        return await db.People.AsNoTracking()
            .Where(p => p.Slug == slug && db.Mandates.Any(m => m.PersonId == p.Id))
            .Select(p => new MpFacts(p.SeimasPersonId, p.Slug, p.FirstName, p.LastName))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<long, MpFacts>> MpsAsync(IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken)
    {
        var ids = seimasPersonIds.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.People.AsNoTracking()
            .Where(p => ids.Contains(p.SeimasPersonId))
            .Select(p => new MpFacts(p.SeimasPersonId, p.Slug, p.FirstName, p.LastName))
            .ToDictionaryAsync(p => p.SeimasPersonId, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<long, string>> FactionsAsync(IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken)
    {
        var ids = seimasPersonIds.Distinct().ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var term = ids.Count == 0 ? null : await CurrentTerm.FindAsync(db, cancellationToken);
        if (term is null)
        {
            return new Dictionary<long, string>();
        }

        var today = VilniusTime.Today(clock);
        var people = await (from m in db.Mandates.AsNoTracking()
                            join p in db.People.AsNoTracking() on m.PersonId equals p.Id
                            where m.TermId == term.Id && ids.Contains(p.SeimasPersonId)
                            select new { p.Id, p.SeimasPersonId, Mandate = m }).ToListAsync(cancellationToken);
        var personIds = people.Select(p => p.Id).ToList();
        var factions = await (from m in db.Memberships.AsNoTracking()
                              join b in db.Bodies.AsNoTracking() on m.BodyId equals b.Id
                              where b.TermId == term.Id && b.Kind == Lt2.Parliament.Import.Parsing.BodyKind.Faction && personIds.Contains(m.PersonId)
                              select new { m.PersonId, Span = new FactionSpan(m.BodyId, m.From, m.To), b.Name }).ToListAsync(cancellationToken);
        var spans = factions.ToLookup(f => f.PersonId, f => f.Span);
        var names = factions.DistinctBy(f => f.Span.BodyId).ToDictionary(f => f.Span.BodyId, f => f.Name);
        var result = new Dictionary<long, string>();
        foreach (var person in people)
        {
            // As on the profiles: a sitting MP's faction is today's, or none (the mixed group); a former MP's, the last one.
            var sitting = CurrentTerm.IsSitting(person.Mandate, today);
            if (FactionMembershipRule.Current(spans[person.Id], sitting, today) is { } faction)
            {
                result[person.SeimasPersonId] = names[faction];
            }
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<string, DigestCommitteePlan>> CommitteePlansAsync(
        IReadOnlyCollection<string> billNumbers, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var numbers = billNumbers.Distinct().ToList();
        if (numbers.Count == 0)
        {
            return new Dictionary<string, DigestCommitteePlan>();
        }

        var first = from; // "from" is a query keyword inside the query below
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from i in db.CommitteeItems.AsNoTracking()
                          join b in db.Bills on i.BillId equals b.Id
                          join o in db.Bodies on i.BodyId equals o.Id
                          where i.GoneAt == null && b.LeadCommitteeId == i.BodyId && i.Day >= first && i.Day <= to && numbers.Contains(b.Number)
                          select new { b.Number, i.BodyId, o.Slug, o.Name, i.Day }).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return new Dictionary<string, DigestCommitteePlan>();
        }

        var bodies = rows.Select(r => r.BodyId).Distinct().ToList();
        var start = VilniusTime.StartOf(from);
        var end = VilniusTime.StartOf(to.AddDays(1));
        var sittings = (await db.CommitteeSittings.AsNoTracking()
                .Where(s => s.GoneAt == null && s.StartsAt >= start && s.StartsAt < end && bodies.Contains(s.BodyId))
                .Select(s => new { s.BodyId, s.StartsAt })
                .ToListAsync(cancellationToken))
            .GroupBy(s => (s.BodyId, VilniusTime.DateOf(s.StartsAt)))
            .ToDictionary(g => g.Key, g => g.Min(s => s.StartsAt));
        return rows
            .GroupBy(r => r.Number, StringComparer.Ordinal)
            .Select(g => g.OrderBy(r => r.Day).ThenBy(r => r.Name, StringComparer.Ordinal).First())
            .ToDictionary(
                r => r.Number,
                r => new DigestCommitteePlan(r.Slug, r.Name, r.Day, sittings.TryGetValue((r.BodyId, r.Day), out var at) ? at : null),
                StringComparer.Ordinal);
    }

    public async Task<IReadOnlyDictionary<string, string>> LeadCommitteesAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        var numbers = billNumbers.Distinct().ToList();
        if (numbers.Count == 0)
        {
            return new Dictionary<string, string>();
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from b in db.Bills.AsNoTracking()
                      join o in db.Bodies on b.LeadCommitteeId equals o.Id
                      where numbers.Contains(b.Number)
                      select new { b.Number, o.Slug }).ToDictionaryAsync(x => x.Number, x => x.Slug, StringComparer.Ordinal, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<long, IReadOnlySet<string>>> CommitteeMembershipsAsync(DateOnly day, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var term = await CurrentTerm.FindAsync(db, cancellationToken);
        if (term is null)
        {
            return new Dictionary<long, IReadOnlySet<string>>();
        }

        var rows = await (from m in db.Memberships.AsNoTracking()
                          join b in db.Bodies.AsNoTracking() on m.BodyId equals b.Id
                          join p in db.People.AsNoTracking() on m.PersonId equals p.Id
                          where b.TermId == term.Id && b.Kind == Lt2.Parliament.Import.Parsing.BodyKind.Committee && m.From <= day && (m.To == null || m.To >= day)
                          select new { p.SeimasPersonId, b.Slug }).ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.SeimasPersonId)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<string>)g.Select(r => r.Slug).ToHashSet(StringComparer.Ordinal));
    }
}
