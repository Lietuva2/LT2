using System.Globalization;
using System.Text;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;
using Lt2.Parliament.Statistics;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Lt2.Parliament.Infrastructure;

/// <summary>Stable lower-case codes for the API (see Queries.cs).</summary>
internal static class Codes
{
    public static string Of(BodyKind kind) => kind switch
    {
        BodyKind.Faction => BodyKinds.Faction,
        BodyKind.Committee => BodyKinds.Committee,
        BodyKind.Commission => BodyKinds.Commission,
        BodyKind.Group => BodyKinds.Group,
        _ => BodyKinds.Other,
    };

    public static string Of(VoteKind kind) => kind switch
    {
        VoteKind.StageResult => VoteKinds.StageResult,
        VoteKind.Amendment => VoteKinds.Amendment,
        VoteKind.Procedural => VoteKinds.Procedural,
        _ => VoteKinds.Other,
    };

    public static string? Of(BillStage? stage) => stage switch
    {
        BillStage.Presentation => BillStages.Presentation,
        BillStage.Consideration => BillStages.Consideration,
        BillStage.Adoption => BillStages.Adoption,
        _ => null,
    };

    public static string Of(BallotChoice choice) => choice switch
    {
        BallotChoice.For => BallotChoices.For,
        BallotChoice.Against => BallotChoices.Against,
        BallotChoice.Abstain => BallotChoices.Abstain,
        _ => BallotChoices.DidNotVote,
    };

    public static string Of(FactionPosition position) => position switch
    {
        FactionPosition.For => FactionPositions.For,
        FactionPosition.Against => FactionPositions.Against,
        FactionPosition.Abstain => FactionPositions.Abstain,
        FactionPosition.Free => FactionPositions.Free,
        _ => FactionPositions.NobodyVoted,
    };

    public static BodyKind? Kind(string kind) => kind switch
    {
        BodyKinds.Faction => BodyKind.Faction,
        BodyKinds.Committee => BodyKind.Committee,
        _ => null,
    };

    /// <summary>A vote's kind from its API code (a moderator's correction, design 7.2); null for an unknown code.</summary>
    public static VoteKind? VoteKindOf(string? kind) => kind switch
    {
        VoteKinds.StageResult => VoteKind.StageResult,
        VoteKinds.Amendment => VoteKind.Amendment,
        VoteKinds.Procedural => VoteKind.Procedural,
        VoteKinds.Other => VoteKind.Other,
        _ => null,
    };

    /// <summary>A bill's stage from its API code; null for none or an unknown code.</summary>
    public static BillStage? StageOf(string? stage) => stage switch
    {
        BillStages.Presentation => BillStage.Presentation,
        BillStages.Consideration => BillStage.Consideration,
        BillStages.Adoption => BillStage.Adoption,
        _ => null,
    };
}

internal sealed partial class ParliamentQueries(IDbContextFactory<ParliamentDb> contexts, IParliamentDataNotice notice, IMemoryCache cache, TimeProvider clock) : IParliamentQueries
{
    /// <summary>The import state's cached key, kept a minute (a test forgets it to ask the database again).</summary>
    internal const string ImportsCacheKey = "parliament:imports";

    private static readonly CultureInfo Lithuanian = CultureInfo.GetCultureInfo("lt-LT");
    private static readonly StringComparer ByLithuanian = StringComparer.Create(Lithuanian, ignoreCase: true);

    private DateOnly Today => VilniusTime.Today(clock);

