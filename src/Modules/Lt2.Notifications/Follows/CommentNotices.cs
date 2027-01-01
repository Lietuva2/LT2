using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// New comments under a member's own arguments (design 8.23.9; kind <c>comment</c>, one record per argument per run that found
/// some, key: <see cref="FollowRules.CommentKey"/>): the bill and the link to the argument, never a comment's text, its writer,
/// how many or "Sutinku". Each run reads the comments of its window (<see cref="FollowRules.CommentsWindow"/>). The author is
/// not a follower: the argument's own author is told, by the switch <c>comments</c>, in their rhythm (design 8.24). An email
/// holds one line per argument however many runs found comments on it, with the day of the latest; an argument whose
/// comments in those windows are all deleted or hidden by the time the email is made, or that is no longer shown, is left out.
/// </summary>
internal sealed class CommentNotices(IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, ICommentFeed comments)
    : FollowNoticeKind(bills, titles)
{
    protected override string Kind => BillEventKinds.Comment;

    protected override NoticeSwitch Switch => new(n => n.Comments, n => n.PhoneComments);

    public override async Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        var now = run.Now;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Under one lock, so two runs at once read one window and record it once.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))", ["lt2.follows.comments"], cancellationToken);
        var last = await db.BillEvents.AsNoTracking().Where(e => e.Kind == BillEventKinds.Comment).MaxAsync(e => (DateTimeOffset?)e.FirstSeen, cancellationToken);
        if (last >= now)
        {
            return 0;
        }

        var (since, until) = FollowRules.CommentsWindow(last, now);
        var commented = since >= until ? [] : await comments.CommentedArgumentsAsync(since, until, cancellationToken);
        foreach (var argument in commented)
        {
            FollowEvents.Record(db, argument.BillNumber, BillEventKinds.Comment, FollowRules.CommentKey(argument.ReasonId, now), now, sendable: true);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return commented.Count;
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        if (pass.Which == Pass.Phone && (events = await OfArgumentsNotToldTodayAsync(pass, events, cancellationToken)).Count == 0)
        {
            return [];
        }

        // Each run's window again (the record holds no person), from one read of the comments of all of them: what is still
        // shown, and whose argument it is. A window never reaches further back than three days, so older records only say
        // "not the first run".
        var runs = events.Select(e => e.FirstSeen).Distinct().Order().ToList();
        var horizon = runs[0] - FollowRules.VoteSendWindow;
        var lastRun = runs[^1];
        var earlier = await pass.Db.BillEvents.AsNoTracking()
            .Where(e => e.Kind == BillEventKinds.Comment && e.FirstSeen >= horizon && e.FirstSeen < lastRun)
            .Select(e => e.FirstSeen)
            .Distinct()
            .ToListAsync(cancellationToken);
        var older = await pass.Db.BillEvents.AsNoTracking().AnyAsync(e => e.Kind == BillEventKinds.Comment && e.FirstSeen < horizon, cancellationToken);
        var windows = runs.ToDictionary(r => r, r => FollowRules.CommentsWindow(earlier.Where(t => t < r).Select(t => (DateTimeOffset?)t).DefaultIfEmpty(older ? horizon : null).Max(), r));
        var times = await comments.CommentTimesAsync(windows.Values.Min(w => w.Since), windows.Values.Max(w => w.Until), cancellationToken);
        var still = new Dictionary<(string Number, string Key), List<CommentedArgumentAt>>();
        foreach (var (run, (since, until)) in windows)
        {
            // The comments of each run's window under each argument, the earliest first: the email links to the first new one (8.23.14).
            foreach (var argument in times.Where(c => c.At >= since && c.At < until).OrderBy(c => c.At).ThenBy(c => c.CommentId).GroupBy(c => (c.BillNumber, c.ReasonId)))
            {
                still[(argument.Key.BillNumber, FollowRules.CommentKey(argument.Key.ReasonId, run))] = [.. argument];
            }
        }

        // One line per argument and person in this pass, whatever the number of runs that found comments on it.
        var told = new Dictionary<(Guid Author, Guid Reason), List<(CommentedArgumentAt Comment, DateTimeOffset Seen)>>();
        foreach (var e in events)
        {
            if (still.GetValueOrDefault((e.BillNumber, e.Key)) is not { } commented)
            {
                if (pass.Which != Pass.Phone)
                {
                    // For a phone it falls out by itself: marked, it would use up the argument's one notification of the day.
                    FollowEvents.Dropped(e, pass);
                }

                continue;
            }

            var key = (commented[0].AuthorUserId, commented[0].ReasonId);
            if (!told.TryGetValue(key, out var seen))
            {
                told[key] = seen = [];
            }

            seen.AddRange(commented.Select(c => (c, e.FirstSeen)));
            FollowEvents.Taken(e, pass);
        }

        // The arguments' authors are told, not followers: their switches are read here.
        await pass.KnowAsync(told.Keys.Select(k => k.Author), cancellationToken);
        await pass.KnowSeenAsync(told.Keys.Select(k => k.Author).Distinct().ToList(), told.Values.SelectMany(t => t).Select(t => NewsCodes.Text(t.Comment.CommentId)).Distinct().ToList(), cancellationToken);
        var facts = await BillsAsync(pass, told.Values.Select(t => t[0].Comment.BillNumber), cancellationToken);
        var due = new List<DueNotice>();
        foreach (var (seen, reader) in told.OrderBy(t => t.Value[0].Comment.BillNumber, StringComparer.Ordinal).SelectMany(t => pass.ReadersOf(t.Key.Author, Switch).Select(r => (t.Value, r))))
        {
            var theirs = seen.Where(s => reader.Tells(s.Seen) && !pass.HasSeen(s.Comment.AuthorUserId, NewsCodes.Text(s.Comment.CommentId))).ToList();
            if (theirs.Count == 0)
            {
                continue;
            }

            var argument = theirs.MinBy(s => s.Comment.At).Comment;
            var bill = Bill(facts, argument.BillNumber);
            // The link lands in the discussion, on the first new comment the email reports (design 8.23.6, 8.23.14 point 4): the
            // argument shown, its "Komentarai" open, that comment marked; one no longer shown leaves the page as usual.
            var line = new CommentedArgumentLine(bill.Number, bill.Title, BillTextLinks.ToComment(bill.Number, argument.CommentId), VilniusTime.DateOf(theirs.Max(s => s.Seen)));
            due.Add(new DueNotice(argument.AuthorUserId, theirs.Min(s => s.Seen), to => OutboxMessage.Create(MessageKinds.CommentNoticeEmail, new CommentNoticeEmail(
                to.To, [line], NoticeDelivery.AccountPath, to.StopToken)), reader.DeviceId));
        }

        return due;
    }

    /// <summary>
    /// A phone is told of one argument's comments at most once a day (design 8.34.1): a lively discussion would otherwise ring it at every
    /// run. What comes later the same day waits, unmarked, for the next day's run.
    /// </summary>
    private static async Task<List<BillEvent>> OfArgumentsNotToldTodayAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        var today = VilniusTime.StartOf(VilniusTime.DateOf(pass.Now));
        var toldToday = (await pass.Db.BillEvents.AsNoTracking()
                .Where(e => e.Kind == BillEventKinds.Comment && e.PushedAt >= today)
                .Select(e => e.Key)
                .ToListAsync(cancellationToken))
            .Select(FollowRules.ArgumentOf).ToHashSet(StringComparer.Ordinal);
        return events.Where(e => !toldToday.Contains(FollowRules.ArgumentOf(e.Key))).ToList();
    }
}
