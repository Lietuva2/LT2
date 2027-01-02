using System.Globalization;
using Lt2.SharedKernel;

namespace Lt2.Notifications.Follows;

/// <summary>Design 8.11.2 as pure functions: which follow events are sent, when, and to whom.</summary>
internal static class FollowRules
{
    /// <summary>A vote held more than this long before the job first saw it is recorded and never sent.</summary>
    public static readonly TimeSpan VoteSendWindow = TimeSpan.FromDays(3);

    /// <summary>
    /// How far back the job reads votes, statements and answers: past the three days an event may be old when first seen and
    /// the week it may wait for a weekly email (design 8.24), so the email can still read what it reports.
    /// </summary>
    public static readonly TimeSpan EventLookBack = TimeSpan.FromDays(14);

    /// <summary>How many calendar days before the site had it a proposal may have been registered to be news (<see cref="ProposalIsNews"/>).</summary>
    public const int ProposalNewsDays = 14;

    /// <summary>
    /// How long the follow job's records are kept (design 8.24, the designer's proposal: 30 days): past the 14-day look-back,
    /// a weekly email's week and the three-day rule, so no pass can still need an older one.
    /// </summary>
    public static readonly TimeSpan EventRetention = TimeSpan.FromDays(30);

    /// <summary>
    /// From when a followed bill's texts can be new to the person (design 8.11.8): the moment kept, but no longer ago than what they saw
    /// is kept (8.35.4), so nothing seen is new again when that record goes.
    /// </summary>
    public static DateTimeOffset NewSince(DateTimeOffset lastSeen, DateTimeOffset now) => lastSeen > now - NewsSeenRules.Kept ? lastSeen : now - NewsSeenRules.Kept;

    /// <summary>
    /// A visit to a followed bill's page that left nothing unseen (design 8.11.8): the moment kept is the visit's, never earlier than the one kept (two pages opened
    /// at once, or a clock behind), so what was new once never becomes new again.
    /// </summary>
    public static DateTimeOffset Seen(DateTimeOffset previous, DateTimeOffset now) => now > previous ? now : previous;