    public async Task<TermInfo?> CurrentTermAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var term = await CurrentTermRowAsync(db, cancellationToken);
        return term is null ? null : ToInfo(term);
    }

    public async Task<MpPage> MpsAsync(MpFilter filter, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        ArgumentNullException.ThrowIfNull(filter);
        var term = await CurrentTermRowAsync(db, cancellationToken);
        if (term is null)
        {
            return new MpPage([], 0, null);
        }

        var summaries = await SummariesAsync(db, term.Id, cancellationToken);
        IEnumerable<MpSummary> list = summaries.Values;
        if (!string.IsNullOrWhiteSpace(filter.Faction))
        {
            list = list.Where(m => m.Faction?.Slug == filter.Faction);
        }

        if (!string.IsNullOrWhiteSpace(filter.Committee))
        {
            var today = Today;
            var members = await (from m in db.Memberships
                                 join b in db.Bodies on m.BodyId equals b.Id
                                 join p in db.People on m.PersonId equals p.Id
                                 where b.TermId == term.Id && b.Kind == BodyKind.Committee && b.Slug == filter.Committee
                                     && (m.To == null || m.To >= today)
                                 select p.Slug).ToListAsync(cancellationToken);
            list = list.Where(m => members.Contains(m.Slug));
        }

        if (filter.Slugs is { } slugs)
        {
            list = list.Where(m => slugs.Contains(m.Slug));
        }

        if (!string.IsNullOrWhiteSpace(filter.Query))
        {
            var query = Fold(filter.Query);
            // The list shows the last name first (design 7.3), so a name typed either way round finds the MP.
            list = list.Where(m => Fold(m.FirstName + " " + m.LastName).Contains(query, StringComparison.Ordinal)
                || Fold(m.LastName + " " + m.FirstName).Contains(query, StringComparison.Ordinal));
        }

        var ordered = list.OrderBy(m => m.LastName, ByLithuanian).ThenBy(m => m.FirstName, ByLithuanian).ToList();
        return Page(ordered, filter.Cursor, filter.Limit, (items, total, next) => new MpPage(items, total, next));
    }

    public async Task<MpProfile?> MpAsync(string slug, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var context = await MpContextAsync(db, slug, cancellationToken);
        if (context is null)
        {
            return null;
        }

        var (person, mandate, term) = context.Value;
        var summaries = await SummariesAsync(db, term.Id, cancellationToken);
        var today = Today;
        var memberships = (await (from m in db.Memberships.AsNoTracking()
                                  join b in db.Bodies on m.BodyId equals b.Id
                                  where m.PersonId == person.Id && b.TermId == term.Id
                                  select new { m, b }).ToListAsync(cancellationToken))
            .Select(x => new MembershipInfo(Ref(x.b), x.m.Role, x.m.From, x.m.To, x.m.To is null || x.m.To >= today))
            .OrderByDescending(x => x.Current).ThenBy(x => x.Body.Kind == BodyKinds.Faction ? 0 : 1).ThenBy(x => x.Body.Name, ByLithuanian).ThenByDescending(x => x.From)
            .ToList();
        var contacts = await db.Contacts.AsNoTracking().Where(c => c.PersonId == person.Id).OrderBy(c => c.Kind).ThenBy(c => c.Value)
            .Select(c => new ContactInfo(c.Kind, c.Value)).ToListAsync(cancellationToken);
        var stat = await db.MpStats.AsNoTracking().FirstOrDefaultAsync(s => s.PersonId == person.Id && s.TermId == term.Id, cancellationToken);
        var personId = person.Id;
        var recent = await VotesOf(db, mandate, term.Id)
            .Where(v => v.HasResult && !v.IsConsensus && db.Ballots.Any(b => b.VoteId == v.Id && b.PersonId == personId
                && (b.Choice == BallotChoice.For || b.Choice == BallotChoice.Against || b.Choice == BallotChoice.Abstain)))
            .OrderByDescending(v => v.HeldAt).ThenByDescending(v => v.Id).Take(10).ToListAsync(cancellationToken);
        var votes = await RowsOfAsync(db, person, recent, cancellationToken);

        return new MpProfile(
            summaries[person.Id],
            ToInfo(term),
            new MandateInfo(mandate.From, mandate.To, mandate.NominatingParty, mandate.ElectedHow, mandate.Constituency, mandate.TermsServed),
            memberships,
            contacts,
            stat is null ? null : ToInfo(stat),
            votes);
    }

    public async Task<MpVotePage?> MpVotesAsync(string slug, MpVoteFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var context = await MpContextAsync(db, slug, cancellationToken);
        if (context is null)
        {
            return null;
        }

        var (person, mandate, term) = context.Value;
        var votes = VotesOf(db, mandate, term.Id);
        votes = filter.Kind switch
        {
            VoteHistoryKind.All => votes,
            VoteHistoryKind.Adoptions => votes.Where(v => v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption && db.VoteBills.Any(l => l.VoteId == v.Id)),
            _ => votes.Where(v => v.Kind == VoteKind.StageResult && db.VoteBills.Any(l => l.VoteId == v.Id)),
        };

        // "Held on that day or earlier": before the next Vilnius midnight. The last day there is has no next one.
        if (filter.Until is { } until && until < DateOnly.MaxValue)
        {
            var stop = VilniusTime.StartOf(until.AddDays(1));
            votes = votes.Where(v => v.HeldAt < stop);
        }

        // The search of bills (design 8.12.5) is the Appeals module's; a vote is found by any of its bills (a group of items, 7.2).
        if (filter.BillNumbers is { } numbers)
        {
            votes = votes.Where(v => db.VoteBills.Any(l => l.VoteId == v.Id && db.Bills.Any(b => b.Id == l.BillId && numbers.Contains(b.Number))));
        }

        // "Aktualūs (n) · Visi (m)" (design 8.18): the votes on a marked bill, and every vote, both within the ballot chosen. One
        // bill of a group must be both found by the search and marked, not one found and another marked.
        var marked = filter.BillNumbers is { } searched ? filter.Marked.Intersect(searched, StringComparer.Ordinal).ToList() : filter.Marked;

        // The MP's ballot: only a vote with a result, not by consensus, has one; no row of the MP's counts as not voting. Every
        // number the page shows comes from one read of the list: how many of its votes there are by ballot and by mark.
        var personId = person.Id;
        var tallies = await (
            from vote in votes
            join ballot in db.Ballots.Where(b => b.PersonId == personId) on vote.Id equals ballot.VoteId into own
            from ballot in own.DefaultIfEmpty()
            select new
            {
                Choice = vote.HasResult && !vote.IsConsensus ? (BallotChoice?)ballot!.Choice ?? BallotChoice.DidNotVote : (BallotChoice?)null,
                Marked = db.VoteBills.Any(l => l.VoteId == vote.Id && db.Bills.Any(b => b.Id == l.BillId && marked.Contains(b.Number))),
            } into row
            group row by row into g
            select new { g.Key.Choice, g.Key.Marked, Count = g.Count() }).ToListAsync(cancellationToken);
        int Count(BallotChoice? choice, bool markedOnly) =>
            tallies.Where(t => (choice is null || t.Choice == choice) && (t.Marked || !markedOnly)).Sum(t => t.Count);

        var counts = new MpVoteTally(
            Count(null, filter.MarkedOnly), Count(BallotChoice.For, filter.MarkedOnly), Count(BallotChoice.Against, filter.MarkedOnly),
            Count(BallotChoice.Abstain, filter.MarkedOnly), Count(BallotChoice.DidNotVote, filter.MarkedOnly));
        BallotChoice? chosen = filter.Choice switch
        {
            BallotChoices.For => BallotChoice.For,
            BallotChoices.Against => BallotChoice.Against,
            BallotChoices.Abstain => BallotChoice.Abstain,
            BallotChoices.DidNotVote => BallotChoice.DidNotVote,
            _ => null,
        };
        var lists = new MarkedVotes(Count(chosen, markedOnly: false), Count(chosen, markedOnly: true));
        var total = Count(chosen, filter.MarkedOnly);

        if (filter.MarkedOnly)
        {
            votes = votes.Where(v => db.VoteBills.Any(l => l.VoteId == v.Id && db.Bills.Any(b => b.Id == l.BillId && marked.Contains(b.Number))));
        }

        if (chosen is { } choice)
        {
            votes = votes.Where(v => v.HasResult && !v.IsConsensus);
            votes = choice == BallotChoice.DidNotVote
                ? votes.Where(v => !db.Ballots.Any(b => b.VoteId == v.Id && b.PersonId == personId && b.Choice != BallotChoice.DidNotVote))
                : votes.Where(v => db.Ballots.Any(b => b.VoteId == v.Id && b.PersonId == personId && b.Choice == choice));
        }

        var offset = Offset(filter.Cursor);
        var limit = Math.Clamp(filter.Limit, 1, 300);
        var page = await votes.OrderByDescending(v => v.HeldAt).ThenByDescending(v => v.Id).Skip(offset).Take(limit).ToListAsync(cancellationToken);
        var next = offset + limit < total ? (offset + limit).ToString(CultureInfo.InvariantCulture) : null;
        return new MpVotePage(await RowsOfAsync(db, person, page, cancellationToken), total, counts, next, lists);
    }

    public async Task<IReadOnlyList<BodySummary>> BodiesAsync(string kind, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var term = await CurrentTermRowAsync(db, cancellationToken);
        if (term is null || Codes.Kind(kind) is not { } bodyKind)
        {
            return [];
        }

        var today = Today;
        var bodies = await db.Bodies.AsNoTracking().Where(b => b.TermId == term.Id && b.Kind == bodyKind).ToListAsync(cancellationToken);
        var counts = await db.Memberships.Where(m => (m.To == null || m.To >= today) && bodies.Select(b => b.Id).Contains(m.BodyId))
            .GroupBy(m => m.BodyId).Select(g => new { g.Key, Count = g.Select(m => m.PersonId).Distinct().Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        return bodies.Select(b => new BodySummary(b.Slug, b.Name, Codes.Of(b.Kind), counts.GetValueOrDefault(b.Id)))
            .OrderBy(b => b.Name, ByLithuanian).ToList();
    }

    public async Task<BodyDetail?> BodyAsync(string kind, string slug, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var term = await CurrentTermRowAsync(db, cancellationToken);
        if (term is null || Codes.Kind(kind) is not { } bodyKind)
        {
            return null;
        }

        var body = await db.Bodies.AsNoTracking().FirstOrDefaultAsync(b => b.TermId == term.Id && b.Kind == bodyKind && b.Slug == slug, cancellationToken);
        if (body is null)
        {
            return null;
        }

        var today = Today;
        var members = (await (from m in db.Memberships.AsNoTracking()
                              join p in db.People on m.PersonId equals p.Id
                              where m.BodyId == body.Id
                              select new { m, p }).ToListAsync(cancellationToken))
            .Select(x => new BodyMember(new MpRef(x.p.Slug, x.p.FirstName, x.p.LastName), x.m.Role, x.m.From, x.m.To, x.m.To is null || x.m.To >= today))
            .OrderByDescending(x => x.Current).ThenBy(x => BodyRoleRules.Rank(x.Role))
            .ThenBy(x => x.Mp.LastName, ByLithuanian).ThenBy(x => x.Mp.FirstName, ByLithuanian)
            .ToList();

        var recent = new List<FactionVote>();
        if (bodyKind == BodyKind.Faction)
        {
            var rows = await (from fp in db.FactionPositions.AsNoTracking()
                              join v in db.Votes on fp.VoteId equals v.Id
                              where fp.FactionId == body.Id
                              orderby v.HeldAt descending
                              select new { fp, v }).Take(10).ToListAsync(cancellationToken);
            var bills = await BillsOfVotesAsync(db, rows.Select(r => r.v), cancellationToken);
            recent = rows.Select(r => new FactionVote(Ref(r.v, bills), Split(r.fp, Ref(body)))).ToList();
        }

        return new BodyDetail(new BodySummary(body.Slug, body.Name, Codes.Of(body.Kind), members.Count(m => m.Current)), ToInfo(term), members, recent);
    }

    public async Task<BillPage> BillsAsync(IReadOnlyCollection<string>? billNumbers, string? cursor, int limit, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var kept = db.Bills.AsNoTracking();
        if (billNumbers is not null)
        {
            kept = kept.Where(b => billNumbers.Contains(b.Number));
        }

        // Sorted, counted and cut in SQL: the latest vote first, bills with no vote last, then by number as ordinal text.
        var offset = Offset(cursor);
        limit = Math.Clamp(limit, 1, 100);
        var total = await kept.CountAsync(cancellationToken);
        var query = kept
            .Select(b => new
            {
                b.Number,
                b.Title,
                Last = (from l in db.VoteBills join v in db.Votes on l.VoteId equals v.Id where l.BillId == b.Id select (DateTimeOffset?)v.HeldAt).Max(),
            })
            .OrderBy(b => b.Last == null).ThenByDescending(b => b.Last).ThenBy(b => EF.Functions.Collate(b.Number, "C"))
            .Skip(offset).Take(limit);
        var items = (await query.ToListAsync(cancellationToken)).Select(b => new BillSummary(b.Number, b.Title, b.Last)).ToList();
        return new BillPage(items, total, offset + limit < total ? (offset + limit).ToString(CultureInfo.InvariantCulture) : null);
    }

    public async Task<BillDetail?> BillAsync(string number, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var found = await db.Bills.AsNoTracking().Where(b => b.Number == number)
            .Select(b => new
            {
                Bill = b,
                Initiators = (from i in db.BillInitiators
                              join p in db.People on i.PersonId equals (Guid?)p.Id into matched
                              from p in matched.DefaultIfEmpty()
                              where i.BillId == b.Id
                              orderby i.Position
                              select new { i.Name, Mp = p == null ? null : new MpRef(p.Slug, p.FirstName, p.LastName) }).ToList(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return null;
        }

        var bill = found.Bill;

        // Design 7.2: every vote the bill is on, a vote on a group of items included, with all of each vote's bills, and whether its
        // agenda item has a debate, in one read.
        var rows = await (from l in db.VoteBills.AsNoTracking()
                          join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                          join other in db.VoteBills.AsNoTracking() on v.Id equals other.VoteId
                          join b in db.Bills.AsNoTracking() on other.BillId equals b.Id
                          where l.BillId == bill.Id
                          select new { v, b.Id, b.Number, b.Title, Debated = db.Debates.Any(d => d.AgendaItemId == v.AgendaItemId) }).ToListAsync(cancellationToken);
        var votes = rows.Select(r => r.v).DistinctBy(v => v.Id).OrderBy(v => v.HeldAt).ThenBy(v => v.Id).ToList();
        var bills = rows.GroupBy(r => r.v.Id).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<BillRef>)g.OrderBy(r => r.Id == r.v.BillId ? 0 : 1).ThenBy(r => r.Number, StringComparer.Ordinal)
                .Select(r => new BillRef(r.Number, r.Title)).ToList());
        var own = new BillRef(bill.Number, bill.Title);
        return new BillDetail(bill.Number, bill.Title, bill.ESeimasUrl, votes.Select(v => Summary(v, bills, own)).ToList())
        {
            RegisteredOn = bill.RegisteredOn,
            Initiators = found.Initiators.Select(i => new BillInitiatorInfo(i.Mp is { } mp ? mp.FirstName + " " + mp.LastName : i.Name ?? "", i.Mp)).ToList(),
            Together = await TogetherAsync(db, bill, rows.Select(r => new BillRef(r.Number, r.Title)), cancellationToken),
            Act = await ActAsync(db, bill, votes, cancellationToken),
            Debates = await DebatesOfAsync(db, rows.Where(r => r.Debated).Select(r => r.v.AgendaItemId), cancellationToken) is { Count: > 0 } debates
                ? new BillDebatesInfo(debates.Count, debates.Sum(d => d.Summaries), Codes.Of(debates[0].Vote.Stage), debates[0].Vote.HeldAt)
                : null,
        };
    }

    public async Task<IReadOnlyList<BillRef>> TogetherAsync(string number, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await db.Bills.AsNoTracking().FirstOrDefaultAsync(b => b.Number == number, cancellationToken) is not { } bill)
        {
            return [];
        }

        var ofVotes = await (from l in db.VoteBills.AsNoTracking()
                             join other in db.VoteBills.AsNoTracking() on l.VoteId equals other.VoteId
                             join b in db.Bills.AsNoTracking() on other.BillId equals b.Id
                             where l.BillId == bill.Id
                             select new { b.Number, b.Title }).Distinct().ToListAsync(cancellationToken);
        return await TogetherAsync(db, bill, ofVotes.Select(b => new BillRef(b.Number, b.Title)), cancellationToken);
    }

    /// <summary>
    /// Design 8.29.5: the debates with summaries on the given agenda items (those of a bill's votes), the latest first: the vote
    /// each stands on (<see cref="DebateRules.VoteOf"/>, of all the item's votes, as on that vote's page) and how many speakers'
    /// summaries it holds. One read, and none for no items.
    /// </summary>
    private static async Task<List<(Vote Vote, int Summaries)>> DebatesOfAsync(ParliamentDb db, IEnumerable<long> agendaItems, CancellationToken cancellationToken)
    {
        var items = agendaItems.Distinct().ToList();
        if (items.Count == 0)
        {
            return [];
        }

        return (await (from d in db.Debates.AsNoTracking()
                       join v in db.Votes.AsNoTracking() on d.AgendaItemId equals v.AgendaItemId
                       where items.Contains(d.AgendaItemId) && db.Speeches.Any(s => s.AgendaItemId == d.AgendaItemId)
                       select new { v, Summaries = db.DebateSpeakers.Count(s => s.AgendaItemId == d.AgendaItemId && s.Text != "") }).ToListAsync(cancellationToken))
            .GroupBy(r => r.v.AgendaItemId)
            .Select(g => (Vote: DebateRules.VoteOf(g.Select(r => r.v), v => (v.Kind, v.HeldAt, v.Id)), g.First().Summaries))
            .OrderByDescending(d => d.Vote.HeldAt).ThenByDescending(d => d.Vote.Id)
            .ToList();
    }

    public async Task<IReadOnlyList<BillDebateInfo>?> BillDebatesAsync(string number, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await db.Bills.AsNoTracking().Where(b => b.Number == number).Select(b => (Guid?)b.Id).FirstOrDefaultAsync(cancellationToken) is not { } bill)
        {
            return null;
        }

        var voted = await (from l in db.VoteBills.AsNoTracking()
                           join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                           where l.BillId == bill
                           select v.AgendaItemId).Distinct().ToListAsync(cancellationToken);
        var stands = (await DebatesOfAsync(db, voted, cancellationToken)).Select(d => d.Vote).ToList();
        if (stands.Count == 0)
        {
            return [];
        }

        var items = stands.Select(v => v.AgendaItemId).ToList();
        var titles = await db.AgendaItems.AsNoTracking().Where(i => items.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Title, cancellationToken);
        var bills = await BillsOfVotesAsync(db, stands, cancellationToken);
        var debates = await DebatesAsync(db, stands, cancellationToken);

        // One whose summaries a moderator removed between the reads is left out.
        return stands.Where(v => debates.GetValueOrDefault(v.AgendaItemId) is { Source: not null })
            .Select(v => new BillDebateInfo(Summary(v, bills), titles[v.AgendaItemId], debates[v.AgendaItemId])).ToList();
    }

    /// <summary>
    /// Design 7.2 (owner, 2026-12-16): the act the Seimas adopted from <paramref name="bill"/>, of the acts adopted on a day of
    /// one of its adoption-stage results (<paramref name="votes"/>), the latest such day first (a law adopted again after a
    /// veto), matched by <see cref="LegalActMatch"/> against that day's bills with such a result. Nothing is read for a bill
    /// without one.
    /// </summary>
    private static async Task<LegalActInfo?> ActAsync(ParliamentDb db, Bill bill, IReadOnlyList<Vote> votes, CancellationToken cancellationToken)
    {
        var days = votes.Where(v => v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption)
            .Select(v => VilniusTime.DateOf(v.HeldAt)).Distinct().ToList();
        if (days.Count == 0)
        {
            return null;
        }

        var acts = await LegalActLookup.ForBillsAsync(db, new Dictionary<string, IReadOnlyList<DateOnly>> { [bill.Number] = days }, cancellationToken);
        return acts.GetValueOrDefault(bill.Number) is { } a
            ? new LegalActInfo(a.Kind, a.Number, a.Title, a.AdoptedOn, a.PublishedOn, a.InForceOn, a.InForceNote, a.RepealedOn, a.TarCode, a.Url)
            : null;
    }

    public async Task<IReadOnlyDictionary<Guid, ProposalInfo>> ProposalsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ProposalInfo>();
        }

        var list = ids.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.BillProposals.AsNoTracking().Where(p => list.Contains(p.Id))
            .Select(p => new
            {
                p.Id,
                p.RegisteredOn,
                p.Revision,
                p.Url,
                p.Withdrawn,
                p.Institution,
                Authors = (from a in db.BillProposalAuthors
                           join person in db.People on a.PersonId equals person.Id into matched
                           from person in matched.DefaultIfEmpty()
                           where a.ProposalId == p.Id
                           orderby a.Position
                           select new { a.Name, Mp = person == null ? null : new MpRef(person.Slug, person.FirstName, person.LastName) }).ToList(),
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(p => p.Id, p => new ProposalInfo(
            p.Id, p.RegisteredOn, p.Revision, p.Url, p.Withdrawn, p.Authors.Select(a => new ProposalAuthorInfo(a.Name, a.Mp)).ToList(), p.Institution));
    }

    public async Task<MpProposals?> MpProposalsAsync(string slug, int limit, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // One command: the MP's proposals (a few hundred at most), grouped by bill here.
        var rows = await (from person in db.People.AsNoTracking()
                          where person.Slug == slug
                          join a in db.BillProposalAuthors.AsNoTracking() on (Guid?)person.Id equals a.PersonId into mine
                          from a in mine.DefaultIfEmpty()
                          join p in db.BillProposals.AsNoTracking().Where(p => p.GoneAt == null) on a.ProposalId equals p.Id into made
                          from p in made.DefaultIfEmpty()
                          join b in db.Bills.AsNoTracking() on p.BillId equals b.Id into of
                          from b in of.DefaultIfEmpty()
                          select new
                          {
                              Number = b == null ? null : b.Number,
                              Title = b == null ? null : b.Title,
                              RegisteredOn = p == null ? (DateOnly?)null : p.RegisteredOn,
                              Withdrawn = p != null && p.Withdrawn,
                              Joint = p != null && db.BillProposalAuthors.Count(o => o.ProposalId == p.Id) > 1,
                          })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return null;
        }

        var bills = rows.Where(r => r.Number is not null)
            .GroupBy(r => (Number: r.Number!, Title: r.Title!))
            .Select(g => new MpProposalBill(
                new BillRef(g.Key.Number, g.Key.Title), g.Max(r => r.RegisteredOn!.Value), g.Count(), g.Count(r => r.Withdrawn), g.Count(r => r.Joint)))
            .OrderByDescending(b => b.LatestOn).ThenBy(b => b.Bill.Number, StringComparer.Ordinal)
            .ToList();
        return new MpProposals(bills.Take(Math.Max(0, limit)).ToList(), bills.Count);
    }

    /// <summary>
    /// Design 7.2, 8.12.1 (owner, 2026-12-07): the bills the Seimas considers together with <paramref name="bill"/>: those
    /// that share a sub-numbered agenda item with it in a sitting (<see cref="TogetherRules"/>) and the other bills of its
    /// votes (<paramref name="ofVotes"/>, a vote on a group of items), by number.
    /// </summary>
    private static async Task<IReadOnlyList<BillRef>> TogetherAsync(ParliamentDb db, Bill bill, IEnumerable<BillRef> ofVotes, CancellationToken cancellationToken)
    {
        var sittings = db.AgendaItems.Where(i => i.BillId == bill.Id && i.Number != null).Select(i => i.SittingId);
        var items = await (from i in db.AgendaItems.AsNoTracking()
                           join b in db.Bills.AsNoTracking() on i.BillId equals b.Id
                           where sittings.Contains(i.SittingId) && i.Number != null
                           select new { i.SittingId, ItemNumber = i.Number, BillNumber = b.Number, b.Title }).ToListAsync(cancellationToken);
        var titles = items.DistinctBy(i => i.BillNumber).ToDictionary(i => i.BillNumber, i => i.Title, StringComparer.Ordinal);
        var onAgenda = TogetherRules.Together(bill.Number, items.Select(i => (i.SittingId, (string?)i.ItemNumber, i.BillNumber)))
            .Select(n => new BillRef(n, titles[n]));
        return onAgenda.Concat(ofVotes.Where(b => b.Number != bill.Number))
            .DistinctBy(b => b.Number).OrderBy(b => b.Number, StringComparer.Ordinal).ToList();
    }

    public async Task<VoteDetail?> VoteAsync(long id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var row = await (from v in db.Votes.AsNoTracking()
                         join i in db.AgendaItems on v.AgendaItemId equals i.Id
                         join s in db.Sittings on i.SittingId equals s.Id
                         where v.Id == id
                         select new
                         {
                             v,
                             i.Title,
                             StartsAt = s.StartsAt ?? v.HeldAt,
                             // Design 8.29.1: no debate when the stenogram shows that nobody listed spoke, unless it has summaries.
                             Spoke = db.Speeches.Any(x => x.AgendaItemId == v.AgendaItemId)
                                 && (db.Debates.Any(d => d.AgendaItemId == v.AgendaItemId)
                                     || !db.DebateAttempts.Any(a => a.AgendaItemId == v.AgendaItemId && a.Outcome == DebateAttemptOutcomes.NobodySpoke)),
                         })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var bills = await BillsOfVotesAsync(db, [row.v], cancellationToken);
        var positions = await (from fp in db.FactionPositions.AsNoTracking()
                               join b in db.Bodies on fp.FactionId equals b.Id into bs
                               from b in bs.DefaultIfEmpty()
                               where fp.VoteId == id
                               select new { fp, b }).ToListAsync(cancellationToken);
        var factions = positions
            .Select(x => Split(x.fp, x.b is null ? null : Ref(x.b)))
            .OrderByDescending(f => f.For + f.Against + f.Abstain + f.DidNotVote).ThenBy(f => f.Label, StringComparer.Ordinal)
            .ToList();
        var ballots = (await (from b in db.Ballots.AsNoTracking()
                              join p in db.People on b.PersonId equals p.Id
                              where b.VoteId == id
                              select new { b, p }).ToListAsync(cancellationToken))
            .Select(x => new BallotInfo(new MpRef(x.p.Slug, x.p.FirstName, x.p.LastName), x.b.FactionLabel, Codes.Of(x.b.Choice)))
            .OrderBy(x => x.Mp.LastName, ByLithuanian).ThenBy(x => x.Mp.FirstName, ByLithuanian)
            .ToList();
        // Design 8.29.3, "On one vote": the item's other votes only link to the one its debate stands on.
        DebateInfo? debate = null;
        VoteRef? debateVote = null;
        if (row.Spoke)
        {
            var stands = DebateRules.VoteOf(
                await db.Votes.AsNoTracking().Where(v => v.AgendaItemId == row.v.AgendaItemId).ToListAsync(cancellationToken), v => (v.Kind, v.HeldAt, v.Id));
            if (stands.Id == id)
            {
                debate = await DebateAsync(db, row.v.AgendaItemId, id, cancellationToken);
            }
            else
            {
                debateVote = Ref(stands, await BillsOfVotesAsync(db, [stands], cancellationToken));
            }
        }

        return new VoteDetail(Summary(row.v, bills), row.StartsAt, row.Title, factions, ballots, row.v.KindOverride is not null, debate, debateVote);
    }

    /// <summary>
    /// Design 8.29: the speakers of an agenda item with their places at <paramref name="voteId"/> (<see cref="DebateRules.Place"/>)
    /// and their summaries; null when nobody spoke.
    /// </summary>
    internal static async Task<DebateInfo?> DebateAsync(ParliamentDb db, long agendaItemId, long voteId, CancellationToken cancellationToken)
    {
        var vote = await db.Votes.AsNoTracking().FirstAsync(v => v.Id == voteId, cancellationToken);
        return (await DebatesAsync(db, [vote], cancellationToken)).GetValueOrDefault(agendaItemId);
    }

    /// <summary>
    /// The debates of several agenda items, each at the one of its votes given, by the item (<see cref="DebateAsync"/>): the same few
    /// reads however many they are. An item nobody spoke on is missing.
    /// </summary>
    private static async Task<Dictionary<long, DebateInfo>> DebatesAsync(ParliamentDb db, IReadOnlyCollection<Vote> votes, CancellationToken cancellationToken)
    {
        var items = votes.Select(v => v.AgendaItemId).ToList();
        var speeches = (await db.Speeches.AsNoTracking().Where(s => items.Contains(s.AgendaItemId)).ToListAsync(cancellationToken))
            .GroupBy(s => s.AgendaItemId).ToDictionary(g => g.Key, g => g.ToList());
        if (speeches.Count == 0)
        {
            return [];
        }

        var voteIds = votes.Select(v => v.Id).ToList();
        var seimasIds = speeches.Values.SelectMany(l => l).Select(s => s.SeimasPersonId).OfType<long>().Distinct().ToList();
        var people = await db.People.AsNoTracking().Where(p => seimasIds.Contains(p.SeimasPersonId)).ToDictionaryAsync(p => p.SeimasPersonId, cancellationToken);
        var written = (await db.DebateSpeakers.AsNoTracking().Where(d => items.Contains(d.AgendaItemId)).ToListAsync(cancellationToken))
            .ToLookup(d => d.AgendaItemId);
        var named = await NamedMpsAsync(
            db, speeches.Values.SelectMany(l => l).Where(s => s.SeimasPersonId is null).Select(s => DebateRules.SpeakerKey(null, s.SpeakerName))
                .Concat(written.SelectMany(g => g).Select(d => d.RepliedBy).OfType<string>()), cancellationToken);
        var personIds = people.Values.Select(p => p.Id).Concat(named.Values.SelectMany(l => l).Select(m => m.Person.Id)).Distinct().ToList();
        var ballots = (await db.Ballots.AsNoTracking().Where(b => voteIds.Contains(b.VoteId) && personIds.Contains(b.PersonId)).ToListAsync(cancellationToken))
            .ToDictionary(b => (b.VoteId, b.PersonId));
        var withBallots = (await db.Votes.AsNoTracking().Where(v => voteIds.Contains(v.Id) && db.Ballots.Any(b => b.VoteId == v.Id)).Select(v => v.Id).ToListAsync(cancellationToken)).ToHashSet();
        var debates = await db.Debates.AsNoTracking().Where(d => items.Contains(d.AgendaItemId)).ToDictionaryAsync(d => d.AgendaItemId, cancellationToken);
        return votes.Where(v => speeches.ContainsKey(v.AgendaItemId)).ToDictionary(v => v.AgendaItemId, v => DebateOf(
            v, speeches[v.AgendaItemId], people, named, ballots, withBallots.Contains(v.Id), debates.GetValueOrDefault(v.AgendaItemId),
            debates.ContainsKey(v.AgendaItemId) ? written[v.AgendaItemId].ToDictionary(d => d.SpeakerKey, StringComparer.Ordinal) : []));
    }

    /// <summary>An MP found by name (<see cref="NamedMpsAsync"/>): one mandate, and the posts in the Seimas's leadership.</summary>
    private sealed record NamedMp(Person Person, DateOnly From, DateOnly? To, List<Membership> Leadership)
    {
        public bool SatOn(DateOnly day) => From <= day && (To is null || To >= day);

        public string? LeadershipOn(DateOnly day) =>
            Leadership.Where(m => m.From <= day && (m.To is null || m.To >= day)).OrderByDescending(m => m.From).ThenBy(m => m.Id).FirstOrDefault()?.Role;
    }

    /// <summary>
    /// The MPs behind the names the open data gives without an <c>asm_id</c> (design 8.29.1: an MP who presents a bill or a
    /// committee's conclusion), by the speaker's key ("name:…").
    /// </summary>
    private static async Task<Dictionary<string, List<NamedMp>>> NamedMpsAsync(ParliamentDb db, IEnumerable<string> keys, CancellationToken cancellationToken)
    {
        var names = keys.Select(DebateRules.NameOf).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0)
        {
            return [];
        }

        var found = await (from p in db.People.AsNoTracking()
                           join m in db.Mandates.AsNoTracking() on p.Id equals m.PersonId
                           where names.Contains(p.FirstName + " " + p.LastName)
                           select new { Person = p, m.From, m.To }).ToListAsync(cancellationToken);
        var ids = found.Select(f => f.Person.Id).Distinct().ToList();
        var leadership = ids.Count == 0 ? [] : await db.Memberships.AsNoTracking()
            .Where(m => ids.Contains(m.PersonId) && m.Role.StartsWith(DebateRules.SeimasLeadership)).ToListAsync(cancellationToken);
        return found.GroupBy(f => DebateRules.SpeakerKey(null, $"{f.Person.FirstName} {f.Person.LastName}"), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => new NamedMp(f.Person, f.From, f.To, leadership.Where(m => m.PersonId == f.Person.Id).ToList())).ToList(), StringComparer.Ordinal);
    }

    private static DebateInfo DebateOf(
        Vote vote, List<Speech> speeches, Dictionary<long, Person> people, Dictionary<string, List<NamedMp>> named, Dictionary<(long VoteId, Guid PersonId), Ballot> ballots, bool hasBallots, Debate? debate,
        Dictionary<string, DebateSpeaker> written)
    {
        // Only an MP sitting that day, and only when one alone has the name.
        var day = VilniusTime.DateOf(vote.HeldAt);
        NamedMp? Named(string key) => named.GetValueOrDefault(key)?.Where(m => m.SatOn(day)).ToList() is [var only] ? only : null;
        string? FactionOf(Person? person) => person is not null && ballots.TryGetValue((vote.Id, person.Id), out var b) ? b.FactionLabel : null;
        static MpRef? RefOf(Person? person) => person is null ? null : new MpRef(person.Slug, person.FirstName, person.LastName);

        var speakers = DebateRules.Speakers(speeches.Select(s => new SpeechLine(s.SeimasPersonId, s.SpeakerName, s.SpeakerRole, s.StartsAt, s.Id)))
            .Select(line =>
            {
                var person = line.SeimasPersonId is { } sid && people.TryGetValue(sid, out var p) ? p : null;
                var ballot = person is not null && ballots.TryGetValue((vote.Id, person.Id), out var b) ? b : null;
                var choice = !DebateRules.BallotIsSide(vote.Kind) ? null : ballot is not null ? Codes.Of(ballot.Choice) : hasBallots && person is not null ? BallotChoices.DidNotVote : null;
                var summary = written.GetValueOrDefault(line.Key);
                var presenter = line.SeimasPersonId is null ? Named(line.Key) : null;
                var mp = person ?? presenter?.Person;
                var place = DebateRules.Place(summary?.Motive, line.SeimasPersonId is not null, choice);
                return new DebateSpeakerInfo(
                    line.Key, RefOf(mp), line.Name,
                    line.SeimasPersonId is null ? DebateRules.Post(line.Role, presenter is not null, presenter?.LeadershipOn(day)) : null, FactionOf(mp), place.Column, place.Basis, place.Choice, summary?.Motive,
                    string.IsNullOrWhiteSpace(summary?.Text) ? null : summary.Text, line.Speeches);
            })
            .ToList();

        // Design 8.29.2, "The answer": who answered is another speaker, or someone the open data does not list, by name.
        var byKey = speakers.ToDictionary(s => s.Key, StringComparer.Ordinal);
        DebateReplyInfo? Reply(string key) =>
            written.GetValueOrDefault(key) is not { Reply: { } text, RepliedBy: { } by } ? null
            : byKey.TryGetValue(by, out var who) ? new DebateReplyInfo(by, who.Mp, who.Name, who.Role, who.FactionLabel, text)
            : DebateRules.NameOf(by) is { } name ? new DebateReplyInfo(
                by, RefOf(Named(by)?.Person), name, DebateRules.Post(null, Named(by) is not null, Named(by)?.LeadershipOn(day)), FactionOf(Named(by)?.Person), text)
            : null;
        speakers = speakers.Select(s => s with { Reply = Reply(s.Key) }).ToList();
        return new DebateInfo(
            speeches.Min(s => s.StartsAt), speeches.Max(s => s.EndsAt), debate?.StenogramUrl, debate?.Source, debate?.WrittenAt, speakers);
    }

    public async Task<VoteHistoryPage> VoteHistoryAsync(VoteHistoryFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var votes = filter.Kind switch
        {
            VoteHistoryKind.All => db.Votes.AsNoTracking(),
            VoteHistoryKind.Adoptions => db.Votes.AsNoTracking().Where(v => v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption),
            _ => db.Votes.AsNoTracking().Where(v => v.Kind == VoteKind.StageResult),
        };

        // "Held on that day or earlier": before the next Vilnius midnight. The last day there is has no next one.
        if (filter.Until is { } until && until < DateOnly.MaxValue)
        {
            var stop = VilniusTime.StartOf(until.AddDays(1));
            votes = votes.Where(v => v.HeldAt < stop);
        }

        // One row for each bill a vote is on (a vote on a group of items is on several, design 7.2), and one for a vote without
        // a bill, which only "Visi balsavimai" lists.
        var rows = from v in votes
                   join l in db.VoteBills on v.Id equals l.VoteId into links
                   from l in links.DefaultIfEmpty()
                   join b in db.Bills on l.BillId equals b.Id into found
                   from b in found.DefaultIfEmpty()
                   select new { v, b };
        if (filter.Kind != VoteHistoryKind.All)
        {
            rows = rows.Where(r => r.b != null);
        }

        // The search of bills (design 8.12.5) is the Appeals module's; the host passes the numbers it kept, and the rows are
        // filtered by those bills in the database.
        if (filter.BillNumbers is { } numbers)
        {
            rows = rows.Where(r => r.b != null && numbers.Contains(r.b.Number));
        }

        // "Aktualūs (n) · Visi (m)" (design 8.18): both counted, whichever is shown.
        var marked = filter.Marked;
        var ofInterest = rows.Where(r => r.b != null && marked.Contains(r.b.Number));
        var lists = new MarkedVotes(await rows.CountAsync(cancellationToken), marked.Count == 0 ? 0 : await ofInterest.CountAsync(cancellationToken));
        var (kept, total) = filter.MarkedOnly ? (ofInterest, lists.Marked) : (rows, lists.All);
        var offset = Offset(filter.Cursor);
        var limit = Math.Clamp(filter.Limit, 1, 300);
        var page = await (from r in kept
                          join i in db.AgendaItems on r.v.AgendaItemId equals i.Id
                          orderby r.v.HeldAt descending, r.v.Id descending, r.b!.Number
                          select new { r.v, r.b, i.Title }).Skip(offset).Take(limit).ToListAsync(cancellationToken);
        var bills = await BillsOfVotesAsync(db, page.Select(r => r.v), cancellationToken);
        var next = offset + limit < total ? (offset + limit).ToString(CultureInfo.InvariantCulture) : null;
        return new VoteHistoryPage(
            page.Select(r => new VoteHistoryItem(Summary(r.v, bills, r.b is null ? null : new BillRef(r.b.Number, r.b.Title)), r.Title)).ToList(), total, next, lists);
    }

    public async Task<ImportsInfo> ImportsAsync(CancellationToken cancellationToken) =>
        (await cache.GetOrCreateAsync(ImportsCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            var success = await db.ImportRuns.AsNoTracking().Where(r => r.Status == ImportStatuses.Succeeded).MaxAsync(r => r.FinishedAt, cancellationToken);
            var last = await db.ImportRuns.AsNoTracking().OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(cancellationToken);
            return new ImportsInfo(success, last?.StartedAt, last?.Status, await notice.IsParliamentDataInventedAsync(cancellationToken));
        }))!;

    public async Task<ImportLog> ImportLogAsync(DateOnly day, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var from = VilniusTime.StartOf(day);
        var to = VilniusTime.StartOf(day.AddDays(1));
        var runs = await db.ImportRuns.AsNoTracking().Where(r => r.StartedAt >= from && r.StartedAt < to)
            .OrderByDescending(r => r.StartedAt).ToListAsync(cancellationToken);
        var before = await db.ImportRuns.AsNoTracking().Where(r => r.StartedAt < from).MaxAsync(r => (DateTimeOffset?)r.StartedAt, cancellationToken);
        var after = await db.ImportRuns.AsNoTracking().Where(r => r.StartedAt >= to).MinAsync(r => (DateTimeOffset?)r.StartedAt, cancellationToken);

        var runIds = runs.Select(r => r.Id).ToList();
        var changes = await db.ImportChanges.AsNoTracking().Where(c => runIds.Contains(c.ImportRunId))
            .GroupBy(c => new { c.ImportRunId, c.Kind, c.Subject })
            .Select(g => new { g.Key.ImportRunId, g.Key.Kind, g.Key.Subject, Count = g.Sum(c => c.Count) })
            .ToListAsync(cancellationToken);

        // Only the things shown are looked up: the first few of each kind in each run.
        var shown = changes.GroupBy(c => (c.ImportRunId, c.Kind))
            .SelectMany(g => g.Where(c => c.Subject is not null).OrderBy(c => c.Subject, StringComparer.Ordinal).Take(ImportLog.ItemsShown))
            .ToList();
        var sittingIds = shown.Where(c => IsAboutSitting(c.Kind)).Select(c => Long(c.Subject!)).OfType<long>().Distinct().ToList();
        var voteIds = shown.Where(c => c.Kind is ImportChangeKinds.VoteAdded or ImportChangeKinds.VoteResult).Select(c => Long(c.Subject!)).OfType<long>().Distinct().ToList();
        var billNumbers = shown.Where(c => c.Kind == ImportChangeKinds.BillAdded).Select(c => c.Subject!).Distinct().ToList();

        var sittings = await db.Sittings.AsNoTracking().Where(x => sittingIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => new ImportLogSitting(x.Id, x.Number, x.StartsAt ?? x.PlannedStartsAt), cancellationToken);
        var votes = await db.Votes.AsNoTracking().Where(v => voteIds.Contains(v.Id)).ToListAsync(cancellationToken);
        var voteBills = await BillsOfVotesAsync(db, votes, cancellationToken);
        var voteRefs = votes.ToDictionary(v => v.Id, v => Ref(v, voteBills));
        var bills = await db.Bills.AsNoTracking().Where(b => billNumbers.Contains(b.Number))
            .ToDictionaryAsync(b => b.Number, b => new BillRef(b.Number, b.Title), cancellationToken);
        var itemIds = shown.Where(c => c.Kind == ImportChangeKinds.Speeches).Select(c => Long(c.Subject!)).OfType<long>().Distinct().ToList();
        var topics = await (from i in db.AgendaItems.AsNoTracking()
                            where itemIds.Contains(i.Id)
                            join b in db.Bills.AsNoTracking() on i.BillId equals b.Id into ib
                            from b in ib.DefaultIfEmpty()
                            select new { i.Id, i.Title, Number = b != null ? b.Number : i.Number, i.Stage })
            .ToDictionaryAsync(x => x.Id, x => new ImportLogTopic(x.Title, x.Number, x.Stage), cancellationToken);

        ImportLogItem? Item(string kind, string subject, int count)
        {
            if (IsAboutSitting(kind))
            {
                return Long(subject) is { } id ? new ImportLogItem(count, sittings.GetValueOrDefault(id) ?? new ImportLogSitting(id, null, null), null, null, null) : null;
            }

            return kind switch
            {
                ImportChangeKinds.VoteAdded or ImportChangeKinds.VoteResult =>
                    Long(subject) is { } id && voteRefs.TryGetValue(id, out var vote) ? new ImportLogItem(count, null, vote, null, null) : null,
                ImportChangeKinds.BillAdded => new ImportLogItem(count, null, null, bills.GetValueOrDefault(subject) ?? new BillRef(subject, ""), null),
                ImportChangeKinds.Speeches =>
                    Long(subject) is { } id && topics.TryGetValue(id, out var topic) ? new ImportLogItem(count, null, null, null, null, topic) : null,
                ImportChangeKinds.Other => new ImportLogItem(count, null, null, null, null, null, subject),
                ImportChangeKinds.ApprovedAgenda =>
                    DateOnly.TryParseExact(subject, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? new ImportLogItem(count, null, null, null, d) : null,
                _ => null,
            };
        }

        var byRun = changes.ToLookup(c => c.ImportRunId);
        var result = runs.Select(r => new ImportLogRun(
            r.StartedAt,
            r.FinishedAt,
            r.Status,
            r.Status == ImportStatuses.Failed && r.Error == ImportRunProblems.Abandoned,
            r.Source.Contains(" forced: ", StringComparison.Ordinal),
            r.Requests,
            r.ChangedAnswers,
            r.Changes,
            byRun[r.Id].GroupBy(c => c.Kind)
                .OrderBy(g => KindOrder(g.Key))
                .Select(g => new ImportLogChange(
                    g.Key,
                    g.Sum(c => c.Count),
                    g.Where(c => c.Subject is not null).OrderBy(c => c.Subject, StringComparer.Ordinal).Take(ImportLog.ItemsShown)
                        .Select(c => Item(g.Key, c.Subject!, c.Count)).OfType<ImportLogItem>()
                        .OrderBy(i => i.Sitting?.At ?? i.Vote?.HeldAt ?? DateTimeOffset.MaxValue).ThenBy(i => i.Bill?.Number, StringComparer.Ordinal).ThenBy(i => i.Day)
                        .ToList(),
                    Math.Max(0, g.Count(c => c.Subject is not null) - ImportLog.ItemsShown)))
                .ToList(),
            ImportRunProblems.Of(r.Status, r.Error)?.Code,
            ImportRunProblems.Of(r.Status, r.Error)?.Detail)).ToList();
        // Design 7.2: what staff and the moderators' AI agent entered from e-seimas that day, never who.
        var entries = (await db.AgendaEntries.AsNoTracking().Where(e => e.EnteredAt >= from && e.EnteredAt < to).ToListAsync(cancellationToken))
            .Select(e => new ImportLogEntry(e.EnteredAt, ImportLogEntryKinds.AgendaEntered, e.PlannedDate,
                new ImportLogAgenda(e.Rows, e.Added, e.Changed, e.Removed, e.CreatedBills), null, null))
            .ToList();
        // Design 8.32.2: the committees' days entered from lrs.lt, with the committee's name as it is now.
        var committeeEntries = await db.CommitteeEntries.AsNoTracking().Where(e => e.EnteredAt >= from && e.EnteredAt < to)
            .Join(db.Bodies.AsNoTracking(), e => e.BodyId, b => b.Id, (e, b) => new { Entry = e, b.Slug, b.Name })
            .ToListAsync(cancellationToken);
        entries.AddRange(committeeEntries.Select(c => new ImportLogEntry(c.Entry.EnteredAt, ImportLogEntryKinds.CommitteeAgendaEntered, c.Entry.Day,
            new ImportLogAgenda(c.Entry.Rows, c.Entry.Added, c.Entry.Changed, c.Entry.Removed, c.Entry.CreatedBills), null, null,
            new CommitteeRef(c.Slug, c.Name))));
        var debates = await db.Debates.AsNoTracking().Where(d => d.WrittenAt >= from && d.WrittenAt < to).ToListAsync(cancellationToken);
        if (debates.Count > 0)
        {
            var items = debates.Select(d => d.AgendaItemId).ToList();
            var itemVotes = (await db.Votes.AsNoTracking().Where(v => items.Contains(v.AgendaItemId)).ToListAsync(cancellationToken))
                .GroupBy(v => v.AgendaItemId).ToDictionary(g => g.Key, g => DebateRules.VoteOf(g, v => (v.Kind, v.HeldAt, v.Id)));
            var debateBills = await BillsOfVotesAsync(db, itemVotes.Values, cancellationToken);
            entries.AddRange(debates.Where(d => itemVotes.ContainsKey(d.AgendaItemId)).Select(d => new ImportLogEntry(
                d.WrittenAt, ImportLogEntryKinds.DebateSummaries, null, null, Ref(itemVotes[d.AgendaItemId], debateBills), d.Source)));
        }

        // Design 7.2: the e-seimas reads that failed or were held, a problem once a day with its count.
        var problems = await db.ReadingProblems.AsNoTracking().Where(p => p.FirstAt >= from && p.FirstAt < to)
            .OrderByDescending(p => p.LastAt)
            .Select(p => new ImportLogProblem(p.FirstAt, p.LastAt, p.Times, p.Source, p.Address, p.Day, p.Code, p.Detail))
            .ToListAsync(cancellationToken);

        return new ImportLog(
            day, before is { } b2 ? VilniusTime.DateOf(b2) : null, after is { } a ? VilniusTime.DateOf(a) : null, result,
            entries.OrderByDescending(e => e.At).ToList(), problems);
    }

    private static bool IsAboutSitting(string kind) => kind is ImportChangeKinds.SittingListed or ImportChangeKinds.SittingStarted
        or ImportChangeKinds.SittingEnded or ImportChangeKinds.AgendaAdded or ImportChangeKinds.AgendaRemoved;

    private static long? Long(string text) => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>The order a run's kinds are shown in: the sittings, their agendas, the votes, the bills, the rest.</summary>
    private static int KindOrder(string kind) => Array.IndexOf(ImportChangeOrder, kind) is var i and >= 0 ? i : ImportChangeOrder.Length;

    private static readonly string[] ImportChangeOrder =
    [
        ImportChangeKinds.SittingStarted, ImportChangeKinds.SittingEnded, ImportChangeKinds.SittingListed, ImportChangeKinds.AgendaAdded,
        ImportChangeKinds.AgendaRemoved, ImportChangeKinds.ApprovedAgenda, ImportChangeKinds.VoteAdded, ImportChangeKinds.VoteResult,
        ImportChangeKinds.BillAdded, ImportChangeKinds.Speeches, ImportChangeKinds.Members, ImportChangeKinds.Other,
    ];

    public async Task<IReadOnlyList<VoteSummary>> StageResultsOfLastDaysAsync(int days, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // Stage results on bills: one for each bill a vote is on (a vote on a group of items is on several, design 7.2).
        var stageResults = from l in db.VoteBills.AsNoTracking()
                           join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                           join b in db.Bills.AsNoTracking() on l.BillId equals b.Id
                           where v.Kind == VoteKind.StageResult
                           select new { v, b };

        // Day by day back from the latest stage result: the start of its Vilnius day bounds the next look (one query a day).
        DateTimeOffset? since = null;
        for (var day = 0; day < days; day++)
        {
            var earlier = since is { } before ? stageResults.Where(r => r.v.HeldAt < before) : stageResults;
            var latest = await earlier.OrderByDescending(r => r.v.HeldAt).Select(r => (DateTimeOffset?)r.v.HeldAt).FirstOrDefaultAsync(cancellationToken);
            if (latest is null)
            {
                break;
            }

            since = VilniusTime.StartOf(VilniusTime.DateOf(latest.Value));
        }

        if (since is null)
        {
            return [];
        }

        var rows = await stageResults
            .Where(r => r.v.HeldAt >= since)
            .OrderByDescending(r => r.v.HeldAt).ThenByDescending(r => r.v.Id).ThenBy(r => r.b.Number)
            .Take(200)
            .ToListAsync(cancellationToken);
        var bills = await BillsOfVotesAsync(db, rows.Select(r => r.v), cancellationToken);
        return rows.Select(r => Summary(r.v, bills, new BillRef(r.b.Number, r.b.Title))).ToList();
    }

    public async Task<IReadOnlyList<DayStageResult>> StageResultsOfAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(billNumbers);
        if (billNumbers.Count == 0)
        {
            return [];
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // The bills' stage results through vote_bill, so a vote on a group of items is on each of its bills (design 7.2).
        var rows = from l in db.VoteBills.AsNoTracking()
                   join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                   join b in db.Bills.AsNoTracking() on l.BillId equals b.Id
                   where v.Kind == VoteKind.StageResult && billNumbers.Contains(b.Number)
                   select new { b.Number, v };
        var found = await rows
            .Select(r => new { r.Number, r.v.Id, r.v.HeldAt, r.v.IsConsensus, r.v.HasResult, r.v.For, r.v.Against, r.v.Abstain, r.v.Voted, r.v.Seats, r.v.Stage })
            .ToListAsync(cancellationToken);
        return DayStageResultRules.LatestOfEachDay(found.Select(r => new DayStageResult(
            r.Number, VilniusTime.DateOf(r.HeldAt), r.Id, r.HeldAt, r.IsConsensus, r.HasResult, new VoteTotalsInfo(r.For, r.Against, r.Abstain, r.Voted, r.Seats), Codes.Of(r.Stage))));
    }

    public async Task<AgendaReadInfo> AgendaReadAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var last = await db.AgendaSnapshots.AsNoTracking()
            .Where(s => s.Failure == null)
            .OrderByDescending(s => s.LastFetchedAt)
            .Select(s => new { FetchedAt = s.LastFetchedAt, s.Url })
            .FirstOrDefaultAsync(cancellationToken);
        var entered = await db.AgendaEntries.AsNoTracking()
            .OrderByDescending(e => e.EnteredAt)
            .Select(e => new { e.EnteredAt, e.SourceUrl })
            .FirstOrDefaultAsync(cancellationToken);

        // Design 8.4: the later of the two, with its address.
        return entered is not null && (last is null || entered.EnteredAt > last.FetchedAt)
            ? new AgendaReadInfo(entered.EnteredAt, entered.SourceUrl)
            : new AgendaReadInfo(last?.FetchedAt, last?.Url);
    }

    // ---- Shared pieces ------------------------------------------------------------------------------------------------

    private static Task<Term?> CurrentTermRowAsync(ParliamentDb db, CancellationToken cancellationToken) => CurrentTerm.FindAsync(db, cancellationToken);

    /// <summary>Every MP of the term with the faction of today (none in the mixed group; the last one, for a former MP).</summary>
    private async Task<Dictionary<Guid, MpSummary>> SummariesAsync(ParliamentDb db, int termId, CancellationToken cancellationToken)
    {
        var today = Today;
        var people = await (from m in db.Mandates.AsNoTracking()
                            join p in db.People on m.PersonId equals p.Id
                            where m.TermId == termId
                            select new { p, m }).ToListAsync(cancellationToken);
        var others = (await (from m in db.Memberships.AsNoTracking()
                             join b in db.Bodies on m.BodyId equals b.Id
                             where b.TermId == termId
                                 && (m.Role == OutsideFactionsRule.Speaker || m.Role == OutsideFactionsRule.SpeakerFeminine
                                     || (b.Kind == BodyKind.Group && b.Name.StartsWith(OutsideFactionsRule.MixedGroup)))
                             select new { m.PersonId, Membership = new OtherMembership(b.Name, b.Kind, m.Role, m.From, m.To) }).ToListAsync(cancellationToken))
            .ToLookup(o => o.PersonId, o => o.Membership);
        var factions = await (from m in db.Memberships.AsNoTracking()
                              join b in db.Bodies on m.BodyId equals b.Id
                              where b.TermId == termId && b.Kind == BodyKind.Faction
                              select new { m.PersonId, Span = new FactionSpan(m.BodyId, m.From, m.To), b }).ToListAsync(cancellationToken);
        var spans = factions.ToLookup(f => f.PersonId, f => f.Span);
        var bodies = factions.Select(f => f.b).DistinctBy(b => b.Id).ToDictionary(b => b.Id);
        return people.ToDictionary(x => x.p.Id, x =>
        {
            // A sitting MP's faction is today's, or none (the mixed group is not a faction, so it has a field of its own); a former MP's, the last one.
            var sitting = CurrentTerm.IsSitting(x.m, today);
            var faction = FactionMembershipRule.Current(spans[x.p.Id], sitting, today);
            return new MpSummary(x.p.Slug, x.p.FirstName, x.p.LastName, x.p.Gender, sitting, faction is { } id ? Ref(bodies[id]) : null, x.m.NominatingParty)
            {
                OutsideFactions = sitting && faction is null ? OutsideFactionsRule.Place(others[x.p.Id], today) : null,
            };
        });
    }

    private static async Task<(Person Person, Mandate Mandate, Term Term)?> MpContextAsync(ParliamentDb db, string slug, CancellationToken cancellationToken)
    {
        var person = await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug, cancellationToken);
        if (person is null)
        {
            return null;
        }

        var current = await CurrentTermRowAsync(db, cancellationToken);
        var mandate = await db.Mandates.AsNoTracking().Where(m => m.PersonId == person.Id)
            .OrderByDescending(m => current != null && m.TermId == current.Id).ThenByDescending(m => m.TermId).FirstOrDefaultAsync(cancellationToken);
        if (mandate is null)
        {
            return null;
        }

        var term = await db.Terms.AsNoTracking().FirstAsync(t => t.Id == mandate.TermId, cancellationToken);
        return (person, mandate, term);
    }

    /// <summary>The votes of the term held during the mandate.</summary>
    private static IQueryable<Vote> VotesOf(ParliamentDb db, Mandate mandate, int termId)
    {
        var start = VilniusTime.StartOf(mandate.From);
        var stop = mandate.To is { } last ? VilniusTime.StartOf(last.AddDays(1)) : new DateTimeOffset(3000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return from v in db.Votes.AsNoTracking()
               join i in db.AgendaItems on v.AgendaItemId equals i.Id
               join s in db.Sittings on i.SittingId equals s.Id
               join ses in db.Sessions on s.SessionId equals ses.Id
               where ses.TermId == termId && v.HeldAt >= start && v.HeldAt < stop
               select v;
    }

    /// <summary>The given votes, in their order, with the MP's choice and the faction's split.</summary>
    private static async Task<IReadOnlyList<MpVote>> RowsOfAsync(ParliamentDb db, Person person, IReadOnlyList<Vote> votes, CancellationToken cancellationToken)
    {
        var ids = votes.Select(v => v.Id).ToList();
        var ballots = await db.Ballots.AsNoTracking().Where(b => b.PersonId == person.Id && ids.Contains(b.VoteId)).ToDictionaryAsync(b => b.VoteId, cancellationToken);
        var positions = await (from fp in db.FactionPositions.AsNoTracking()
                               join b in db.Bodies on fp.FactionId equals b.Id into bs
                               from b in bs.DefaultIfEmpty()
                               where ids.Contains(fp.VoteId)
                               select new { fp, b }).ToListAsync(cancellationToken);
        var bills = await BillsOfVotesAsync(db, votes, cancellationToken);

        return votes.Select(v =>
        {
            if (v.IsConsensus || !v.HasResult)
            {
                return new MpVote(Ref(v, bills), null, null);
            }

            var ballot = ballots.GetValueOrDefault(v.Id);
            var split = ballot?.FactionLabel is { } label
                ? positions.Where(p => p.fp.VoteId == v.Id && p.fp.FactionLabel == label.Trim()).Select(p => Split(p.fp, p.b is null ? null : Ref(p.b))).FirstOrDefault()
                : null;
            return new MpVote(Ref(v, bills), Codes.Of(ballot?.Choice ?? BallotChoice.DidNotVote), split);
        }).ToList();
    }

    /// <summary>The bills of each given vote (design 7.2), the main one first, then by number; a vote without a bill has none.</summary>
    private static async Task<Dictionary<long, IReadOnlyList<BillRef>>> BillsOfVotesAsync(ParliamentDb db, IEnumerable<Vote> votes, CancellationToken cancellationToken)
    {
        var main = votes.DistinctBy(v => v.Id).ToDictionary(v => v.Id, v => v.BillId);
        var ids = main.Keys.ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await (from l in db.VoteBills.AsNoTracking()
                          join b in db.Bills.AsNoTracking() on l.BillId equals b.Id
                          where ids.Contains(l.VoteId)
                          select new { l.VoteId, b.Id, b.Number, b.Title }).ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.VoteId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<BillRef>)g.OrderBy(r => r.Id == main[g.Key] ? 0 : 1).ThenBy(r => r.Number, StringComparer.Ordinal)
                .Select(r => new BillRef(r.Number, r.Title)).ToList());
    }

    /// <param name="bill">The bill the row is about (<see cref="VoteRef.Bill"/>); without one, the vote's main bill.</param>
    private static VoteSummary Summary(Vote v, IReadOnlyDictionary<long, IReadOnlyList<BillRef>> bills, BillRef? bill = null) =>
        new(Ref(v, bills, bill), new VoteTotalsInfo(v.For, v.Against, v.Abstain, v.Voted, v.Seats), v.OfficialNote) { AdoptedByStatus = v.AdoptedByStatus };

    /// <param name="bill">The bill the row is about (<see cref="VoteRef.Bill"/>); without one, the vote's main bill.</param>
    private static VoteRef Ref(Vote v, IReadOnlyDictionary<long, IReadOnlyList<BillRef>> bills, BillRef? bill = null)
    {
        var all = bills.GetValueOrDefault(v.Id) ?? [];
        return new(v.Id, v.HeldAt, v.Wording, Codes.Of(v.Kind), Codes.Of(v.Stage), v.IsConsensus, v.HasResult, bill ?? (v.BillId is null || all.Count == 0 ? null : all[0]), all);
    }

    private static FactionSplit Split(FactionPositionRow p, BodyRef? faction) =>
        new(p.FactionLabel, faction, Codes.Of(p.Position), p.For, p.Against, p.Abstain, p.DidNotVote);

    private static BodyRef Ref(Body b) => new(b.Slug, b.Name, Codes.Of(b.Kind));

    private static TermInfo ToInfo(Term t) => new(t.Id, t.Name, t.From, t.To);

    private static MpStatisticsInfo ToInfo(MpStat s)
    {
        var stats = new MpStatistics(s.VotesHeld, s.VotesTakenPart, s.VotesWithFactionPosition, s.VotedWithFaction, s.FreeVotes);
        return new MpStatisticsInfo(s.VotesHeld, s.VotesTakenPart, stats.Participation, s.VotesWithFactionPosition, s.VotedWithFaction, stats.WithFaction, s.FreeVotes);
    }

    private static int Offset(string? cursor) =>
        int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var offset) ? offset : 0;

    private static TPage Page<TItem, TPage>(List<TItem> all, string? cursor, int limit, Func<IReadOnlyList<TItem>, int, string?, TPage> make)
    {
        var offset = Offset(cursor);
        limit = Math.Clamp(limit, 1, 200);
        var items = all.Skip(offset).Take(limit).ToList();
        var next = offset + limit < all.Count ? (offset + limit).ToString(CultureInfo.InvariantCulture) : null;
        return make(items, all.Count, next);
    }

    /// <summary>Lower case without diacritics, for search: "Ąžuolaitis" matches "azuolaitis" (<see cref="SearchText"/>).</summary>
    internal static string Fold(string text) => SearchText.Fold(text);
}
