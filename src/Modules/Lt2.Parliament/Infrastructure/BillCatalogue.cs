using System.Globalization;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.BillTexts;
using Lt2.Parliament.Import.Parsing;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Infrastructure;

/// <summary>
/// <see cref="IBillCatalogue"/> for the Appeals module: bills by number, a context per call. A bill's votes are every vote it is
/// on (<see cref="Domain.VoteBill"/>), so a vote on a group of items counts for each bill of the group (design 7.2).
/// </summary>
internal sealed class BillCatalogue(IDbContextFactory<ParliamentDb> contexts, TimeProvider clock) : IBillCatalogue
{
    // Official wordings of an approved motion to reject the bill itself, each seen in the full proceedings of autumn 2026 on
    // bills whose e-seimas status became "Atmestas". The outcome and the motion both matter, so the whole wording is compared;
    // any other wording waits for that status (design 7.2, "How a bill ended").
    private static readonly string[] ApprovedRejections =
    [
        "Pritarta – dėl pagrindinio komiteto siūlymo atmesti šį projektą",
        "Pritarta – dėl pagrindinio komiteto pasiūlymo atmesti šį projektą",
        "Pritarta bendru sutarimu – pagrindinio komiteto siūlymui atmesti šį projektą",
        "Pritarta bendru sutarimu – pagrindinio komiteto pasiūlymui atmesti šį projektą",
        "Pritarta – už pasiūlymą jį atmesti",
        "Pritarta – už pasiūlymą šį projektą atmesti",
        "Pritarta – už pasiūlymą laikyti šį įstatymą nepriimtu",
    ];

