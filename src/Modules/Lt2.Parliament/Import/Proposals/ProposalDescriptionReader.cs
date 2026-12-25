using Lt2.Parliament.Domain;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lt2.Parliament.Import.Proposals;

/// <summary>
/// Design 8.33.3, run by the worker: for open proposals without a description (<see cref="ProposalDescriptionRules.Order"/>),
/// has each described (<see cref="ProposalDescriber"/>), never over a description that is there or that a moderator removed. Off while <c>ESeimas:BaseAddress</c> is empty, no provider is configured or
/// <c>Ai:ProposalsPerDay</c> is 0; at most that many asks a Vilnius day, counted with nothing else.
/// </summary>
internal sealed class ProposalDescriptionReader(
    ProposalDescriber describer,
    IDbContextFactory<ParliamentDb> contexts,
    IPlannedAgenda agenda,
    IBroadInterestMarks marks,
    BillProposalReads proposals,
    ISettings settings,
    TimeProvider clock,
    ILogger<ProposalDescriptionReader> logger) : IProposalDescriptionRun
{
    public async Task<IReadOnlyList<ProposalDescriptionOutcome>> RunAsync(CancellationToken cancellationToken)
    {
        var perDay = await settings.GetAsync(SettingKeys.AiProposalsPerDay, cancellationToken);
        if (!describer.CanDescribe || perDay == 0)
        {
            return [];
        }

        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var left = Math.Min(ProposalDescriptionRules.PerRun, perDay - await ProposalDescriber.AskedTodayAsync(db, now, cancellationToken));
        if (left <= 0)
        {
            return [];
        }

        var queue = await QueueAsync(db, now, cancellationToken);
        var outcomes = new List<ProposalDescriptionOutcome>();
        foreach (var item in queue.Take(left))
        {
            var tried = await describer.RunAsync(item, perDay, moderator: null, cancellationToken);
            if (tried.Refusal == ProposalAskRefusals.Limit)
            {
                break; // moderators' asks took the rest of the day's number meanwhile
            }

            if (tried.Outcome is { } outcome)
            {
                outcomes.Add(new ProposalDescriptionOutcome(item.Id, item.BillNumber, outcome, tried.Detail));
            }
        }

        logger.LogInformation(
            "Proposal descriptions: {Tried} tried, {Saved} saved, {Waiting} waiting",
            outcomes.Count, outcomes.Count(o => o.Outcome == ProposalAttemptOutcomes.Saved), queue.Count - Math.Min(left, queue.Count));
        return outcomes;
    }

    /// <summary>The open proposals without a description that may be tried now, in the order they are.</summary>
    private async Task<IReadOnlyList<ProposalToRead>> QueueAsync(ParliamentDb db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The newest fifty of a bill are chosen among all its open ones, described or not, so that the older are never reached.
        var facts = (await proposals.FactsAsync(db, p => !p.Withdrawn, cancellationToken)).Where(f => f.Facts.Open).ToList();
        var planned = await agenda.ForBillsAsync(facts.Select(f => f.Facts.BillNumber).Distinct().ToList(), cancellationToken);
        var marked = await marks.MarkedAsync(cancellationToken);
        var waiting = (await db.ProposalAttempts.AsNoTracking().Where(a => a.NextAt == null || a.NextAt > now).Select(a => a.ProposalId).ToListAsync(cancellationToken))
            .ToHashSet();
        var described = facts.Where(f => f.Facts.Described).Select(f => f.Facts.Id).ToHashSet();
        var ids = ProposalDescriptionRules.Order(facts.Select(f => new ProposalToDescribe(
                f.Facts.Id, f.BillId, f.Facts.RegisteredOn, planned.TryGetValue(f.Facts.BillNumber, out var date) ? date.Date : null,
                marked.Contains(f.Facts.BillNumber))))
            .Select(p => p.Id)
            .Where(id => !described.Contains(id) && !waiting.Contains(id))
            .Take(ProposalDescriptionRules.PerRun)
            .ToList();
        var rows = await (from p in db.BillProposals.AsNoTracking()
                          join b in db.Bills.AsNoTracking() on p.BillId equals b.Id
                          where ids.Contains(p.Id)
                          select new ProposalToRead(p.Id, b.Number, b.Title, p.Url)).ToDictionaryAsync(p => p.Id, cancellationToken);
        return ids.Where(rows.ContainsKey).Select(id => rows[id]).ToList();
    }
}
