using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// A followed bill has a planned date (design 8.11.2, kind <c>planned</c>, key: the date). Under "Iš karto" at most one email a
/// bill a Vilnius day; for the daily and weekly choices the date current when the email is made, and at once, alone, when the
/// sitting comes before the person's next gathered email (design 8.24). A date already past, or no longer the bill's, is left out.
/// Each says whether the bill was put on the agenda or its date moved, and from which date.
/// </summary>
internal sealed class PlannedNotices(IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, IPlannedAgenda agenda)
    : FollowNoticeKind(bills, titles)
{
    protected override string Kind => BillEventKinds.Planned;

    protected override bool TakesEarly => true;

    protected override NoticeSwitch Switch => new(n => n.Planned, n => n.PhonePlanned);

    public override async Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var numbers = await FollowEvents.FollowedAsync(run, db, FollowKinds.Bill, cancellationToken);
        if (numbers.Count == 0)
        {
            return 0;
        }

        var planned = await agenda.ForBillsAsync(numbers, cancellationToken);
        return await FollowEvents.RecordNewAsync(
            db,
            Kind,
            planned.Select(p => (p.Key, FollowRules.PlannedKey(p.Value.Date), FollowRules.PlannedIsSendable(p.Value.Date, run.Now))).ToList(),
            run.Now,
            cancellationToken);
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        var numbers = events.Select(e => e.BillNumber).Distinct().ToList();
        var followers = await FollowEvents.FollowersAsync(pass, FollowKinds.Bill, numbers, cancellationToken);
        var planned = await pass.Run.ManyAsync<string, PlannedDate>("planned", numbers, missing => agenda.ForBillsAsync(missing, cancellationToken));
        var facts = await BillsAsync(pass, numbers, cancellationToken);

        // Under "Iš karto" and on a phone: when each bill was last told so, for the limit of one a day (design 8.11.2, 8.34).
        var phone = pass.Which == Pass.Phone;
        var oneADay = phone || pass.Which == Pass.Immediate;
        var lastSent = !oneADay
            ? []
            : (await pass.Db.BillEvents.AsNoTracking()
                .Where(e => e.Kind == BillEventKinds.Planned && numbers.Contains(e.BillNumber) && (phone ? e.PushedAt : e.SentAt) != null)
                .GroupBy(e => e.BillNumber)
                .Select(g => new { Number = g.Key, Last = g.Max(e => phone ? e.PushedAt : e.SentAt) })
                .ToListAsync(cancellationToken))
            .ToDictionary(x => x.Number, x => x.Last, StringComparer.Ordinal);

        // Every planned date each bill had, to tell a date that moved from one first put on the agenda (design 8.11.2).
        var earlier = (await pass.Db.BillEvents.AsNoTracking()
                .Where(e => e.Kind == BillEventKinds.Planned && numbers.Contains(e.BillNumber))
                .Select(e => new { e.BillNumber, e.Key, e.FirstSeen })
                .ToListAsync(cancellationToken))
            .ToLookup(e => e.BillNumber, e => (Date: FollowRules.PlannedDateOf(e.Key), e.FirstSeen), StringComparer.Ordinal);

        var due = new List<DueNotice>();
        foreach (var e in events)
        {
            var date = FollowRules.PlannedDateOf(e.Key);
            var current = planned.GetValueOrDefault(e.BillNumber);
            if (!FollowRules.PlannedStillHolds(date, current?.Date, pass.Now))
            {
                // Moved or past: the current date is its own event, and a past one is told by the vote.
                if (pass.Which == Pass.Immediate)
                {
                    e.Outcome = BillEventOutcomes.Superseded;
                }
                else if (!phone)
                {
                    // Left unmarked for the phone: a mark is the day's one notification, and an old event falls out by itself.
                    FollowEvents.Taken(e, pass);
                }

                continue;
            }

            if (oneADay && !FollowRules.MaySendToday(lastSent.GetValueOrDefault(e.BillNumber), pass.Now))
            {
                continue;
            }

            var bill = Bill(facts, e.BillNumber);
            var plan = current!;
            var movedFrom = FollowRules.PlannedMovedFrom(date, e.FirstSeen, earlier[e.BillNumber]);
            foreach (var f in followers[e.BillNumber])
            {
                if (!FollowRules.IsPlannedRecipient(f.CreatedAt, e.FirstSeen, plan.Since) || !pass.Tells(f.UserId, e.FirstSeen, Switch))
                {
                    continue;
                }

                var choice = pass.ChoiceOf(f.UserId, e.FirstSeen);
                var early = RhythmRules.CannotWait(date, choice, e.FirstSeen, pass.MorningAt);
                var tell = pass.Which switch
                {
                    Pass.Early => early,

                    // A gathered email leaves out what already went early (design 8.24: an event is in one email only).
                    Pass.Daily or Pass.Weekly => !(e.EarlyAt is not null && early),
                    _ => true,
                };
                if (tell)
                {
                    due.Add(new DueNotice(f.UserId, e.FirstSeen, to => OutboxMessage.Create(MessageKinds.FollowPlannedEmail, new FollowPlannedEmail(
                        to.To, bill.Number, bill.Title, plan.Stage, plan.Date, FollowEvents.BillPath(bill.Number), NoticeDelivery.AccountPath, to.StopToken, movedFrom))));
                }
            }

            FollowEvents.Taken(e, pass);
            if (oneADay)
            {
                lastSent[e.BillNumber] = pass.Now;
            }
        }

        return due;
    }
}
