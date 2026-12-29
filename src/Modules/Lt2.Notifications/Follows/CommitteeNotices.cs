using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// A followed bill has a day on its main committee's agenda (design 8.32.6, kind <c>committee</c>, key:
/// <see cref="FollowRules.CommitteeKey"/>), under the "planned" switch and in the person's rhythm, never early. The bill, the
/// committee, the day with the sitting's start when known, and the stage; never the counts or anyone's side. A day first seen on
/// or after it is recorded and never sent; a day no longer the bill's next committee day, or past, by the time the email is
/// made is left out. Told to those who followed before the job and the site first had the day.
/// </summary>
internal sealed class CommitteeNotices(
    IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, ICommitteeAgenda committees)
    : FollowNoticeKind(bills, titles)
{
    protected override string Kind => BillEventKinds.Committee;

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

        var plans = await committees.NextForBillsAsync(numbers, VilniusTime.DateOf(run.Now), cancellationToken);
        return await FollowEvents.RecordNewAsync(
            db,
            Kind,
            plans.Select(p => (p.Key, FollowRules.CommitteeKey(p.Value.Committee, p.Value.Day), FollowRules.PlannedIsSendable(p.Value.Day, run.Now))).ToList(),
            run.Now,
            cancellationToken);
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        var numbers = events.Select(e => e.BillNumber).Distinct().ToList();
        var followers = await FollowEvents.FollowersAsync(pass, FollowKinds.Bill, numbers, cancellationToken);
        var plans = await pass.Run.ManyAsync<string, BillCommitteeDay>(
            "committee", numbers, missing => committees.NextForBillsAsync(missing, VilniusTime.DateOf(pass.Now), cancellationToken));
        var facts = await BillsAsync(pass, numbers, cancellationToken);
        var due = new List<DueNotice>();
        foreach (var e in events)
        {
            var plan = plans.GetValueOrDefault(e.BillNumber);
            if (!FollowRules.CommitteeStillHolds(e.Key, plan, pass.Now))
            {
                FollowEvents.Dropped(e, pass);
                continue;
            }

            var bill = Bill(facts, e.BillNumber);
            foreach (var f in followers[e.BillNumber])
            {
                if (FollowRules.IsPlannedRecipient(f.CreatedAt, e.FirstSeen, plan!.Since) && pass.Tells(f.UserId, e.FirstSeen, Switch))
                {
                    due.Add(new DueNotice(f.UserId, e.FirstSeen, to => OutboxMessage.Create(MessageKinds.FollowCommitteeEmail, new FollowCommitteeEmail(
                        to.To, bill.Number, bill.Title, plan.Committee, plan.CommitteeName, plan.Day, plan.StartsAt, plan.Stage,
                        FollowEvents.BillPath(bill.Number), NoticeDelivery.AccountPath, to.StopToken))));
                }
            }

            FollowEvents.Taken(e, pass);
        }

        return due;
    }
}
