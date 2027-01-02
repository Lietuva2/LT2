using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>Who is told of a bill, and since when.</summary>
/// <param name="Tags">The bill's tags they follow, when they follow those and not the bill itself (design 8.11.9); null otherwise.</param>
internal sealed record BillFollower(Guid UserId, DateTimeOffset Since, IReadOnlyList<string>? Tags);

/// <summary>
/// What the Seimas and its committees do with a bill, told to those who follow the bill and, under a switch of its own that is off until turned on, to
/// those who follow one of its tags (design 8.11.9). Who follows the bill itself is told as its follower only, and a bill marked "Man neaktualu"
/// (8.35.5) is not told by its tags.
/// </summary>
internal abstract class SeimasNoticeKind(IBillCatalogue bills, IReadableTitles titles, ITagDirectory tags) : FollowNoticeKind(bills, titles)
{
    /// <summary>The choices of who is told by a tag.</summary>
    protected virtual NoticeSwitch TagSwitch => new(n => n.TagSeimas, n => n.PhoneTagSeimas);

    protected bool Tells(NoticePass pass, BillFollower follower, BillEvent e)
    {
        ArgumentNullException.ThrowIfNull(pass);
        ArgumentNullException.ThrowIfNull(follower);
        return pass.Tells(follower.UserId, e, follower.Tags is null ? Switch : TagSwitch);
    }

    /// <summary>The bills somebody follows, themselves or by a tag.</summary>
    protected async Task<List<string>> FollowedBillsAsync(NoticeRun run, NotificationsDb db, CancellationToken cancellationToken) =>
        (await FollowEvents.FollowedAsync(run, db, FollowKinds.Bill, cancellationToken)).Union((await TaggedAsync(run, db, cancellationToken)).Keys, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The bills with a tag somebody follows, each with those tags as it writes them; read once per run.</summary>
    protected Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> TaggedAsync(NoticeRun run, NotificationsDb db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.OnceAsync("tagged", async () => await tags.BillsWithAsync(await FollowEvents.FollowedAsync(run, db, FollowKinds.Tag, cancellationToken), cancellationToken));
    }

    /// <summary>The followers of the given bills, each person once a bill; they are made known to the pass.</summary>
    protected async Task<ILookup<string, BillFollower>> FollowersAsync(NoticePass pass, IReadOnlyCollection<string> numbers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pass);
        var own = await FollowEvents.FollowersAsync(pass, FollowKinds.Bill, numbers, cancellationToken);
        var followers = own.SelectMany(g => g.Select(f => (Number: g.Key, Follower: new BillFollower(f.UserId, f.CreatedAt, null)))).ToList();
        var all = await TaggedAsync(pass.Run, pass.Db, cancellationToken);
        var tagged = numbers.Where(all.ContainsKey).ToDictionary(n => n, n => all[n].ToDictionary(SearchText.Fold, StringComparer.Ordinal), StringComparer.Ordinal);
        if (tagged.Count > 0)
        {
            var byTag = await FollowEvents.FollowersAsync(pass, FollowKinds.Tag, tagged.SelectMany(b => b.Value.Keys).Distinct().ToList(), cancellationToken);
            var hidden = (await pass.Run.OnceAsync("hidden", () => pass.Db.HiddenSuggestions.AsNoTracking().Select(h => new { h.UserId, h.BillNumber }).ToListAsync(cancellationToken)))
                .Select(h => (h.UserId, h.BillNumber)).ToHashSet();
            foreach (var (number, theirs) in tagged)
            {
                var follow = own[number].Select(f => f.UserId).ToHashSet();
                followers.AddRange(theirs.Keys.SelectMany(k => byTag[k]).GroupBy(f => f.UserId)
                    .Where(p => !follow.Contains(p.Key) && !hidden.Contains((p.Key, number)))
                    .Select(p => (number, new BillFollower(p.Key, p.Min(f => f.CreatedAt), p.Select(f => theirs[f.Key]).ToList()))));
            }
        }

        return followers.ToLookup(f => f.Number, f => f.Follower, StringComparer.Ordinal);
    }
}

/// <summary>
/// A bill with a followed tag was registered (design 8.11.9, kind <c>registered</c>, key: the day): the bill, the day and which of its tags the person
/// follows. Off until turned on. Told once the bill has the tag, which comes with its description, and at most
/// <see cref="FollowRules.RegisteredNewsDays"/> days after the registration; not to those who follow the bill itself by then.
/// </summary>
internal sealed class TagBillNotices(IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, ITagDirectory tags)
    : SeimasNoticeKind(bills, titles, tags)
{
    protected override string Kind => BillEventKinds.Registered;

    protected override NoticeSwitch Switch => new(n => n.TagNew, n => n.PhoneTagNew);

    protected override NoticeSwitch TagSwitch => Switch;

    public override async Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var tagged = await TaggedAsync(run, db, cancellationToken);
        if (tagged.Count == 0)
        {
            return 0;
        }

        var registered = await Bills.RegisteredSinceAsync(VilniusTime.DateOf(run.Now).AddDays(-FollowRules.RegisteredNewsDays), cancellationToken);
        return await FollowEvents.RecordNewAsync(
            db,
            Kind,
            registered.Where(b => tagged.ContainsKey(b.Key)).Select(b => (b.Key, FollowRules.RegisteredKey(b.Value), true)).ToList(),
            run.Now,
            cancellationToken);
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        var numbers = events.Select(e => e.BillNumber).Distinct().ToList();
        var followers = await FollowersAsync(pass, numbers, cancellationToken);
        var facts = await BillsAsync(pass, numbers, cancellationToken);
        var due = new List<DueNotice>();
        foreach (var e in events)
        {
            var bill = Bill(facts, e.BillNumber);
            var day = FollowRules.PlannedDateOf(e.Key);
            foreach (var f in followers[e.BillNumber])
            {
                if (f.Tags is { } theirs && FollowRules.IsRegisteredRecipient(f.Since, e.FirstSeen, day) && Tells(pass, f, e))
                {
                    due.Add(new DueNotice(f.UserId, e.FirstSeen, to => OutboxMessage.Create(MessageKinds.FollowTagBillEmail, new FollowTagBillEmail(
                        to.To, bill.Number, bill.Title, day, theirs, FollowEvents.BillPath(bill.Number), NoticeDelivery.AccountPath, to.StopToken))));
                }
            }

            FollowEvents.Taken(e, pass);
        }

        return due;
    }
}
