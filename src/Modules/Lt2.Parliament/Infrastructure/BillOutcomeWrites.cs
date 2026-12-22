using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lt2.Parliament.Infrastructure;

/// <summary>
/// Design 7.2, "How a bill ended": stores the outcomes e-seimas's status names, for the import and the page reader alike, and
/// marks the vote that adopted a bill when the open data words it as no decision (<see cref="BillOutcomeRules.AdoptingVote"/>).
/// The status only adds an adoption: it never takes one away that the votes show, and a moderator's correction still wins.
/// </summary>
internal static class BillOutcomeWrites
{
    /// <summary>Applies the outcomes by bill to the tracked rows; the caller saves.</summary>
    public static async Task ApplyAsync(
        ParliamentDb db, IReadOnlyDictionary<Guid, StatedOutcome> stated, DateTimeOffset now, ILogger logger, CancellationToken cancellationToken)
    {
        if (stated.Count == 0)
        {
            return;
        }

        var ids = stated.Keys.ToList();
        var rows = await db.BillOutcomes.Where(o => ids.Contains(o.BillId)).ToDictionaryAsync(o => o.BillId, cancellationToken);
        var adopted = stated.Where(s => s.Value.Outcome == BillOutcomeKinds.Adopted).Select(s => s.Key).ToList();
        var votesOf = (await (from l in db.VoteBills
                              join v in db.Votes on l.VoteId equals v.Id
                              where adopted.Contains(l.BillId)
                              select new { l.BillId, Vote = v }).ToListAsync(cancellationToken))
            .ToLookup(r => r.BillId, r => r.Vote);
        foreach (var (bill, outcome) in stated)
        {
            if (!rows.TryGetValue(bill, out var row))
            {
                row = new BillOutcome { BillId = bill };
                db.BillOutcomes.Add(row);
            }

            var known = row.Outcome == outcome.Outcome && row.DecidedOn == outcome.DecidedOn;
            if (!known)
            {
                row.Outcome = outcome.Outcome;
                row.DecidedOn = outcome.DecidedOn;
                row.FoundAt = now;
                row.ActNumber = null;
            }

            row.ActNumber = outcome.ActNumber ?? row.ActNumber;
            if (outcome.Outcome != BillOutcomeKinds.Adopted)
            {
                continue;
            }

            var votes = votesOf[bill].ToDictionary(v => v.Id);
            if (BillOutcomeRules.AdoptingVote(outcome.DecidedOn, votes.Values.Select(Facts)) is { } id)
            {
                var vote = votes[id];
                vote.AdoptedByStatus = true;
                var (kind, stage) = VoteRules.Classify(vote.Wording, itemStage: null, vote.Totals, vote.AdoptedByStatus);
                var effective = VoteClassification.Effective(new Classification(kind, stage), VoteClassification.CorrectionOf(vote.KindOverride, vote.StageOverride));
                vote.Kind = effective.Kind;
                vote.Stage = effective.Stage;
            }
            else if (!known && !votes.Values.Any(v => v is { Kind: VoteKind.StageResult, Stage: BillStage.Adoption }))
            {
                // The bill stays open: a record closes on a vote, and the open data has none that could be the adoption.
                logger.LogWarning("Bill {BillId} was adopted on {Day} by its e-seimas status, but no vote of that day is on its adoption", bill, outcome.DecidedOn);
            }
        }
    }

    public static OutcomeVote Facts(Vote v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new(v.Id, v.HeldAt, v.Wording, v.Kind, v.Stage);
    }
}
