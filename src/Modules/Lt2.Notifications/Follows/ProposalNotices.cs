using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>One thing that became of a proposal: its event key, its line in the email, and when it happened or the site first knew it.</summary>
/// <param name="Day">The day it is counted from when the job decides whether it is too old to record.</param>
internal sealed record ProposalNews(string Key, ProposalNewsLine Line, DateTimeOffset At, DateOnly Day);

/// <summary>Design 8.33.8 as pure functions: what became of a proposal, and what of it a supporter is told.</summary>
internal static class ProposalNewsRules
{
    /// <summary>
    /// Everything there is to tell of a proposal now, in the order the email has it: the main committee's opinion while the
    /// proposal is still considered and the Seimas has not voted on the whole of it; what the Seimas decided on it; that it was
    /// withdrawn; and how the bill ended, unless the proposal had already come to its own end. Nothing of one without a description.
    /// </summary>
    /// <param name="finalVote">The bill's latest vote at Priėmimas, if any.</param>
    /// <param name="closure">The bill's rejection or withdrawal, if any.</param>
    public static IReadOnlyList<ProposalNews> Of(ProposalFacts proposal, StageVoteFacts? finalVote, RecordClosureFacts? closure)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        if (!proposal.Described)
        {
            return [];
        }

        var news = new List<ProposalNews>();
        if (proposal.Withdrawn)
        {
            if (proposal.WithdrawnAt is { } withdrawn)
            {
                Add("w", new ProposalNewsLine(ProposalNewsKinds.Withdrawn), withdrawn, VilniusTime.DateOf(withdrawn), "");
            }

            return news;
        }

        if (proposal.Open && OpinionLine(proposal) is { } opinion && proposal.Opinion!.KnownAt is { } known)
        {
            Add("o", opinion, known, proposal.Opinion.On ?? VilniusTime.DateOf(known), string.Join('|', opinion.Opinions!.Select(p => p.Part + "=" + p.Opinion)));
        }

        foreach (var (decision, line) in proposal.Decisions.Select(d => (d, DecisionLine(proposal, d))))
        {
            Add("v", line, decision.HeldAt ?? VilniusTime.StartOf(decision.On), decision.On, $"{decision.Outcome}|{decision.Part}|{line.On:yyyy-MM-dd}|{decision.AtAdoption}");
        }

        if (proposal.Decisions.Any(d => d is { Part: null, AtAdoption: true, Outcome: ProposalOutcomes.Rejected }))
        {
            return news;
        }

        if (finalVote is { } vote)
        {
            var day = VilniusTime.DateOf(vote.HeldAt);
            Add("e", new ProposalNewsLine(ProposalNewsKinds.FinalVote, day, IsConsensus: vote.IsConsensus, For: vote.For, Against: vote.Against, Abstain: vote.Abstain),
                vote.HeldAt, day, vote.VoteId.ToString(CultureInfo.InvariantCulture));
        }
        else if (closure is not null)
        {
            var kind = closure.Reason switch
            {
                ClosingReasons.Withdrawn => ProposalNewsKinds.BillWithdrawn,
                ClosingReasons.Adopted => ProposalNewsKinds.FinalVote,
                _ => ProposalNewsKinds.BillRejected,
            };
            Add("e", new ProposalNewsLine(kind, closure.DecidedOn), closure.ClosedAt, VilniusTime.DateOf(closure.ClosedAt), FollowRules.ClosedKey(closure.ClosedAt));
        }

        return news;

