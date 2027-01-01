using Lt2.Notifications.Follows;
using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Push;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Rhythm;

/// <summary>
/// One kind of member email that goes in the person's rhythm (design 8.24): the four follow emails (planned, voted, an
/// organisation's statement, MPs' answers), new proposals to followed bills (8.33.9), followed members' texts (8.25.5) and comments under one's arguments (8.23.9). A kind joins
/// by declaring itself, with no change to the follow job:
/// <list type="number">
/// <item>a class implementing this interface, registered in <see cref="NotificationsModule.AddNotificationsModule"/> with
/// <c>services.AddScoped&lt;IMemberNoticeKind, MyNotices&gt;()</c>;</item>
/// <item>the email it is alone and its part of the gathered one, registered in <see cref="NotificationsModule.AddNotificationsDispatcher"/>
/// with <c>services.AddNotice&lt;MyEmail, MyTemplates&gt;(MessageKinds.MyEmail, order, t =&gt; t.MyEmail, t =&gt; t.MyPart)</c>;</item>
/// <item>its choices on <see cref="NoticeSetting"/> (<see cref="NoticeSwitch"/>), read in <see cref="TakeAsync"/> through <see cref="NoticePass.Tells"/>.</item>
/// </list>
/// The emails it never covers (codes, account and moderation notices, feedback, MP mail) do not go through here: they go at
/// once, each on its own, as they always did.
/// </summary>
internal interface IMemberNoticeKind
{
    /// <summary>
    /// Records what is new since the last run, once per event, with no person in the record (design 8.11.2), and returns how
    /// many events were recorded. Every kind records before any email of the run is made; the kinds share the run's reads
    /// (<see cref="NoticeRun"/>).
    /// </summary>
    Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken);

    /// <summary>
    /// What this kind has for the people one pass serves (<see cref="NoticePass.Tells"/>): one notice per person and thing,
    /// each written as the email it would be alone. It marks the events it took for this pass in <see cref="NoticePass.Db"/>
    /// (the delivery saves them with the emails, in one transaction), so the next pass of the same kind does not take them again.
    /// </summary>
    Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, CancellationToken cancellationToken);
}

/// <summary>
/// One thing a member is told (design 8.24): written for their address as the email it would be alone. When the run has more
/// for the same person, it becomes a line of the gathered email instead.
/// </summary>
/// <param name="UserId">The member; never written anywhere with the event.</param>
/// <param name="Seen">When the job first saw the event: it decides whose choice it belongs to.</param>
/// <param name="Write">The email alone, for the member's address and stop link.</param>
/// <param name="DeviceId">On the phone pass, the one device it is for (<see cref="NoticePass.ReadersOf"/>); null for whichever of theirs it holds for.</param>
internal sealed record DueNotice(Guid UserId, DateTimeOffset Seen, Func<NoticeAddress, OutboxMessage> Write, string? DeviceId = null);

/// <summary>
/// Whom a notice is written for: the member's address and the account's stop link token (design 8.24.1), which every email of
/// the rhythm carries in its payload's <c>StopToken</c>.
/// </summary>
internal sealed record NoticeAddress(string To, string StopToken);

/// <summary>
/// A kind's choices on the follows screen: whether it comes by email, and whether it comes to the person's phones (design 8.34).
/// The two are apart: neither says anything about the other.
/// </summary>
internal sealed record NoticeSwitch(Func<NoticeSetting, bool> Email, Func<NoticeSetting, bool> Phone);

/// <summary>
/// One pass of a run of the follow job, as a kind sees it: which emails are being made, the moment, the cut of a gathered
/// email, and the people's switches and choices. A kind makes the people it may tell known (<see cref="KnowAsync"/>) before it
/// asks whether it tells them; each person's switches are read once for the whole run.
/// </summary>
internal sealed class NoticePass(Pass which, DateTimeOffset? cut, TimeOnly morningAt, NotificationsDb db, NoticeRun run)
{
    private static readonly NoticeSetting Defaults = new();

    private readonly HashSet<(Guid UserId, Guid Code)> seenNews = [];
    private IReadOnlyList<Guid> told = [];

    public Pass Which => which;

    public DateTimeOffset Now => run.Now;

    /// <summary>The run, with what it has read already.</summary>
    public NoticeRun Run => run;

    /// <summary>A gathered email's moment (design 8.24): it holds what was first seen before it. Null for the other passes.</summary>
    public DateTimeOffset? Cut => cut;

    /// <summary><c>Follows:ResponsesAt</c>: the hour of the daily and weekly emails.</summary>
    public TimeOnly MorningAt => morningAt;

    /// <summary>The run's database context, in the delivery's transaction; a kind marks its events here.</summary>
    public NotificationsDb Db => db;

    /// <summary>The events the kind tells in this pass: <see cref="KnowAsync"/> then reads which of them each person has seen in "Naujienos" (design 8.35.4).</summary>
    public void Telling(IEnumerable<BillEvent> events) => told = events.Select(NewsCodes.Of).Distinct().ToList();

    /// <summary>Reads which of <paramref name="codes"/> (<see cref="NewsCodes"/>) the people have seen in "Naujienos".</summary>
    public async Task KnowSeenAsync(IReadOnlyCollection<Guid> userIds, IReadOnlyCollection<Guid> codes, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0 || codes.Count == 0)
        {
            return;
        }