    public async Task<BillFacts?> FindAsync(string number, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var normalised = Normalise(number);
        return await db.Bills.AsNoTracking()
            .Where(b => b.Number == normalised)
            .Select(b => new BillFacts(b.Number, b.Title))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, BillFacts>> FindManyAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var list = numbers.Select(Normalise).Distinct().ToList();
        var found = await db.Bills.AsNoTracking()
            .Where(b => list.Contains(b.Number))
            .Select(b => new BillFacts(b.Number, b.Title))
            .ToListAsync(cancellationToken);
        return found.ToDictionary(b => b.Number, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<BillFacts>> AllAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Bills.AsNoTracking()
            .OrderBy(b => b.Number)
            .Select(b => new BillFacts(b.Number, b.Title))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BillFacts>> ActiveAsync(CancellationToken cancellationToken)
    {
        // The same rule as FinalVoteAsync: a bill is finished once it has a stage result at the adoption stage.
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Bills.AsNoTracking()
            .Where(b => !(from l in db.VoteBills
                          join v in db.Votes on l.VoteId equals v.Id
                          where l.BillId == b.Id && v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption
                          select v).Any())
            .OrderBy(b => b.Number)
            .Select(b => new BillFacts(b.Number, b.Title))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, DateOnly>> RegisteredSinceAsync(DateOnly since, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Bills.AsNoTracking()
            .Where(b => b.RegisteredOn >= since)
            .ToDictionaryAsync(b => b.Number, b => b.RegisteredOn!.Value, StringComparer.OrdinalIgnoreCase, cancellationToken);
    }

    public async Task<BillFinalVote?> FinalVoteAsync(string number, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var normalised = Normalise(number);
        return await (from b in db.Bills.AsNoTracking()
                      join l in db.VoteBills.AsNoTracking() on b.Id equals l.BillId
                      join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                      where b.Number == normalised && v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption
                      orderby v.HeldAt descending
                      select new BillFinalVote(v.Id, v.HeldAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, BillFinalVote>> FinalVotesAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken)
    {
        var list = numbers.Select(Normalise).Distinct().ToList();
        if (list.Count == 0)
        {
            return new Dictionary<string, BillFinalVote>(StringComparer.OrdinalIgnoreCase);
        }

        // The rule of FinalVoteAsync for each bill: its latest stage result at the adoption stage.
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from b in db.Bills.AsNoTracking()
                          join l in db.VoteBills.AsNoTracking() on b.Id equals l.BillId
                          join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                          where list.Contains(b.Number) && v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption
                          select new { b.Number, v.Id, v.HeldAt })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.Number, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(r => r.HeldAt).ThenByDescending(r => r.Id).Select(r => new BillFinalVote(r.Id, r.HeldAt)).First(),
                StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyDictionary<string, BillDecision>> DecisionsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken)
    {
        var list = numbers.Select(Normalise).Distinct().ToList();
        if (list.Count == 0)
        {
            return new Dictionary<string, BillDecision>(StringComparer.Ordinal);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // A bill's votes are every vote it is on, a vote on a group of items included (design 7.2).
        var votes = from l in db.VoteBills.AsNoTracking()
                    join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                    select new { l.BillId, v.Id, v.HeldAt, v.Wording, v.Kind, v.Stage };
        var worded = from bill in db.Bills.AsNoTracking()
                     join vote in votes on bill.Id equals vote.BillId
                     where list.Contains(bill.Number) && EF.Constant(ApprovedRejections).Contains(vote.Wording)
                         && !votes.Any(later => later.BillId == bill.Id && later.Id != vote.Id
                             && (later.HeldAt > vote.HeldAt
                                 || (later.HeldAt == vote.HeldAt && !EF.Constant(ApprovedRejections).Contains(later.Wording))))
                     select new
                     {
                         bill.Number,
                         bill.ESeimasUrl,
                         VoteId = (long?)vote.Id,
                         HeldAt = (DateTimeOffset?)vote.HeldAt,
                         vote.Wording,
                         Outcome = (string?)null,
                         DecidedOn = (DateOnly?)null,
                         AdoptedOn = db.BillOutcomes.Where(o => o.BillId == bill.Id && o.Outcome == BillOutcomeKinds.Adopted).Select(o => o.DecidedOn).FirstOrDefault(),
                     };

        // Design 7.2, "How a bill ended": and the bills e-seimas's status says ended, each with its last vote. The asked
        // bills are named inside the votes too: the database ranks every vote it is given, and would rank all there are.
        var asked = from vote in votes
                    join bill in db.Bills.AsNoTracking() on vote.BillId equals bill.Id
                    where list.Contains(bill.Number)
                    select vote;
        var stated = from outcome in db.BillOutcomes.AsNoTracking()
                     join bill in db.Bills.AsNoTracking() on outcome.BillId equals bill.Id
                     where outcome.Outcome != null && outcome.DecidedOn != null && list.Contains(bill.Number)
                         && (outcome.Outcome != BillOutcomeKinds.Adopted
                             || !votes.Any(v => v.BillId == bill.Id && v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption))
                     from last in asked.Where(v => v.BillId == bill.Id).OrderByDescending(v => v.HeldAt).ThenBy(v => v.Id).Take(1).DefaultIfEmpty()
                     select new
                     {
                         bill.Number,
                         bill.ESeimasUrl,
                         VoteId = (long?)last.Id,
                         HeldAt = (DateTimeOffset?)last.HeldAt,
                         last.Wording,
                         Outcome = outcome.Outcome,
                         DecidedOn = outcome.DecidedOn,
                         AdoptedOn = (DateOnly?)null,
                     };

        // One command: a page asks this for every bill it lists.
        var today = VilniusTime.DateOf(clock.GetUtcNow());
        var decisions = new Dictionary<string, BillDecision>(StringComparer.Ordinal);
        foreach (var row in (await worded.Concat(stated).ToListAsync(cancellationToken)).OrderBy(r => r.DecidedOn is null ? 0 : 1).ThenBy(r => r.VoteId))
        {
            var votedOn = row.HeldAt is { } heldAt ? VilniusTime.DateOf(heldAt) : (DateOnly?)null;
            BillDecision? decision = null;
            if (row.DecidedOn is not { } day)
            {
                // The wording, unless the bill was adopted that day or later.
                decision = row.AdoptedOn >= votedOn ? null : new BillDecision(ClosingReasons.Rejected, row.VoteId, row.HeldAt!.Value, VoteAddress(row.VoteId!.Value));
            }
            else if (row.Outcome == BillOutcomeKinds.Rejected && votedOn == day && !BillOutcomeRules.IsOnBallotPaper(row.Wording))
            {
                decision = new BillDecision(ClosingReasons.Rejected, row.VoteId, row.HeldAt!.Value, VoteAddress(row.VoteId!.Value));
            }
            else if (!(votedOn > day) && BillTextPages.BillDocumentId(row.ESeimasUrl) is { } document
                && (row.Outcome != BillOutcomeKinds.Adopted || today >= day.AddDays(BillOutcomeRules.DaysForTheVote)))
            {
                var reason = row.Outcome switch
                {
                    BillOutcomeKinds.Adopted => ClosingReasons.Adopted,
                    BillOutcomeKinds.Withdrawn => ClosingReasons.Withdrawn,
                    _ => ClosingReasons.Rejected,
                };
                decision = new BillDecision(reason, null, VilniusTime.StartOf(day), BillTextReader.PortalAddress(document));
            }

            if (decision is not null)
            {
                decisions.TryAdd(row.Number, decision);
            }
        }

        return decisions;
    }

    /// <summary>A vote's page on lrs.lt.</summary>
    private static string VoteAddress(long voteId) =>
        string.Create(CultureInfo.InvariantCulture, $"https://www.lrs.lt/sip/portal.show?p_r=37067&p_bals_id={voteId}");

    public async Task<IReadOnlyList<StageVoteFacts>> StageResultsAsync(IReadOnlyCollection<string> numbers, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var list = numbers.Select(Normalise).Distinct().ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from b in db.Bills.AsNoTracking()
                          join l in db.VoteBills.AsNoTracking() on b.Id equals l.BillId
                          join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                          where list.Contains(b.Number) && v.Kind == VoteKind.StageResult && v.HeldAt >= since
                          orderby v.HeldAt, v.Id
                          select new { b.Number, v })
            .ToListAsync(cancellationToken);
        return rows.Select(r => Facts(r.Number, r.v)).ToList();
    }

    public async Task<IReadOnlyDictionary<string, StageVoteFacts>> LatestStageResultsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken)
    {
        var list = numbers.Select(Normalise).Distinct().ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from b in db.Bills.AsNoTracking()
                          where list.Contains(b.Number)
                          let latest = (from l in db.VoteBills.AsNoTracking()
                                        join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                                        where l.BillId == b.Id && v.Kind == VoteKind.StageResult
                                        select v)
                              .OrderByDescending(v => v.HeldAt).ThenByDescending(v => v.Id)
                              .FirstOrDefault()
                          where latest != null
                          select new { b.Number, Vote = latest })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Number, r => Facts(r.Number, r.Vote!), StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyDictionary<long, string>> ChoicesAsync(long voteId, IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken)
    {
        var ids = seimasPersonIds.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from b in db.Ballots.AsNoTracking()
                          join p in db.People.AsNoTracking() on b.PersonId equals p.Id
                          where b.VoteId == voteId && ids.Contains(p.SeimasPersonId)
                          select new { p.SeimasPersonId, b.Choice })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.SeimasPersonId, r => Codes.Of(r.Choice));
    }

    public async Task<IReadOnlyDictionary<long, IReadOnlyDictionary<long, string>>> ChoicesAsync(
        IReadOnlyCollection<long> voteIds, IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken)
    {
        var votes = voteIds.Distinct().ToList();
        var ids = seimasPersonIds.Distinct().ToList();
        if (votes.Count == 0 || ids.Count == 0)
        {
            return new Dictionary<long, IReadOnlyDictionary<long, string>>();
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from b in db.Ballots.AsNoTracking()
                          join p in db.People.AsNoTracking() on b.PersonId equals p.Id
                          where votes.Contains(b.VoteId) && ids.Contains(p.SeimasPersonId)
                          select new { b.VoteId, p.SeimasPersonId, b.Choice })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.VoteId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyDictionary<long, string>)g.ToDictionary(r => r.SeimasPersonId, r => Codes.Of(r.Choice)));
    }

    private static StageVoteFacts Facts(string number, Domain.Vote v) =>
        new(v.Id, number, Codes.Of(v.Stage), v.HeldAt, v.IsConsensus, v.HasResult, v.For, v.Against, v.Abstain, v.OfficialNote);

    /// <summary>Bill numbers as the Seimas writes them (<c>XVP-0412</c>): every lookup takes them in this form.</summary>
    private static string Normalise(string number) => number.Trim().ToUpperInvariant();
}
