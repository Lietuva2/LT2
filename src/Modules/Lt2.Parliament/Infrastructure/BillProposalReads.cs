using System.Linq.Expressions;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.Parsing;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Infrastructure;

/// <summary><see cref="IBillProposals"/> (design 8.33): proposals with their descriptions, each open or not by <see cref="ProposalRules.IsOpen"/>.</summary>
internal sealed class BillProposalReads(
    IDbContextFactory<ParliamentDb> contexts, IBillCatalogue bills, IHandledRejections handled, TimeProvider clock) : IBillProposals
{
    public async Task<ProposalFacts?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await FactsAsync(db, p => p.Id == id, cancellationToken)).SingleOrDefault().Facts;
    }

    public async Task<IReadOnlyList<ProposalFacts>> OfBillsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        if (billNumbers.Count == 0)
        {
            return [];
        }

        var list = billNumbers.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await FactsAsync(db, p => db.Bills.Any(b => b.Id == p.BillId && list.Contains(b.Number)), cancellationToken)).Select(f => f.Facts).ToList();
    }

    public async Task<IReadOnlyList<ProposalFacts>> OfIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var list = ids.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await FactsAsync(db, p => list.Contains(p.Id), cancellationToken)).Select(f => f.Facts).ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, ProposalTitle>> TitlesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ProposalTitle>();
        }

        var list = ids.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from p in db.BillProposals.AsNoTracking()
                          join b in db.Bills.AsNoTracking() on p.BillId equals b.Id
                          join d in db.ProposalDescriptions.AsNoTracking() on p.Id equals d.ProposalId
                          where list.Contains(p.Id) && p.GoneAt == null
                          select new
                          {
                              p.Id,
                              b.Number,
                              d.Title,
                              d.Source,
                              d.FirstWrittenAt,
                              p.Institution,
                              Names = db.BillProposalAuthors.Where(a => a.ProposalId == p.Id).OrderBy(a => a.Position).Select(a => a.Name).ToList(),
                          })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(
            r => r.Id,
            r => new ProposalTitle(r.Id, r.Number, r.Title, r.Source == Lt2.Vocabulary.DescriptionSources.Ai, new ProposalMakers(r.Names, r.Institution), r.FirstWrittenAt));
    }

    public async Task<IReadOnlyList<ProposalFacts>> OpenDescribedAsync(IReadOnlyCollection<string>? numbers, CancellationToken cancellationToken)
    {
        if (numbers is { Count: 0 })
        {
            return [];
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await FactsAsync(
                db,
                p => !p.Withdrawn && db.ProposalDescriptions.Any(d => d.ProposalId == p.Id)
                    && (numbers == null || db.Bills.Any(b => b.Id == p.BillId && numbers.Contains(b.Number))),
                cancellationToken))
            .Select(f => f.Facts).Where(f => f.Open).ToList();
    }

    public async Task<IReadOnlyList<ListedProposal>> ListedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from p in db.BillProposals.AsNoTracking()
                      join b in db.Bills.AsNoTracking() on p.BillId equals b.Id
                      where p.ListedAt >= since && p.GoneAt == null && !p.Withdrawn
                      orderby p.ListedAt, b.Number
                      select new ListedProposal(p.Id, b.Number, p.RegisteredOn, p.ListedAt!.Value))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MpProposal>> OfMpAsync(long seimasPersonId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from p in db.BillProposals.AsNoTracking()
                      join b in db.Bills.AsNoTracking() on p.BillId equals b.Id
                      where p.GoneAt == null && db.BillProposalAuthors.Any(a => a.ProposalId == p.Id && db.People.Any(m => m.Id == a.PersonId && m.SeimasPersonId == seimasPersonId))
                      select new MpProposal(p.Id, b.Number))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<long>>> MpsOfAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<long>>();
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from a in db.BillProposalAuthors.AsNoTracking()
                          join p in db.BillProposals on a.ProposalId equals p.Id
                          join m in db.People on a.PersonId equals m.Id
                          where ids.Contains(a.ProposalId) && p.GoneAt == null
                          select new { a.ProposalId, m.SeimasPersonId })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.ProposalId).ToDictionary(g => g.Key, g => (IReadOnlyList<long>)g.Select(r => r.SeimasPersonId).Distinct().ToList());
    }

    public async Task<IReadOnlyDictionary<Guid, ProposalMakers>> MakersAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ProposalMakers>();
        }

        var list = ids.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.BillProposals.AsNoTracking().Where(p => list.Contains(p.Id))
            .Select(p => new
            {
                p.Id,
                p.Institution,
                Names = db.BillProposalAuthors.Where(a => a.ProposalId == p.Id).OrderBy(a => a.Position).Select(a => a.Name).ToList(),
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Id, r => new ProposalMakers(r.Names, r.Institution));
    }

    public async Task<VotedProposalFact?> OfVoteAsync(long voteId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var vote = await db.Votes.AsNoTracking().Where(v => v.Id == voteId && v.Kind == VoteKind.Amendment)
            .Select(v => new { v.Wording, v.BillId, Bills = db.VoteBills.Where(vb => vb.VoteId == v.Id).Select(vb => vb.BillId).ToList() })
            .SingleOrDefaultAsync(cancellationToken);
        if (vote is null || vote.Bills.Count == 0 || ProposalVoteRules.Read(vote.Wording) is null)
        {
            return null;
        }

        var (listed, amendments, considered) = await ToMatchAsync(db, vote.Bills, cancellationToken);
        if (ProposalVoteRules.VotedOn(listed, amendments, considered).GetValueOrDefault(voteId) is not { } on)
        {
            return null;
        }

        // One document listed for several bills: the described one, of the bill the vote's page leads with when it can be.
        var ids = on.Select(o => o.ProposalId).ToList();
        var (facts, _) = (await FactsAsync(db, p => ids.Contains(p.Id), cancellationToken))
            .OrderByDescending(f => f.Facts.Described).ThenByDescending(f => f.BillId == vote.BillId).ThenBy(f => f.Facts.BillNumber, StringComparer.Ordinal).FirstOrDefault();
        return facts is null ? null : new VotedProposalFact(facts, on.First(o => o.ProposalId == facts.Id).Part);
    }

    /// <summary>
    /// The listed proposals <paramref name="which"/> finds, the newest first, each with its bill's id: one command for them, one
    /// for their bills' stage results, which bills ended (<see cref="EndedAsync"/>), what the Seimas decided on each
    /// (<see cref="DecisionsAsync"/>) and what the main committee thought of it (<see cref="OpinionsAsync"/>).
    /// </summary>
    internal async Task<IReadOnlyList<(ProposalFacts Facts, Guid BillId)>> FactsAsync(
        ParliamentDb db, Expression<Func<BillProposal, bool>> which, CancellationToken cancellationToken)
    {
        var rows = await (from p in db.BillProposals.AsNoTracking().Where(p => p.GoneAt == null).Where(which)
                          join b in db.Bills.AsNoTracking() on p.BillId equals b.Id
                          join d in db.ProposalDescriptions.AsNoTracking() on p.Id equals d.ProposalId into described
                          from d in described.DefaultIfEmpty()
                          orderby p.RegisteredOn descending, p.Revision descending, p.Url
                          select new
                          {
                              p.Id,
                              p.BillId,
                              b.Number,
                              p.RegisteredOn,
                              p.Withdrawn,
                              p.WithdrawnAt,
                              Title = d == null ? null : d.Title,
                              Text = d == null ? null : d.Text,
                              Source = d == null ? null : d.Source,
                              FirstWrittenAt = d == null ? (DateTimeOffset?)null : d.FirstWrittenAt,
                          }).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var billIds = rows.Select(r => r.BillId).Distinct().ToList();
        var voted = await StageResultsAsync(db, billIds, cancellationToken);
        var decisions = await DecisionsAsync(db, billIds, cancellationToken);
        var opinions = await OpinionsAsync(db, rows.DistinctBy(r => r.BillId).ToDictionary(r => r.Number, r => r.BillId), cancellationToken);
        var ended = await EndedAsync(db, rows.DistinctBy(r => r.BillId).ToDictionary(r => r.BillId, r => r.Number), cancellationToken);
        return rows.Select(r =>
        {
            var decided = decisions.GetValueOrDefault(r.Id) ?? [];
            var open = ProposalRules.IsOpen(r.Withdrawn, voted.ContainsKey((r.BillId, BillStage.Adoption)) || ended.Contains(r.BillId), ProposalVoteRules.Settles(decided));
            return (new ProposalFacts(r.Id, r.Number, r.RegisteredOn, r.Withdrawn, open, r.Title, r.Text, r.Source, r.FirstWrittenAt)
            {
                Decisions = r.Withdrawn ? [] : decided,
                Opinion = opinions.GetValueOrDefault(r.Id),
                ConsideredOn = open && decided.Count == 0 && voted.TryGetValue((r.BillId, BillStage.Consideration), out var day) && day >= r.RegisteredOn ? day : null,
                WithdrawnAt = r.WithdrawnAt,
            }, r.BillId);
        }).ToList();
    }

    /// <summary>The day of the last result of Svarstymas and of Priėmimas of each given bill that has one.</summary>
    private static async Task<IReadOnlyDictionary<(Guid BillId, BillStage Stage), DateOnly>> StageResultsAsync(ParliamentDb db, List<Guid> billIds, CancellationToken cancellationToken) =>
        await (from vb in db.VoteBills.AsNoTracking()
               join v in db.Votes.AsNoTracking() on vb.VoteId equals v.Id
               where billIds.Contains(vb.BillId) && v.Kind == VoteKind.StageResult && (v.Stage == BillStage.Consideration || v.Stage == BillStage.Adoption)
               group v by new { vb.BillId, v.Stage } into g
               select new { g.Key.BillId, g.Key.Stage, Last = g.Max(v => v.HeldAt) })
            .ToDictionaryAsync(g => (g.BillId, g.Stage!.Value), g => VilniusTime.DateOf(g.Last), cancellationToken);

    /// <summary>
    /// What the Seimas decided on the proposals of the given bills, by proposal (<see cref="ProposalVoteRules"/>): from the votes on
    /// amendments at Svarstymas and Priėmimas, matched when read and never stored, against every listed proposal of the bills
    /// those votes are on, since a vote on a group of bills may be on another bill's proposal.
    /// </summary>
    private static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<ProposalDecisionFact>>> DecisionsAsync(ParliamentDb db, List<Guid> billIds, CancellationToken cancellationToken)
    {
        var (listed, amendments, considered) = await ToMatchAsync(db, billIds, cancellationToken);
        return ProposalVoteRules.Decisions(listed, amendments, considered);
    }

    /// <summary>What <see cref="ProposalVoteRules"/> matches for the given bills: the proposals, the votes on amendments and the days of Svarstymas.</summary>
    private static async Task<(IReadOnlyList<ProposalToSettle> Listed, IReadOnlyList<AmendmentVote> Votes, IReadOnlyDictionary<Guid, DateOnly> ConsideredOn)> ToMatchAsync(
        ParliamentDb db, List<Guid> billIds, CancellationToken cancellationToken)
    {
        var votes = await db.Votes.AsNoTracking()
            .Where(v => v.Kind == VoteKind.Amendment && (v.Stage == BillStage.Consideration || v.Stage == BillStage.Adoption)
                        && db.VoteBills.Any(vb => vb.VoteId == v.Id && billIds.Contains(vb.BillId)))
            .Select(v => new { v.Id, v.Stage, v.HeldAt, v.Wording, Bills = db.VoteBills.Where(vb => vb.VoteId == v.Id).Select(vb => vb.BillId).ToList() })
            .ToListAsync(cancellationToken);
        var amendments = votes.Where(v => ProposalVoteRules.Read(v.Wording) is not null)
            .Select(v => new AmendmentVote(v.Id, v.Bills, v.Stage!.Value, VilniusTime.DateOf(v.HeldAt), v.HeldAt, v.Wording)).ToList();
        if (amendments.Count == 0)
        {
            return ([], [], new Dictionary<Guid, DateOnly>());
        }

        var of = amendments.SelectMany(v => v.BillIds).Distinct().ToList();
        var listed = await ListedAsync(db, of, cancellationToken);
        var considered = (await StageResultsAsync(db, of, cancellationToken)).Where(v => v.Key.Stage == BillStage.Consideration).ToDictionary(v => v.Key.BillId, v => v.Value);
        return (listed, amendments, considered);
    }

    /// <summary>
    /// What the main committees' conclusions say of the proposals of the given bills (their ids by number), by proposal
    /// (<see cref="ProposalOpinionRules"/>): matched when read, as the votes are, since a proposal may be listed after the conclusion.
    /// </summary>
    private static async Task<IReadOnlyDictionary<Guid, ProposalOpinionFact>> OpinionsAsync(ParliamentDb db, IReadOnlyDictionary<string, Guid> bills, CancellationToken cancellationToken)
    {
        var opinions = new Dictionary<Guid, ProposalOpinionFact>();
        var numbers = bills.Keys.ToList();
        var lines = await (from l in db.ConclusionOpinions.AsNoTracking()
                           join d in db.ConclusionDocuments.AsNoTracking() on l.DocumentId equals d.Id
                           where numbers.Contains(d.BillNumber)
                           select new { d.BillNumber, d.Day, d.FoundAt, d.ReadAt, Line = l }).ToListAsync(cancellationToken);
        if (lines.Count == 0)
        {
            return opinions;
        }

        var listed = (await ListedAsync(db, lines.Select(l => bills[l.BillNumber]).Distinct().ToList(), cancellationToken)).ToLookup(p => p.BillId);
        foreach (var bill in lines.GroupBy(l => l.BillNumber))
        {
            var conclusions = bill.GroupBy(l => (l.Line.DocumentId, l.Day, l.FoundAt)).OrderBy(d => d.Key.Day).ThenBy(d => d.Key.FoundAt)
                .Select(d => (AgendaDocumentReader.PortalAddress(d.Key.DocumentId), (IReadOnlyList<ConclusionOpinion>)d.Select(l => l.Line).OrderBy(l => l.Position).ToList()));
            var read = bill.DistinctBy(l => l.Line.DocumentId).ToDictionary(l => AgendaDocumentReader.PortalAddress(l.Line.DocumentId), l => (l.Day, KnownAt: l.ReadAt ?? l.FoundAt), StringComparer.Ordinal);
            foreach (var (id, opinion) in ProposalOpinionRules.Opinions(listed[bills[bill.Key]].ToList(), conclusions))
            {
                opinions[id] = opinion with { On = read[opinion.Url].Day, KnownAt = read[opinion.Url].KnownAt };
            }
        }

        return opinions;
    }

    /// <summary>Every listed, not withdrawn proposal of the given bills, with the MPs who made it.</summary>
    private static async Task<IReadOnlyList<ProposalToSettle>> ListedAsync(ParliamentDb db, List<Guid> billIds, CancellationToken cancellationToken) =>
        (await db.BillProposals.AsNoTracking().Where(p => p.GoneAt == null && !p.Withdrawn && billIds.Contains(p.BillId))
            .Select(p => new
            {
                p.Id, p.BillId, p.RegisteredOn, p.Url,
                Authors = db.BillProposalAuthors.Where(a => a.ProposalId == p.Id).OrderBy(a => a.Position).Select(a => a.Name).ToList(),
            })
            .ToListAsync(cancellationToken))
        .Select(p => new ProposalToSettle(p.Id, p.BillId, p.RegisteredOn, p.Url, p.Authors)).ToList();

    /// <summary>
    /// The given bills (their numbers by id) that ended without a vote on adoption the open data holds: adopted as e-seimas says,
    /// or rejected as the rest of the site reads it (<see cref="IBillCatalogue.RejectionsAsync"/>: a rejection with a later vote
    /// does not count), unless a moderator reopened the bill's record after that rejection (design 8.1 step 6).
    /// </summary>
    private async Task<IReadOnlySet<Guid>> EndedAsync(ParliamentDb db, IReadOnlyDictionary<Guid, string> numbers, CancellationToken cancellationToken)
    {
        var ids = numbers.Keys.ToList();
        var ended = (await db.BillOutcomes.AsNoTracking().Where(o => ids.Contains(o.BillId) && o.Outcome == BillOutcomeKinds.Adopted)
            .Select(o => o.BillId).ToListAsync(cancellationToken)).ToHashSet();
        var rejections = await bills.RejectionsAsync(numbers.Values.ToList(), cancellationToken);
        if (rejections.Count > 0)
        {
            var reopened = await handled.ReopenedAsync(rejections.Keys.ToList(), cancellationToken);
            var now = clock.GetUtcNow();
            ended.UnionWith(numbers.Where(n => rejections.GetValueOrDefault(n.Value) is { } rejection
                    && rejection.IsPending(reopened.TryGetValue(n.Value, out var at) ? at : null, now))
                .Select(n => n.Key));
        }

        return ended;
    }
}
