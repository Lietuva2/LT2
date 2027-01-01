using System.Globalization;
using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// MPs answered on a followed bill (design 8.20.1; kind <c>response</c>, one per answer, key: <see cref="FollowRules.ResponseKey"/>).
/// In one email, one part per bill: each MP's name, faction and stance, and the link to the bill's answers, never the
/// explanation. A person is told only about answers from after they followed, never about the MP they speak for; an answer
/// withdrawn, hidden or changed again by the time the email is made is left out (design 8.24).
/// </summary>
internal sealed class ResponseNotices(
    IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, IMpDirectory mps, IMpResponseFeed responses, IMpLinks links)
    : FollowNoticeKind(bills, titles)
{
    private static readonly StringComparer LithuanianOrder = StringComparer.Create(CultureInfo.GetCultureInfo("lt-LT"), false);

    protected override string Kind => BillEventKinds.Response;

    protected override NoticeSwitch Switch => new(n => n.Responses, n => n.PhoneResponses);

    public override async Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var announced = await responses.AnnouncedAsync(run.Now - FollowRules.EventLookBack, run.Now, cancellationToken);
        if (announced.Count == 0)
        {
            return 0;
        }

        // An event is recorded only for a followed bill (design 8.20.1).
        var followed = (await FollowEvents.FollowedAsync(run, db, FollowKinds.Bill, cancellationToken)).ToHashSet(StringComparer.Ordinal);
        return await FollowEvents.RecordNewAsync(
            db,
            Kind,
            announced.Where(r => followed.Contains(r.BillNumber))
                .Select(r => (r.BillNumber, FollowRules.ResponseKey(r.SeimasPersonId, r.AnnouncedAt), FollowRules.ResponseIsSendable(r.AnnouncedAt, run.Now)))
                .ToList(),
            run.Now,
            cancellationToken);
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        // What is public now, with the stance and the moment each event was recorded for; anything else is left out.
        var from = events.Min(e => FollowRules.ResponseOf(e.Key).AnnouncedAt);
        var publicNow = (await pass.Run.SinceAsync("responses", from, since => responses.AnnouncedAsync(since, pass.Now.AddSeconds(1), cancellationToken), r => r.AnnouncedAt))
            .ToDictionary(r => (r.BillNumber, FollowRules.ResponseKey(r.SeimasPersonId, r.AnnouncedAt)));
        var numbers = events.Select(e => e.BillNumber).Distinct().ToList();
        var followers = await FollowEvents.FollowersAsync(pass, FollowKinds.Bill, numbers, cancellationToken);
        var people = numbers.SelectMany(n => followers[n]).Select(f => f.UserId).Distinct().ToList();
        var speaksFor = people.Count == 0
            ? new Dictionary<Guid, long>()
            : await pass.Run.ManyAsync<Guid, long>("speaks-for", people, missing => links.SpeaksForAsync(missing, cancellationToken));
        var persons = publicNow.Values.Select(r => r.SeimasPersonId).Distinct().ToList();
        var mpsOf = await pass.Run.ManyAsync<long, MpFacts>("mps", persons, missing => mps.MpsAsync(missing, cancellationToken));
        var factions = await pass.Run.ManyAsync<long, string>("factions", persons, missing => mps.FactionsAsync(missing, cancellationToken));
        var facts = await BillsAsync(pass, numbers, cancellationToken);
        var due = new List<DueNotice>();
        foreach (var onBill in events.GroupBy(e => e.BillNumber))
        {
            var shown = new List<(BillEvent Event, PublicResponseFacts Response)>();
            foreach (var e in onBill)
            {
                if (publicNow.GetValueOrDefault((e.BillNumber, e.Key)) is { } response)
                {
                    shown.Add((e, response));
                    FollowEvents.Taken(e, pass);
                }
                else
                {
                    FollowEvents.Dropped(e, pass);
                }
            }

            if (shown.Count == 0)
            {
                continue;
            }

            var bill = Bill(facts, onBill.Key);
            foreach (var f in followers[onBill.Key])
            {
                foreach (var (device, tells) in pass.ReadersOf(f.UserId, Switch))
                {
                    var mine = shown.Where(s => FollowRules.IsRecipient(f.CreatedAt, s.Event.FirstSeen, null) && tells(s.Event.FirstSeen) && !pass.HasSeen(f.UserId, NewsCodes.Of(s.Event))).ToList();
                    var told = FollowRules.ResponsesFor(f.CreatedAt, speaksFor.TryGetValue(f.UserId, out var mp) ? mp : null, mine.Select(s => s.Response));
                    if (told.Count == 0)
                    {
                        continue;
                    }

                    var day = VilniusTime.DateOf(told.Max(r => r.AnnouncedAt));
                    var listed = Listed(told, mpsOf, factions);
                    due.Add(new DueNotice(f.UserId, mine.Min(s => s.Event.FirstSeen), to => OutboxMessage.Create(MessageKinds.FollowResponsesEmail, new FollowResponsesEmail(
                        to.To, bill.Number, bill.Title, day, listed, FollowEvents.BillPath(bill.Number) + "#responses", NoticeDelivery.AccountPath, to.StopToken)), device));
                }
            }
        }

        return due;
    }

    /// <summary>The answers as the email lists them: by stance ("už", "prieš", "neapsisprendė"), then by last name, as on the bill's page.</summary>
    private static List<FollowedResponse> Listed(
        IEnumerable<PublicResponseFacts> told, IReadOnlyDictionary<long, MpFacts> mpsOf, IReadOnlyDictionary<long, string> factions) =>
        told.Select(r => (Response: r, Mp: mpsOf.GetValueOrDefault(r.SeimasPersonId)))
            .OrderBy(x => x.Response.Stance switch { ResponseStances.For => 0, ResponseStances.Against => 1, _ => 2 })
            .ThenBy(x => x.Mp?.LastName ?? "", LithuanianOrder)
            .ThenBy(x => x.Mp?.FirstName ?? "", LithuanianOrder)
            .Select(x => new FollowedResponse(
                x.Mp is { } mp ? mp.FirstName + " " + mp.LastName : x.Response.SeimasPersonId.ToString(CultureInfo.InvariantCulture),
                factions.GetValueOrDefault(x.Response.SeimasPersonId),
                x.Response.Stance))
            .ToList();
}