        foreach (var s in await db.NewsSeen.AsNoTracking().Where(s => userIds.Contains(s.UserId) && codes.Contains(s.Code)).Select(s => new { s.UserId, s.Code }).ToListAsync(cancellationToken))
        {
            seenNews.Add((s.UserId, s.Code));
        }
    }

    /// <summary>The person has seen it in "Naujienos", so neither an email nor a phone tells it (design 8.35.4).</summary>
    public bool HasSeen(Guid userId, Guid code) => seenNews.Contains((userId, code));

    /// <summary>Reads the switches and choices of those of <paramref name="userIds"/> the run has not read yet, and what of the pass's news they have seen.</summary>
    public async Task KnowAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken)
    {
        userIds = userIds.Distinct().ToList();
        await KnowSeenAsync((List<Guid>)userIds, told, cancellationToken);
        if (which == Pass.Phone)
        {
            // Most people have no phone turned on: only the others' switches are read.
            userIds = userIds.Distinct().ToList();
            await KnowPhonesAsync(userIds, cancellationToken);
            userIds = userIds.Where(u => run.Phones[u].Count > 0);
        }

        var missing = userIds.Where(u => !run.Settings.ContainsKey(u)).Distinct().ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var found = await db.NoticeSettings.AsNoTracking().Where(n => missing.Contains(n.UserId)).ToDictionaryAsync(n => n.UserId, cancellationToken);
        foreach (var userId in missing)
        {
            run.Settings[userId] = found.GetValueOrDefault(userId);
        }
    }

    /// <summary>Reads the devices of those of <paramref name="userIds"/> the run has not read yet (design 8.34).</summary>
    private async Task KnowPhonesAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken)
    {
        var missing = userIds.Where(u => !run.Phones.ContainsKey(u)).Distinct().ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var found = (await db.PushDevices.AsNoTracking().Where(d => missing.Contains(d.UserId)).Select(d => new { d.UserId, d.Id, d.AddedAt }).ToListAsync(cancellationToken))
            .ToLookup(d => d.UserId, d => new Phone(d.Id, d.AddedAt));
        foreach (var userId in missing)
        {
            run.Phones[userId] = [.. found[userId]];
        }
    }

    /// <summary>Whether a gathered pass may take an event first seen at <paramref name="seen"/>; the other passes take any.</summary>
    public bool Takes(DateTimeOffset seen) => cut is not { } c || RhythmRules.InGathered(seen, c);

    /// <summary>The choice an event first seen at <paramref name="seen"/> belongs to for this person (<see cref="RhythmRules.ChoiceAt"/>).</summary>
    public string? ChoiceOf(Guid userId, DateTimeOffset seen) => RhythmRules.ChoiceAt(Choice(userId), seen);

    /// <summary>
    /// Whether this pass tells the person about an event first seen at <paramref name="seen"/>: the kind's switch is on, and the
    /// event belongs to a choice this pass serves. On a phone (design 8.34) the emails' switch and choice say nothing: whoever
    /// turned notifications on before the event was first seen, and left the kind's phone switch on, is told.
    /// </summary>
    public bool Tells(Guid userId, DateTimeOffset seen, NoticeSwitch choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return which == Pass.Phone
            ? PhonesOf(userId, choices).Any(p => PushRules.Tells(p.AddedAt, seen))
            : choices.Email(Setting(userId) ?? Defaults) && RhythmRules.Serves(which, ChoiceOf(userId, seen));
    }

    /// <summary>The same for an event as a whole: nobody is told what they have seen in "Naujienos" (design 8.35.4).</summary>
    public bool Tells(Guid userId, BillEvent e, NoticeSwitch choices)
    {
        ArgumentNullException.ThrowIfNull(e);
        return !HasSeen(userId, NewsCodes.Of(e)) && Tells(userId, e.FirstSeen, choices);
    }

    /// <summary>
    /// For whom a kind that puts several events into one notice makes it: the person once (a null device), or on the phone pass
    /// each of their devices, since a device is told only the events first seen after it was turned on (design 8.34.1).
    /// </summary>
    public IReadOnlyList<(string? DeviceId, Func<DateTimeOffset, bool> Tells)> ReadersOf(Guid userId, NoticeSwitch choices) =>
        which == Pass.Phone
            ? [.. PhonesOf(userId, choices).Select(p => ((string?)p.DeviceId, (Func<DateTimeOffset, bool>)(seen => PushRules.Tells(p.AddedAt, seen))))]
            : [(null, seen => Tells(userId, seen, choices))];

    /// <summary>The person's devices, none when the person switched the kind off there.</summary>
    private IReadOnlyList<Phone> PhonesOf(Guid userId, NoticeSwitch choices) =>
        run.Phones[userId] is { Count: > 0 } phones && choices.Phone(Setting(userId) ?? Defaults) ? phones : [];

    private RhythmChoice Choice(Guid userId) => Setting(userId) is { } s
        ? new RhythmChoice(s.Frequency, s.FrequencySince, s.PreviousFrequency, s.PreviousSince)
        : RhythmChoice.Default;

    // A person not made known would silently get the defaults: a kind's mistake, never a choice.
    private NoticeSetting? Setting(Guid userId) => run.Settings.TryGetValue(userId, out var s)
        ? s
        : throw new InvalidOperationException("A notice kind asked about a person it did not make known (NoticePass.KnowAsync).");
}
