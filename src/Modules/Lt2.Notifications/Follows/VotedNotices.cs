using System.Globalization;
using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// The Seimas held a stage vote on a followed bill (design 8.11.2, kind <c>voted</c>, key: the vote): the result, the official
/// note and how each MP the person follows voted. Told to those who followed before the vote was held and before it was seen.
/// </summary>
internal sealed class VotedNotices(IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, IMpDirectory mps)
    : FollowNoticeKind(bills, titles)
{
    private static readonly StringComparer LithuanianOrder = StringComparer.Create(CultureInfo.GetCultureInfo("lt-LT"), false);

    protected override string Kind => BillEventKinds.Voted;

    protected override bool TakesPhone => true;

    public override async Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var numbers = await FollowEvents.FollowedAsync(run, db, FollowKinds.Bill, cancellationToken);
        if (numbers.Count == 0)
        {
            return 0;
        }

        var votes = await Bills.StageResultsAsync(numbers, run.Now - FollowRules.EventLookBack, cancellationToken);
        return await FollowEvents.RecordNewAsync(
            db,
            Kind,
            votes.Select(v => (v.BillNumber, FollowRules.VotedKey(v.VoteId), FollowRules.VoteIsSendable(v.HeldAt, run.Now))).ToList(),
            run.Now,
            cancellationToken);
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        var numbers = events.Select(e => e.BillNumber).Distinct().ToList();
        var followers = await FollowEvents.FollowersAsync(pass, FollowKinds.Bill, numbers, cancellationToken);
        var votes = (await pass.Run.ManyAsync<string, List<StageVoteFacts>>("stage-votes", numbers, async missing =>
                (await Bills.StageResultsAsync(missing, pass.Now - FollowRules.EventLookBack, cancellationToken))
                    .GroupBy(v => v.BillNumber, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase)))
            .Values.SelectMany(v => v)
            .ToDictionary(v => FollowRules.VotedKey(v.VoteId), StringComparer.Ordinal);
        var facts = await BillsAsync(pass, numbers, cancellationToken);
        var told = new List<(BillEvent Event, StageVoteFacts Vote, List<Guid> People)>();
        foreach (var e in events)
        {
            if (votes.GetValueOrDefault(e.Key) is not { } vote)
            {
                // Outside the look-back window by now: never sent rather than sent late.
                FollowEvents.Dropped(e, pass);
                continue;
            }

            told.Add((e, vote, followers[e.BillNumber]
                .Where(f => FollowRules.IsRecipient(f.CreatedAt, e.FirstSeen, vote.HeldAt) && pass.Tells(f.UserId, e.FirstSeen, n => n.Voted))
                .Select(f => f.UserId)
                .Distinct()
                .ToList()));
        }

        // The MPs each told person follows and their names: read once for the whole pass, not per vote.
        var people = told.SelectMany(t => t.People).Distinct().ToList();
        var followedMps = people.Count == 0
            ? Enumerable.Empty<(Guid UserId, long Mp)>().ToLookup(x => x.UserId, x => x.Mp)
            : (await pass.Db.Follows.AsNoTracking().Where(f => people.Contains(f.UserId) && f.Kind == FollowKinds.Mp).Select(f => new { f.UserId, f.Key }).ToListAsync(cancellationToken))
                .ToLookup(f => f.UserId, f => long.Parse(f.Key, CultureInfo.InvariantCulture));
        var allMps = followedMps.SelectMany(g => g).Distinct().ToList();
        var mpFacts = allMps.Count == 0 ? new Dictionary<long, MpFacts>() : await pass.Run.ManyAsync<long, MpFacts>("mps", allMps, missing => mps.MpsAsync(missing, cancellationToken));

        var due = new List<DueNotice>();
        foreach (var (e, vote, toldPeople) in told)
        {
            var bill = Bill(facts, e.BillNumber);

            // One read per vote, of only the ballots of MPs someone told follows.
            var wanted = toldPeople.SelectMany(p => followedMps[p]).Distinct().Where(mpFacts.ContainsKey).ToList();
            var ballots = vote.HasResult && wanted.Count > 0 ? await Bills.ChoicesAsync(vote.VoteId, wanted, cancellationToken) : new Dictionary<long, string>();
            var day = VilniusTime.DateOf(vote.HeldAt);
            var votePath = VoteLinks.Page(vote.VoteId);
            foreach (var userId in toldPeople)
            {
                var theirs = followedMps[userId]
                    .Where(mpFacts.ContainsKey)
                    .Select(id => new FollowedMpChoice(mpFacts[id].FirstName + " " + mpFacts[id].LastName, vote.HasResult ? ballots.GetValueOrDefault(id, BallotChoices.DidNotVote) : null))
                    .OrderBy(c => c.Name, LithuanianOrder)
                    .ToList();
                due.Add(new DueNotice(userId, e.FirstSeen, to => OutboxMessage.Create(MessageKinds.FollowVotedEmail, new FollowVotedEmail(
                    to.To, bill.Number, bill.Title, vote.Stage, day, vote.IsConsensus, vote.For, vote.Against, vote.Abstain,
                    vote.OfficialNote, votePath, theirs, NoticeDelivery.AccountPath, to.StopToken))));
            }

            FollowEvents.Taken(e, pass);
        }

        return due;
    }
}
