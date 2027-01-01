using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// Proposals to change a followed bill were registered (design 8.33.9; kind <c>proposed</c>, key: the moment of the import
/// that found them), by the switch <c>new_proposals</c>, and on phones (design 8.34): how many there are, never one email a proposal. Under
/// "Iš karto", and on a phone, at most one a bill a Vilnius day, with all that came meanwhile. Told to those who followed the bill before the site had them;
/// a proposal withdrawn, gone or no longer considered by the time the email is made is not counted, nor any of a bill whose record is closed.
/// </summary>
internal sealed class NewProposalNotices(IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, IBillProposals proposals, IRecordClosureFeed records)
    : FollowNoticeKind(bills, titles)
{
    protected override string Kind => BillEventKinds.NewProposals;

    protected override NoticeSwitch Switch => new(n => n.NewProposals, n => n.PhoneNewProposals);

    public override async Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        // Whether or not anybody follows the bill yet: recorded late, for a later follower, it would use up the bill's one email of that day.
        var found = (await ListedAsync(run, cancellationToken))
            .Select(p => (p.BillNumber, p.ListedAt)).Distinct()
            .Select(b => (b.BillNumber, FollowRules.ProposalsKey(b.ListedAt), FollowRules.ProposalsAreSendable(b.ListedAt, run.Now)))
            .ToList();
        if (found.Count == 0)
        {
            return 0;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await FollowEvents.RecordNewAsync(db, Kind, found, run.Now, cancellationToken);
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        if (pass.Which is Pass.Immediate or Pass.Phone)
        {
            events = await OfBillsNotToldTodayAsync(pass, events, cancellationToken);
        }

        var numbers = events.Select(e => e.BillNumber).Distinct().ToList();
        var followers = await FollowEvents.FollowersAsync(pass, FollowKinds.Bill, numbers, cancellationToken);
        var keys = events.Where(e => followers.Contains(e.BillNumber)).Select(e => (e.BillNumber, e.Key)).ToHashSet();
        var listed = (await ListedAsync(pass.Run, cancellationToken)).Where(p => keys.Contains((p.BillNumber, FollowRules.ProposalsKey(p.ListedAt)))).ToList();
        var facts = await pass.Run.ManyAsync<Guid, ProposalFacts>("proposals", listed.Select(p => p.Id).ToList(), async missing =>
            (await proposals.OfIdsAsync(missing, cancellationToken)).ToDictionary(p => p.Id));
        var open = listed.Where(p => facts.GetValueOrDefault(p.Id) is { Open: true }).ToList();

        // As the bill's page reads it (design 8.33.1): on a closed record nothing is considered any more, also when a moderator closed it
        // before the open data says how the bill ended.
        var closed = await records.ClosedNowAsync(open.Select(p => p.BillNumber).Distinct().ToList(), cancellationToken);
        var considered = open.Where(p => !closed.Contains(p.BillNumber)).ToLookup(p => (p.BillNumber, FollowRules.ProposalsKey(p.ListedAt)));
        var named = await BillsAsync(pass, considered.Select(p => p.Key.BillNumber), cancellationToken);
        var due = new List<DueNotice>();
        foreach (var of in events.GroupBy(e => e.BillNumber))
        {
            var still = of.Select(e => (Event: e, Proposals: considered[(e.BillNumber, e.Key)].ToList())).Where(e => e.Proposals.Count > 0).ToList();
            if (still.Count == 0)
            {
                NothingToTell(of, pass);
                continue;
            }

            foreach (var (f, reader) in followers[of.Key].SelectMany(f => pass.ReadersOf(f.UserId, Switch).Select(r => (f, r))))
            {
                var told = still.Where(e => FollowRules.IsRecipient(f.CreatedAt, e.Event.FirstSeen, e.Proposals[0].ListedAt) && reader.Tells(e.Event.FirstSeen) && !pass.HasSeen(f.UserId, NewsCodes.Of(e.Event))).ToList();
                if (told.Count == 0)
                {
                    continue;
                }

                var bill = Bill(named, of.Key);
                var count = told.Sum(t => t.Proposals.Count);
                var latest = told.SelectMany(t => t.Proposals).Max(p => p.RegisteredOn);
                due.Add(new DueNotice(f.UserId, told.Min(t => t.Event.FirstSeen), to => OutboxMessage.Create(MessageKinds.FollowProposalsEmail, new FollowProposalsEmail(
                    to.To, bill.Number, bill.Title, count, latest, BillTextLinks.ToProposals(bill.Number), NoticeDelivery.AccountPath, to.StopToken)), reader.DeviceId));
            }

            foreach (var e in of)
            {
                FollowEvents.Taken(e, pass);
            }
        }

        return due;
    }

    /// <summary>
    /// Nobody follows the bill, or none of its proposals is considered any more: the events are done with, but not as told, so they do not use up
    /// the day's one email or notification of what comes later. For a phone they are left unmarked and fall out by themselves, as a planned date does.
    /// </summary>
    private static void NothingToTell(IEnumerable<BillEvent> events, NoticePass pass)
    {
        foreach (var e in events)
        {
            if (pass.Which == Pass.Immediate)
            {
                e.Outcome = BillEventOutcomes.Superseded;
            }
            else if (pass.Which != Pass.Phone)
            {
                FollowEvents.Taken(e, pass);
            }
        }
    }

    /// <summary>The limit of "Iš karto" and of a phone, one a bill a day: the events of a bill whose proposals were told there today wait for tomorrow.</summary>
    private static async Task<List<BillEvent>> OfBillsNotToldTodayAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        var numbers = events.Select(e => e.BillNumber).Distinct().ToList();
        var phone = pass.Which == Pass.Phone;
        var lastSent = await pass.Db.BillEvents.AsNoTracking()
            .Where(e => e.Kind == BillEventKinds.NewProposals && numbers.Contains(e.BillNumber) && (phone ? e.PushedAt : e.SentAt) != null)
            .GroupBy(e => e.BillNumber)
            .Select(g => new { Number = g.Key, Last = g.Max(e => phone ? e.PushedAt : e.SentAt) })
            .ToDictionaryAsync(x => x.Number, x => x.Last, StringComparer.Ordinal, cancellationToken);
        return events.Where(e => FollowRules.MaySendToday(lastSent.GetValueOrDefault(e.BillNumber), pass.Now)).ToList();
    }

    /// <summary>The proposals of the look-back that are news (<see cref="FollowRules.ProposalIsNews"/>), read once per run.</summary>
    private Task<IReadOnlyList<ListedProposal>> ListedAsync(NoticeRun run, CancellationToken cancellationToken) =>
        run.OnceAsync("listed-proposals", async () => (IReadOnlyList<ListedProposal>)(await proposals.ListedSinceAsync(run.Now - FollowRules.EventLookBack, cancellationToken))
            .Where(p => FollowRules.ProposalIsNews(p.RegisteredOn, p.ListedAt)).ToList());
}