    public static string PlannedKey(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateOnly PlannedDateOf(string key) => DateOnly.ParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string VotedKey(long voteId) => voteId.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The key of a moderator's close as an event (design 8.1 step 6): the moment the record closed, so a close undone and made
    /// again is a new event.
    /// </summary>
    public static string ClosedKey(DateTimeOffset closedAt) => closedAt.UtcTicks.ToString(CultureInfo.InvariantCulture);

    /// <summary>A close the job first sees more than three days after it was made is recorded and never sent, as a vote.</summary>
    public static bool ClosedIsSendable(DateTimeOffset closedAt, DateTimeOffset firstSeen) => firstSeen - closedAt <= VoteSendWindow;

    /// <summary>The key of an MP's follow: the Seimas person id, stable across terms.</summary>
    public static string MpKey(long seimasPersonId) => seimasPersonId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The key of an organisation's follow, and of a statement's event: the id in the Appeals module.</summary>
    public static string IdKey(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>
    /// The link to a member's text on the bill's page (design 8.25.5) that lands on it (8.23.6): an argument shown even beyond the
    /// first two of its side, a comment with its "Komentarai" open through it (<see cref="BillTextLinks"/>).
    /// </summary>
    public static string TextPath(string billNumber, string kind, Guid id) =>
        kind == MemberTextKinds.Comment ? BillTextLinks.ToComment(billNumber, id) : BillTextLinks.ToReason(billNumber, id);

    /// <summary>
    /// The key of a comments notice's record (design 8.23.14, no person): the argument's id (its first 80 bits, as 20 hexadecimal
    /// digits) and the run's moment in milliseconds, within the 40 characters the key has.
    /// </summary>
    public static string CommentKey(Guid reasonId, DateTimeOffset run) =>
        reasonId.ToString("N", CultureInfo.InvariantCulture)[..20] + ":" + run.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>The argument a comments notice's record is of, as its key names it.</summary>
    public static string ArgumentOf(string commentKey)
    {
        ArgumentNullException.ThrowIfNull(commentKey);
        return commentKey[..20];
    }

    /// <summary>How far back the comments notice's first run looks (design 8.23.14): the last hour.</summary>
    public static readonly TimeSpan CommentsFirstLookBack = TimeSpan.FromHours(1);

    /// <summary>
    /// How long before a run its comments' window ends (design 8.23.14): a comment is stamped when it is written and becomes
    /// visible when its transaction commits, so the window stops this far behind the run and the next one starts there.
    /// </summary>
    public static readonly TimeSpan CommentsMargin = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The comments one run of the notice reads (design 8.23.9, 8.23.14): from where the last run that told someone stopped
    /// (or the last hour on the first run) to the run's moment less <see cref="CommentsMargin"/>; the windows of successive runs
    /// meet without a gap or an overlap; never more than three days back, as nothing older is sent (design 8.11.2).
    /// </summary>
    public static (DateTimeOffset Since, DateTimeOffset Until) CommentsWindow(DateTimeOffset? lastTold, DateTimeOffset now)
    {
        var since = (lastTold ?? now - CommentsFirstLookBack) - CommentsMargin;
        return (since < now - VoteSendWindow ? now - VoteSendWindow : since, now - CommentsMargin);
    }
    /// <summary>
    /// A planned date first seen on its sitting day or later is recorded and never sent: a past one so a backfill sends
    /// nothing, the day itself because by then a member has nothing left to do about it (design 8.11.2; owner, 2026-11-29:
    /// a bill the approved agenda adds on the sitting day gets no "planned" email).
    /// </summary>
    public static bool PlannedIsSendable(DateOnly plannedDate, DateTimeOffset firstSeen) => plannedDate > VilniusTime.DateOf(firstSeen);

    /// <summary>A committee day's key: the committee's address and the day, "biudzeto-ir-finansu-komitetas/2026-12-09".</summary>
    public static string CommitteeKey(string committee, DateOnly day) => committee + "/" + PlannedKey(day);

    /// <summary>
    /// A committee day is sent only while it is still the bill's next day on its main committee's agenda and not past, as a
    /// planned date (design 8.32.6); otherwise it is never sent.
    /// </summary>
    public static bool CommitteeStillHolds(string key, BillCommitteeDay? current, DateTimeOffset now) =>
        current is { } plan && CommitteeKey(plan.Committee, plan.Day) == key && plan.Day >= VilniusTime.DateOf(now);

    /// <summary>A vote held more than three days before it was first seen is recorded and never sent.</summary>
    public static bool VoteIsSendable(DateTimeOffset heldAt, DateTimeOffset firstSeen) => firstSeen - heldAt <= VoteSendWindow;

    /// <summary>
    /// At most one email of the kind per bill per Vilnius day, for "planned" dates and new proposals: a date that moves again, or
    /// more proposals, the same day wait for the next day.
    /// </summary>
    public static bool MaySendToday(DateTimeOffset? lastSentForBill, DateTimeOffset now) =>
        lastSentForBill is not { } last || VilniusTime.DateOf(last) < VilniusTime.DateOf(now);

    /// <summary>
    /// Whether a bill's planned date moved, and from which date (design 8.11.2): the bill's latest other planned date first seen
    /// before this one, when that date was not yet past as this one was first seen (the bill was taken off that day's agenda).
    /// A date already past by then is not a move: its sitting came, and the bill goes on to its next stage or another sitting.
    /// Null when the bill was put on the agenda.
    /// </summary>
    public static DateOnly? PlannedMovedFrom(DateOnly date, DateTimeOffset firstSeen, IEnumerable<(DateOnly Date, DateTimeOffset FirstSeen)> earlier)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        var before = earlier.Where(e => e.FirstSeen < firstSeen && e.Date != date).OrderByDescending(e => e.FirstSeen).Select(e => (DateOnly?)e.Date).FirstOrDefault();
        return before is { } previous && previous >= VilniusTime.DateOf(firstSeen) ? previous : null;
    }

    /// <summary>
    /// A waiting planned date is sent only while it is still the bill's current one and not yet past; otherwise it is
    /// superseded (the current date is its own event) and never sent.
    /// </summary>
    public static bool PlannedStillHolds(DateOnly waitingDate, DateOnly? currentDate, DateTimeOffset now) =>
        currentDate == waitingDate && waitingDate >= VilniusTime.DateOf(now);

    /// <summary>The key of a bill's registration as an event (design 8.11.9): its day.</summary>
    public static string RegisteredKey(DateOnly day) => PlannedKey(day);

    /// <summary>How many calendar days after its registration a bill may first be known with a followed tag and still be told of: its tags come with its description.</summary>
    public const int RegisteredNewsDays = 14;

    /// <summary>A registered bill goes to those who followed one of its tags by the end of the day it was registered; what was there before is on the tag's list.</summary>
    public static bool IsRegisteredRecipient(DateTimeOffset followedAt, DateTimeOffset firstSeen, DateOnly registeredOn) =>
        IsRecipient(followedAt, firstSeen, VilniusTime.StartOf(registeredOn.AddDays(1)));

    /// <summary>The key of a bill's new proposals as an event (design 8.33.9): the moment of the import that found them, one for all it found.</summary>
    public static string ProposalsKey(DateTimeOffset listedAt) => listedAt.UtcTicks.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether a proposal the site first had at <paramref name="listedAt"/> is news (design 8.33.9): registered at most 14 calendar days before
    /// that day in Vilnius, as data.gov.lt gives some days later; an older one came with a first import or a bill known late.
    /// </summary>
    public static bool ProposalIsNews(DateOnly registeredOn, DateTimeOffset listedAt) => registeredOn >= VilniusTime.DateOf(listedAt).AddDays(-ProposalNewsDays);

    /// <summary>Proposals the job first sees more than three days after the site had them are recorded and never sent, as a vote.</summary>
    public static bool ProposalsAreSendable(DateTimeOffset listedAt, DateTimeOffset firstSeen) => firstSeen - listedAt <= VoteSendWindow;

    /// <summary>
    /// An event goes to members who followed the bill before it was first seen; a vote, also only to those who followed
    /// before it was held, so nobody is told about an event from before they followed (design 8.11.7).
    /// </summary>
    public static bool IsRecipient(DateTimeOffset followedAt, DateTimeOffset firstSeen, DateTimeOffset? heldAt) =>
        followedAt < firstSeen && (heldAt is not { } held || followedAt < held);

    /// <summary>
    /// A planned date goes to those who followed the bill before the job first saw it and before the site first had the date
    /// (<paramref name="plannedSince"/>): a date already on the bill's page when someone followed is nothing new to them, even
    /// when they are its first follower and so the job first sees it after they follow (design 8.11.2).
    /// </summary>
    public static bool IsPlannedRecipient(DateTimeOffset followedAt, DateTimeOffset firstSeen, DateTimeOffset? plannedSince) =>
        IsRecipient(followedAt, firstSeen, plannedSince);

    /// <summary>
    /// An organisation's statement that first became public more than three days before the job first saw it is recorded and
    /// never sent (design 8.14.14, stage B; the window of 8.11.2).
    /// </summary>
    public static bool StatementIsSendable(DateTimeOffset firstPublicAt, DateTimeOffset firstSeen) => firstSeen - firstPublicAt <= VoteSendWindow;

    /// <summary>
    /// A statement goes to those who followed the organisation before the job first saw it and before it became public, so
    /// nobody is told about a statement from before they followed (design 8.14.14: "only those who followed before").
    /// </summary>
    public static bool IsStatementRecipient(DateTimeOffset followedAt, DateTimeOffset firstSeen, DateTimeOffset firstPublicAt) =>
        IsRecipient(followedAt, firstSeen, firstPublicAt);

    /// <summary>
    /// A followed member's argument (design 8.25.5) that became public more than three days before the job first saw it is
    /// recorded and never sent, as an organisation's statement (the window of 8.11.2).
    /// </summary>
    public static bool MemberArgumentIsSendable(DateTimeOffset publishedAt, DateTimeOffset firstSeen) => firstSeen - publishedAt <= VoteSendWindow;

    /// <summary>
    /// A followed member's argument goes to those who followed the member before it became public and before the job first saw
    /// it (design 8.25.5: nobody hears of a text from before they followed), never to its author.
    /// </summary>
    public static bool IsMemberArgumentRecipient(Guid follower, Guid author, DateTimeOffset followedAt, DateTimeOffset firstSeen, DateTimeOffset publishedAt) =>
        follower != author && IsRecipient(followedAt, firstSeen, publishedAt);

    /// <summary>
    /// The key of an MP's answer as an event (design 8.20.1, 8.24): the Seimas person number and the moment the stance now shown
    /// became public, so a stance changed again is a new event and a changed explanation is none.
    /// </summary>
    public static string ResponseKey(long seimasPersonId, DateTimeOffset announcedAt) =>
        seimasPersonId.ToString(CultureInfo.InvariantCulture) + "@" + announcedAt.UtcTicks.ToString(CultureInfo.InvariantCulture);

    /// <summary>The person number and the moment of <see cref="ResponseKey"/>.</summary>
    public static (long SeimasPersonId, DateTimeOffset AnnouncedAt) ResponseOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var at = key.IndexOf('@', StringComparison.Ordinal);
        return (long.Parse(key[..at], CultureInfo.InvariantCulture), new DateTimeOffset(long.Parse(key[(at + 1)..], CultureInfo.InvariantCulture), TimeSpan.Zero));
    }