        void Add(string what, ProposalNewsLine line, DateTimeOffset at, DateOnly day, string of) =>
            news.Add(new ProposalNews(Key(proposal.Id, what, of), line, at, day));
    }

    /// <summary>
    /// The email's lines for a person told <paramref name="told"/>: those, and when the bill ended also what was known of the
    /// proposal before, so that the last email says all of it. With whether nothing tells if the proposal is in the bill.
    /// </summary>
    public static (IReadOnlyList<ProposalNewsLine> Lines, bool NotKnown) Told(ProposalFacts proposal, IReadOnlyCollection<ProposalNews> told)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(told);
        var lines = told.Select(n => n.Line).ToList();
        if (!lines.Exists(l => IsEnd(l.Kind)))
        {
            return (lines, false);
        }

        var before = proposal.Decisions.Select(d => DecisionLine(proposal, d) with { MayReturn = false });
        if (OpinionLine(proposal) is { } opinion)
        {
            before = before.Prepend(opinion);
        }

        return (before.Concat(lines.Where(l => IsEnd(l.Kind))).ToList(), proposal.Decisions.Count == 0 && lines.Exists(l => l.Kind == ProposalNewsKinds.FinalVote));
    }

    /// <summary>Whether it is recorded at all: only within the look-back, so a record already deleted never comes back as new.</summary>
    public static bool IsRecent(ProposalNews news, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(news);
        return news.Day >= VilniusTime.DateOf(now - FollowRules.EventLookBack);
    }

    /// <summary>
    /// Whether it is sent: by the three days of a vote (design 8.11.2), counted for an opinion from when the site read the
    /// conclusion, which e-seimas may give days after the committee's sitting.
    /// </summary>
    public static bool IsSendable(ProposalNews news, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(news);
        return now - news.At <= FollowRules.VoteSendWindow;
    }

    public static bool IsEnd(string kind) => kind is ProposalNewsKinds.FinalVote or ProposalNewsKinds.BillRejected or ProposalNewsKinds.BillWithdrawn;

    /// <summary>The main committee's opinion, unless the Seimas voted on the whole proposal (design 8.33.2).</summary>
    private static ProposalNewsLine? OpinionLine(ProposalFacts proposal) =>
        proposal.Opinion is { } opinion && !proposal.Decisions.Any(d => d.Part is null) ? new ProposalNewsLine(ProposalNewsKinds.Opinion, Opinions: opinion.Parts) : null;

    private static ProposalNewsLine DecisionLine(ProposalFacts proposal, ProposalDecisionFact decision) =>
        new(ProposalNewsKinds.Decided, decision.On, decision.Outcome, decision.Part, decision.AtAdoption,
            MayReturn: proposal.Open && decision is { Outcome: ProposalOutcomes.Rejected, AtAdoption: false });

    /// <summary>
    /// The proposal's id, what happened and a short hash of its content (at most the 40 characters a key has): the same thing read
    /// again is the same event, and a corrected one is another.
    /// </summary>
    private static string Key(Guid proposalId, string what, string of) =>
        $"{proposalId:N}:{what}{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(of)))[..6]}";

    /// <summary>The proposal a key is of.</summary>
    public static Guid ProposalOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Guid.ParseExact(key[..32], "N");
    }
}

