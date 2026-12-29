using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// A followed bill's record closed because the Seimas rejected the bill or its initiators withdrew it (design 8.1
/// step 6, 8.6; kind <c>closed</c>, key: <see cref="FollowRules.ClosedKey"/>), under the same switch and rhythm as votes.
/// The bill, what happened, the day and the source on lrs.lt; never
/// the counts or anyone's side. Told to those who followed before the close; a close undone (reopened) by the time the email is
/// made is left out.
/// </summary>
internal sealed class ClosedNotices(IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, IRecordClosureFeed closures)
    : FollowNoticeKind(bills, titles)
{
    protected override string Kind => BillEventKinds.Closed;

    protected override NoticeSwitch Switch => new(n => n.Voted, n => n.PhoneVoted);

    public override async Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var closed = await closures.ClosedAsync(run.Now - FollowRules.EventLookBack, run.Now, cancellationToken);
        if (closed.Count == 0)
        {
            return 0;
        }

        // An event is recorded only for a followed bill, as a vote's.
        var followed = (await FollowEvents.FollowedAsync(run, db, FollowKinds.Bill, cancellationToken)).ToHashSet(StringComparer.Ordinal);
        return await FollowEvents.RecordNewAsync(
            db,
            Kind,
            closed.Where(c => followed.Contains(c.BillNumber))
                .Select(c => (c.BillNumber, FollowRules.ClosedKey(c.ClosedAt), FollowRules.ClosedIsSendable(c.ClosedAt, run.Now)))
                .ToList(),
            run.Now,
            cancellationToken);
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        // What is closed now; a close undone meanwhile is not, and is never sent rather than sent late.
        var closedNow = (await pass.Run.OnceAsync("closed", () => closures.ClosedAsync(pass.Now - FollowRules.EventLookBack, pass.Now.AddSeconds(1), cancellationToken)))
            .ToDictionary(c => (c.BillNumber, FollowRules.ClosedKey(c.ClosedAt)));
        var numbers = events.Select(e => e.BillNumber).Distinct().ToList();
        var followers = await FollowEvents.FollowersAsync(pass, FollowKinds.Bill, numbers, cancellationToken);
        var facts = await BillsAsync(pass, numbers, cancellationToken);
        var due = new List<DueNotice>();
        foreach (var e in events)
        {
            if (closedNow.GetValueOrDefault((e.BillNumber, e.Key)) is not { } closure)
            {
                FollowEvents.Dropped(e, pass);
                continue;
            }

            var bill = Bill(facts, e.BillNumber);
            foreach (var f in followers[e.BillNumber])
            {
                if (FollowRules.IsRecipient(f.CreatedAt, e.FirstSeen, closure.ClosedAt) && pass.Tells(f.UserId, e.FirstSeen, Switch))
                {
                    due.Add(new DueNotice(f.UserId, e.FirstSeen, to => OutboxMessage.Create(MessageKinds.FollowClosedEmail, new FollowClosedEmail(
                        to.To, bill.Number, bill.Title, closure.Reason, closure.DecidedOn, closure.SourceUrl, FollowEvents.BillPath(bill.Number),
                        NoticeDelivery.AccountPath, to.StopToken))));
                }
            }

            FollowEvents.Taken(e, pass);
        }

        return due;
    }
}