    /// <summary>
    /// An answer the job first sees more than three days after its stance became public is recorded and never sent, as a vote
    /// (design 8.24: the three-day rule is about when the job first sees an event).
    /// </summary>
    public static bool ResponseIsSendable(DateTimeOffset announcedAt, DateTimeOffset firstSeen) => firstSeen - announcedAt <= VoteSendWindow;

    /// <summary>The <c>Follows:ResponsesAt</c> setting as a time, the hour of the daily and weekly emails (design 8.24); an unreadable value falls back to the default, 08:00.</summary>
    public static TimeOnly ResponsesAt(string setting) =>
        TimeOnly.TryParseExact(setting, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : new TimeOnly(8, 0);

    /// <summary>
    /// The answers one follower of a bill is told about (design 8.20.1): those whose stance became public after the person
    /// followed the bill (never something from before they followed), leaving out the MP the person speaks for as the MP's own
    /// account or an office member (design 8.20.1: none about their own MP's responses). Empty: no email for that person.
    /// </summary>
    public static IReadOnlyList<PublicResponseFacts> ResponsesFor(DateTimeOffset followedAt, long? speaksFor, IEnumerable<PublicResponseFacts> responses)
    {
        ArgumentNullException.ThrowIfNull(responses);
        return responses.Where(r => followedAt < r.AnnouncedAt && r.SeimasPersonId != speaksFor).ToList();
    }
}