/// <summary>
/// What became of a proposal a member supports (design 8.33.8; kind <c>proposal</c>), by the switch <c>proposals</c>, in their
/// rhythm (design 8.24): the main committee's opinion, the Seimas's decision, its withdrawal, and how the bill ended. Told to those
/// who supported it before it happened and before the job saw it. The event holds the proposal and no person, and the email never
/// says that the person supports it. What no longer holds when the email is made is left out.
/// </summary>
internal sealed class ProposalNotices(
    IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, IBillProposals proposals, IProposalSupporters supports, IRecordClosureFeed closures)
    : FollowNoticeKind(bills, titles)
{
    protected override string Kind => BillEventKinds.Proposal;

    protected override NoticeSwitch Switch => new(n => n.Proposals, n => n.PhoneProposals);

    public override async Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        var since = run.Now - FollowRules.EventLookBack;
        var supported = await supports.SupportedAsync(since, cancellationToken);
        if (supported.Count == 0)
        {
            return 0;
        }

        var ids = supported.Select(s => s.ProposalId).ToHashSet();
        var numbers = supported.Select(s => s.BillNumber).Distinct().ToList();
        var facts = await proposals.OfIdsAsync(ids, cancellationToken);
        var votes = (await Bills.StageResultsAsync(numbers, since, cancellationToken)).ToLookup(v => v.BillNumber, StringComparer.OrdinalIgnoreCase);
        var closed = (await closures.ClosedAsync(since, run.Now, cancellationToken)).ToLookup(c => c.BillNumber, StringComparer.OrdinalIgnoreCase);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await FollowEvents.RecordNewAsync(
            db,
            Kind,
            facts.SelectMany(p => ProposalNewsRules.Of(p, FinalVote(votes[p.BillNumber]), closed[p.BillNumber].LastOrDefault())
                        .Where(n => ProposalNewsRules.IsRecent(n, run.Now))
                        .Select(n => (p.BillNumber, n.Key, ProposalNewsRules.IsSendable(n, run.Now))))
                .ToList(),
            run.Now,
            cancellationToken);
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        var numbers = events.Select(e => e.BillNumber).Distinct().ToList();
        var ids = events.Select(e => ProposalNewsRules.ProposalOf(e.Key)).Distinct().ToList();
        var listed = await pass.Run.ManyAsync<Guid, ProposalFacts>("proposals", ids, async missing =>
            (await proposals.OfIdsAsync(missing, cancellationToken)).ToDictionary(p => p.Id));
        var votes = await StageVotesAsync(pass, numbers, cancellationToken);
        var closed = (await pass.Run.OnceAsync("closed", () => closures.ClosedAsync(pass.Now - FollowRules.EventLookBack, pass.Now.AddSeconds(1), cancellationToken)))
            .ToLookup(c => c.BillNumber, StringComparer.OrdinalIgnoreCase);
        var supporters = await pass.Run.ManyAsync<Guid, List<ProposalSupporter>>("proposal-supporters", ids, async missing =>
            (await supports.SupportersAsync(missing, cancellationToken)).GroupBy(s => s.ProposalId).ToDictionary(g => g.Key, g => g.ToList()));
        await pass.KnowAsync(supporters.Values.SelectMany(s => s).Select(s => s.UserId), cancellationToken);
        var facts = await BillsAsync(pass, numbers, cancellationToken);
        var due = new List<DueNotice>();
        foreach (var of in events.GroupBy(e => ProposalNewsRules.ProposalOf(e.Key)))
        {
            var proposal = listed.GetValueOrDefault(of.Key);
            var now = proposal is null
                ? []
                : ProposalNewsRules.Of(proposal, FinalVote(votes.GetValueOrDefault(proposal.BillNumber) ?? []), closed[proposal.BillNumber].LastOrDefault());
            var still = new List<(BillEvent Event, ProposalNews News)>();
            foreach (var news in now)
            {
                if (of.FirstOrDefault(e => e.Key == news.Key) is { } e)
                {
                    still.Add((e, news));
                    FollowEvents.Taken(e, pass);
                }
            }

            // No longer listed or described, undone, or overtaken by what the Seimas decided since: never sent rather than sent late.
            foreach (var gone in of.Where(e => !still.Exists(s => s.Event == e)))
            {
                FollowEvents.Dropped(gone, pass);
            }

            if (proposal is null || still.Count == 0)
            {
                continue;
            }

            var bill = Bill(facts, proposal.BillNumber);
            foreach (var (supporter, reader) in (supporters.GetValueOrDefault(proposal.Id) ?? []).SelectMany(s => pass.ReadersOf(s.UserId, Switch).Select(r => (s, r))))
            {
                var told = still.Where(s => FollowRules.IsRecipient(supporter.Since, s.Event.FirstSeen, s.News.At) && reader.Tells(s.Event.FirstSeen) && !pass.HasSeen(supporter.UserId, NewsCodes.Of(s.Event))).ToList();
                if (told.Count == 0)
                {
                    continue;
                }

                var (lines, notKnown) = ProposalNewsRules.Told(proposal, told.Select(t => t.News).ToList());
                due.Add(new DueNotice(supporter.UserId, told.Min(t => t.Event.FirstSeen), to => OutboxMessage.Create(MessageKinds.ProposalNewsEmail, new ProposalNewsEmail(
                    to.To, bill.Number, bill.Title, proposal.Title!, proposal.Source == DescriptionSources.Ai, lines, notKnown,
                    BillTextLinks.ToProposal(bill.Number, proposal.Id), NoticeDelivery.AccountPath, to.StopToken)), reader.DeviceId));
            }
        }

        return due;
    }

    private static StageVoteFacts? FinalVote(IEnumerable<StageVoteFacts> votes) => votes.LastOrDefault(v => v.Stage == BillStages.Adoption);
}
