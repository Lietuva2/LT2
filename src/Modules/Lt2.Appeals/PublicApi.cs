using Lt2.SharedKernel;

namespace Lt2.Appeals;

// What the Appeals module answers and accepts. Codes are lower-case English words, stable for the API: side for |
// against; record status open | closed | rejected (hidden by a moderator); reason status pending | published | hidden |
// merged; threshold set by default | moderator; description source moderator | ai-draft | ai; report target record (its
// description) | reason | organisation | statement.
//
// Design 8.12: every active bill is open. A bill's record (the record) is created when first needed and has no
// initiator; the answers for an active bill without one are the empty open state, not "not found".
//
// Privacy (design 6.1, 6.3): nothing here carries another person's position, and nothing tells who took part first on a
// bill. The only side of a person any operation returns is the caller's own, in MyBillRecord.

/// <summary>
/// Both sides together, each with the count for accounts older than 30 days (design 6.6). Built only through the
/// module's count rule, so the two numbers never travel apart.
/// </summary>
public sealed record SideCounts(int For, int ForOlderThan30Days, int Against, int AgainstOlderThan30Days)
{
    public static readonly SideCounts None = new(0, 0, 0, 0);

    public int Total => For + Against;

    /// <summary>
    /// How many of the side confirmed their identity (design 6.2), as of the last night's count; null when too few to say
    /// (<c>Identity:GroupMinimum</c>, of them or of the rest of the side).
    /// </summary>
    public int? ForConfirmed { get; init; }

    public int? AgainstConfirmed { get; init; }
}

/// <summary>The threshold as everyone sees it (design 8.12.2).</summary>
/// <param name="Value">The threshold that applies today: the bill's own or the default, never below the minimum.</param>
/// <param name="SetBy"><c>default</c> or <c>moderator</c>.</param>
/// <param name="Note">A moderator's public statement for the bill's own number.</param>
/// <param name="Participants">Positions on both sides together.</param>
/// <param name="EnteredSummaries">The bill has entered a summary sent to MPs.</param>
public sealed record ThresholdInfo(int Value, string SetBy, string? Note, int Participants, bool Reached, bool EnteredSummaries);

/// <summary>
/// A public argument. <paramref name="AuthorName"/> is <c>null</c> when the author gave no display name;
/// <paramref name="AuthorProfileId"/> is the public profile id of an author whose profile is public (design 8.25.4), null for
/// everyone else.
/// </summary>
public sealed record ReasonInfo(Guid Id, string Side, string Text, string? AuthorName, int Endorsements, string Status, DateTimeOffset CreatedAt, string? AuthorProfileId = null)
{
    /// <summary>The code of what it says now, once it was edited in public (design 8.35.4): a page tells by it which text stood on the screen.</summary>
    public Guid? Revision { get; init; }

    /// <summary>How many comments it shows (design 8.23.6); set only in the bill's public answer.</summary>
    public int Comments { get; init; }

    /// <summary>The name is the one the author confirmed (design 6.2, "Confirmed name"): shown with its mark; set only in the bill's public answer.</summary>
    public bool NameConfirmed { get; init; }

    /// <summary>The proposals it is about (design 8.33.7), those that can be shown.</summary>
    public IReadOnlyList<ProposalTitle> Proposals { get; init; } = [];

    /// <summary>The MPs it mentions (design 8.36).</summary>
    public IReadOnlyList<MpFacts> Mps { get; init; } = [];

    /// <summary>The members with a public profile it mentions (design 8.36), those who may be mentioned now.</summary>
    public IReadOnlyList<PublicProfileFacts> Members { get; init; } = [];
}

/// <summary>The card beside the name of a member with a public profile (design 8.25.4): once per person per bill's answer.</summary>
public sealed record AuthorCard(string ProfileId, string Name, string? About);

/// <summary>How many published arguments each side of a bill's record has (design 8.12.1): what "Rodoma 2 iš 15" counts.</summary>
public sealed record ReasonTotals(int For, int Against)
{
    public static readonly ReasonTotals None = new(0, 0);

    public int Of(string side) => side == Sides.For ? For : Against;
}

/// <summary>
/// One page of a side's published arguments (design 8.12.1, owner 2026-11-19), in the page's order: the counted "Man svarbu"
/// marks, most first, then the oldest first. <paramref name="Total"/> is the side's count, <paramref name="NextCursor"/> where
/// the next page starts (null after the last), <paramref name="Cards"/> the profiles among this page's names.
/// </summary>
public sealed record ReasonPage(string Side, IReadOnlyList<ReasonInfo> Items, int Total, string? NextCursor, IReadOnlyList<AuthorCard> Cards);

/// <summary>One published argument with its bill (a link to it, design 8.12.1), and its author's card when they have a profile.</summary>
public sealed record ReasonOnBill(string BillNumber, ReasonInfo Reason, IReadOnlyList<AuthorCard> Cards);

/// <summary>
/// A bill as people take part on it (design 8.12.1), the same for everyone. <paramref name="Id"/> is null while the bill
/// has no record (nobody has taken part and no moderator has acted); the counts are then zero.
/// </summary>
/// <param name="Status"><c>open</c>, <c>closed</c>, or <c>rejected</c> (taking part closed by the moderators).</param>
/// <param name="Description">What the bill is about (design 8.13); empty while there is none.</param>
/// <param name="DescriptionSource"><c>moderator</c>, <c>ai-draft</c> or <c>ai</c>; null without a description.</param>
/// <param name="DescriptionUrl">The official text the description was made from, when known (design 8.13).</param>
/// <param name="DescriptionAt">When the description's text was made or last changed; null without one or when unknown.</param>
/// <param name="DescriptionCheckedAt">When the description was last found accurate against newer text without a change (design 8.13.3); null otherwise.</param>
/// <param name="HiddenStatement">For a hidden record: the moderators' statement; nothing else of it is shown.</param>
/// <param name="Reasons">The first page of each side's arguments (<see cref="ReasonPages.First"/> each, design 8.12.1); the rest by <see cref="IAppealsModule.ReasonsAsync"/>.</param>
/// <param name="ReasonTotals">How many published arguments each side has.</param>
/// <param name="ClosedReason">
/// Why a closed record closed (design 8.1 step 6): <c>vote</c> (the final vote, <paramref name="ClosingVoteId"/>); or the Seimas
/// rejected the bill (<c>rejected</c>), its initiators withdrew it (<c>withdrawn</c>) or it was adopted in a vote the open data does
/// not have (<c>adopted</c>), on <paramref name="ClosedDecidedOn"/>, as <paramref name="ClosedSourceUrl"/> on lrs.lt says; null while open.
/// </param>
public sealed record BillRecordInfo(
    Guid? Id,
    BillFacts Bill,
    string Status,
    string Description,
    string? DescriptionSource,
    string? DescriptionUrl,
    DateTimeOffset? DescriptionAt,
    SideCounts Counts,
    ThresholdInfo Threshold,
    IReadOnlyList<ReasonInfo> Reasons,
    SurgeInfo? Surge,
    long? ClosingVoteId,
    DateTimeOffset? ClosedAt,
    PlannedDate? Planned,
    string? HiddenStatement,
    IReadOnlyList<AuthorCard>? Cards = null,
    ReasonTotals? ReasonTotals = null,
    string? ClosedReason = null,
    DateOnly? ClosedDecidedOn = null,
    string? ClosedSourceUrl = null,
    string? PlainTitle = null,
    bool DescriptionReported = false,
    DateTimeOffset? DescriptionCheckedAt = null,
    BroadInterestInfo? BroadInterest = null)
{
    /// <summary>Whether <see cref="DescriptionUrl"/> is the bill's explanatory note, as far as the site knows (design 8.13).</summary>
    public bool DescriptionFromNote { get; init; }

    /// <summary>Whether the description was compared with a newer text since it was made from <see cref="DescriptionUrl"/> (design 8.13); true only when that is a bill's text.</summary>
    public bool DescriptionCompared { get; init; }

    /// <summary>What the bill is about (design 8.13.5), from the broad subject to the narrow one; empty without a description.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}

/// <summary>
/// The bill is marked "Aktualus" (design 8.13.4): why, and who judged so (<see cref="InterestJudges"/>). A bill not
/// marked, or not judged, has none.
/// </summary>
public sealed record BroadInterestInfo(string Reason, string By);

/// <summary>
/// What a bill's link previews take from its record (design 8.13.1, "Off the site"), read without its counts or arguments:
/// the status, the description with its source and readable title (none without a description, none on a hidden record), and
/// whether a report about the description is open. The same as the matching fields of <see cref="BillRecordInfo"/>.
/// </summary>
public sealed record RecordDescription(string Status, string Description, string? DescriptionSource, string? PlainTitle, bool DescriptionReported);

/// <summary>The arguments' pages (design 8.12.1, owner 2026-11-19): the record carries the first of each side, the rest come a page at a time.</summary>
public static class ReasonPages
{
    /// <summary>Each side's arguments shown first, carried in the bill's answer.</summary>
    public const int First = 2;

    /// <summary>The arguments "Rodyti daugiau argumentų" adds (owner, 2026-11-19: a list of texts, 20 a press).</summary>
    public const int Step = Lt2.Vocabulary.ListPaging.TextStep;

    /// <summary>The most one page holds.</summary>
    public const int Max = 100;

    /// <summary>A page's size: as asked, from 1 to <see cref="Max"/>; a <see cref="Step"/> when not asked.</summary>
    public static int Limit(int? asked) => asked is { } n ? Math.Clamp(n, 1, Max) : Step;

    /// <summary>Where a page starts: the cursor is the number of arguments before it; anything else starts at the first.</summary>
    public static int Offset(string? cursor) =>
        int.TryParse(cursor, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>The next page's cursor, or null when the page holds the side's last argument.</summary>
    public static string? NextCursor(int offset, int taken, int total) =>
        offset + taken < total ? (offset + taken).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
}

/// <summary>
/// A bill as the agenda shows it (design 8.12.5): its record's public numbers, or zeros for an active bill nobody took
/// part in. Nothing about any person.
/// </summary>
/// <param name="RecordId">The record; null while the bill has none.</param>
/// <param name="Status"><c>open</c>, <c>closed</c>, or <c>rejected</c>.</param>
/// <param name="Arguments">The record's published arguments; 0 for a hidden record.</param>
/// <param name="Activity">
/// The bill's activity, which orders a day's bills on the agenda and the front page (design 8.11.1, 8.12.5): participants,
/// published arguments and followers added up, as every list of bills counts it; a bill without a record has its followers;
/// 0 for a hidden record, which shows no numbers. Only an order: no row shows it or the follower number in it.
/// </param>
/// <param name="PlainTitle">The record's readable title (design 8.13.1), read with the row; null without one and for a hidden record.</param>
/// <param name="BroadInterest">Marked "Aktualus" (design 8.13.4), for the agenda's filter; false for a hidden record.</param>
public sealed record BillRecordState(
    string BillNumber, Guid? RecordId, string Status, SideCounts Counts, ThresholdInfo Threshold, int Arguments = 0, int Activity = 0, string? PlainTitle = null,
    bool BroadInterest = false)
{
    /// <summary>What the bill is about (design 8.13.5), as its page shows it.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}

/// <summary>
/// The surge note (design 6.6): in the last <paramref name="WindowHours"/> hours, <paramref name="SharePercent"/> % of the
/// positions taken came from accounts that became members within the same hours. An aggregate; never a person.
/// </summary>
public sealed record SurgeInfo(int SharePercent, int WindowHours, int RecentPositions, int FromNewAccounts);

/// <summary>
/// A bill in <c>/projektai</c> (design 8.12.5); <paramref name="Id"/> null while it has no record. <paramref name="Arguments"/>
/// is how many published arguments it has; <paramref name="LastActivityAt"/> its last activity (owner, 2026-11-17), null while
/// there was none.
/// </summary>
public sealed record BillListItem(
    Guid? Id, BillFacts Bill, string Status, SideCounts Counts, ThresholdInfo Threshold, PlannedDate? Planned, int Arguments, DateTimeOffset? LastActivityAt = null,
    string? PlainTitle = null, bool BroadInterest = false)
{
    /// <summary>How the Seimas finished the bill and on which day, on the closed tab; null on an open one.</summary>
    public BillEnd? End { get; init; }

    /// <summary>What the bill is about (design 8.13.5), as its page shows it.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}

/// <summary>
/// One page of a tab of <c>/projektai</c> and how many bills the tab holds (<paramref name="Total"/>). With a search, or
/// "Mano" with another filter, <see cref="OtherTotal"/> is how many the same search keeps in the other tab (design 8.12.5, "Uždarytuose
/// rasta: {n}"), narrowed by <see cref="BillListQuery.OtherOnly"/> only (the filters its link carries); null otherwise.
/// </summary>
public sealed record BillListPage(IReadOnlyList<BillListItem> Items, int Total, string? NextCursor)
{
    public int? OtherTotal { get; init; }

    /// <summary>How many bills of the tab the same query keeps without "Aktualūs" (design 8.12.5, "Visi").</summary>
    public int AllTotal { get; init; }

    /// <summary>How many of <see cref="AllTotal"/> are marked "Aktualus" (8.13.4).</summary>
    public int MarkedTotal { get; init; }
}

/// <summary>
/// What <c>/projektai</c> asks for (design 8.12.5): active bills (or, with <paramref name="Closed"/>, closed records), a
/// search by number or title, only those planned soon, the order (<see cref="BillSorts"/>; activity by default, of closed records
/// the latest decision) and the page:
/// <paramref name="Limit"/> bills (20 when none; 1 to 200) from <paramref name="Cursor"/> on.
/// </summary>
public sealed record BillListQuery(string? Search = null, bool PlannedOnly = false, bool Closed = false, string? Cursor = null, string? Sort = null, int? Limit = null)
{
    /// <summary>
    /// The bills the host narrows the list to, from another module (design 8.32.4: those a committee leads, those with a
    /// committee day within 14 days); null for no such narrowing. Applied as the search is, to both tabs.
    /// </summary>
    public IReadOnlySet<string>? Only { get; init; }

    /// <summary>
    /// The bills the other tab's count (<see cref="BillListPage.OtherTotal"/>) is narrowed to: only the filters the link to the
    /// other tab carries ("Komitetas", "Mano"); null for none.
    /// </summary>
    public IReadOnlySet<string>? OtherOnly { get; init; }

    /// <summary>
    /// Only the bills marked "Aktualus" (design 8.13.4), in either tab; the other tab's count keeps it too, as the
    /// link to it carries the filter.
    /// </summary>
    public bool BroadInterestOnly { get; init; }

    /// <summary>"Mano" is chosen with another filter: the other tab is counted without a text search too, as the link to it carries the filter.</summary>
    public bool CountOther { get; init; }
}

/// <summary>The orders of <c>/projektai</c> (design 8.12.5, decided 2026-11-14; <see cref="Latest"/> owner, 2026-11-17).</summary>
public static class BillSorts
{
    public const string Activity = "activity";
    public const string Participants = "participants";
    public const string Arguments = "arguments";
    public const string Planned = "planned";

    /// <summary>"Naujausia veikla": the latest activity first, bills without any last.</summary>
    public const string Latest = "latest";

    public static readonly IReadOnlyList<string> All = [Activity, Participants, Arguments, Planned, Latest];

    /// <summary>An unknown or missing sort is activity, the default.</summary>
    public static string Of(string? sort) => sort is not null && All.Contains(sort) ? sort : Activity;

    /// <summary>"Baigti" only: the bill the Seimas decided on last first, the default there.</summary>
    public const string Decided = "decided";

    /// <summary>The orders of closed records: an unknown or missing sort is <see cref="Decided"/>.</summary>
    public static string OfClosed(string? sort) => sort == Activity ? Activity : Decided;
}

/// <summary>
/// The caller's own part on one bill: their side (only ever their own), their "Man svarbu" marks and arguments, and what
/// they may still do. The same empty answer for an active bill without a record.
/// </summary>
public sealed record MyBillRecord(
    string? Side,
    IReadOnlyList<Guid> Endorsed,
    int? EndorsementsLeft,
    IReadOnlyList<ReasonInfo> MyReasons,
    int? ReasonsLeft,
    bool HasPositionConsent)
{
    /// <summary>The person's own arguments they may edit now (design 8.2, owner 2026-11-17: until someone reacts).</summary>
    public IReadOnlyList<Guid> Editable { get; init; } = [];

    /// <summary>
    /// The moderator's statement beside each of the person's own hidden arguments in <see cref="MyReasons"/> (owner, 2026-11-17:
    /// the author sees their hidden argument in its place with it); only in this never-cached answer.
    /// </summary>
    public IReadOnlyDictionary<Guid, string> HiddenStatements { get; init; } = new Dictionary<Guid, string>();

    /// <summary>
    /// The person's own marks in <see cref="Endorsed"/> that do not count now (owner, 2026-11-18): given without a side, or on
    /// the other side's argument. They show pressed with a short note; only in this never-cached answer.
    /// </summary>
    public IReadOnlyList<Guid> Uncounted { get; init; } = [];

    /// <summary>The bill's proposals the person supports (design 8.33.2); only in this never-cached answer.</summary>
    public IReadOnlyList<Guid> SupportedProposals { get; init; } = [];

    /// <summary>
    /// The person has an argument published on some bill: they have seen their name stand beside it, so the form no longer says
    /// so (owner, 2026-12-28).
    /// </summary>
    public bool HasPublishedReason { get; init; }
}

/// <summary>
/// The numbers the forms need (design 8.2, 8.12.2): the default threshold, the minimum, and the per-person limits (0 = no
/// limit, the default). <paramref name="AiSummaries"/>: the summary job can make descriptions (design 8.13: a provider is
/// configured, official texts can be read and <c>Ai:SummariesPerDay</c> is not 0); while false nothing promises one.
/// </summary>
public sealed record AppealRulesInfo(int ThresholdDefault, int ThresholdMinimum, int TextMaxLength, int ReasonsPerPerson, int EndorsementsPerPerson, int DescriptionMaxLength, bool AiSummaries)
{
    /// <summary>The setting <c>Appeals:MinReasonWords</c>: fewer words make an argument too short (owner, 2026-11-17); 0 = off.</summary>
    public int MinReasonWords { get; init; }
}

/// <param name="ProposalIds">The proposals to the bill it is about (design 8.33.7), up to <see cref="ProposalMentionLimits.PerText"/>.</param>
/// <param name="MpSlugs">The MPs it mentions (design 8.36), by their profiles' addresses.</param>
/// <param name="ProfileIds">The members with a public profile it mentions; with the MPs up to <see cref="PersonMentionLimits.PerText"/>.</param>
public sealed record NewReason(string Side, string Text, IReadOnlyList<Guid> ProposalIds, IReadOnlyList<string> MpSlugs, IReadOnlyList<string> ProfileIds);

/// <summary>A new argument: <c>pending</c> when pre-screening flagged it for a moderator, otherwise <c>published</c>.</summary>
public sealed record ReasonCreated(Guid Id, string Status);

public sealed record NewReport(string TargetKind, Guid TargetId, string Ground, string? Text);

public sealed record QueueReport(Guid Id, string Ground, string? Text, DateTimeOffset CreatedAt);

/// <summary>
/// A bill's record in the moderators' queue (design 8.12.3): reported, flagged about its date, surging, held, or under its
/// threshold on the agenda with at least one participant.
/// </summary>
public sealed record QueueRecord(
    Guid Id,
    BillFacts Bill,
    string Description,
    string? DescriptionSource,
    int Threshold,
    IReadOnlyList<QueueReport> Reports,
    SurgeInfo? Surge,
    PlannedDate? Planned,
    IReadOnlyList<QueueFlag> DateFlags,
    bool UnderThresholdOnAgenda,
    bool Held,
    int Participants,
    string? DescriptionUrl,
    string Status = BillRecordStatuses.Open,
    string? PlainTitle = null);

/// <summary>
/// What a moderator's controls on the bill's page need (design 8.12.3): the state that decides which actions apply, and
/// the bill's waiting and published arguments with what the queue shows for each (decided 2026-11-14: arguments are
/// moderated on the bill's page too). <paramref name="Id"/> is null while the bill has no record; an action creates it.
/// <paramref name="DescriptionUrl"/> is the address the description form starts from, and
/// <paramref name="DescriptionReports"/> the open reports about the description as the queue shows them (decided by the
/// owner on 2026-11-14). <paramref name="CheckNote"/> and <paramref name="CheckFindings"/> are what the server's AI said of a
/// description due a check (design 8.13.3); <paramref name="BroadInterest"/> the bill's mark "Aktualus" (8.13.4). Holds no position and nothing about who reported.
/// </summary>
public sealed record ModerationBillState(
    Guid? Id, string BillNumber, string Status, string Description, string? DescriptionSource, int Threshold, string ThresholdSetBy, bool Held,
    PlannedDate? Planned, bool HasOpenItems, IReadOnlyList<QueueReason> Reasons, string? DescriptionUrl, IReadOnlyList<QueueReport> DescriptionReports,
    string? ClosedReason = null, string? PlainTitle = null, string? CheckNote = null, string? CheckFindings = null, BroadInterestInfo? BroadInterest = null);

/// <summary>
/// A participant's flag about the planned date (design 8.4), with the date they say is right when they gave one (owner,
/// 2026-11-17). Who flagged is not shown.
/// </summary>
public sealed record QueueFlag(Guid Id, string Kind, string Link, string? Note, DateTimeOffset CreatedAt, DateOnly? Date = null);

/// <summary>A flag as sent: the kind, the link to the source, an optional note and the optional right date.</summary>
public sealed record NewFlag(string Kind, string Link, string? Note, DateOnly? Date = null);

/// <summary>An argument for a moderator: flagged, reported, or not yet seen.</summary>
public sealed record QueueReason(
    Guid Id,
    Guid RecordId,
    BillFacts Bill,
    string Side,
    string Text,
    string? AuthorName,
    string Status,
    bool Seen,
    IReadOnlyList<string> Flags,
    IReadOnlyList<QueueReport> Reports,
    IReadOnlyList<ReasonInfo> MergeCandidates,
    DateTimeOffset CreatedAt,
    string RecordStatus = BillRecordStatuses.Open)
{
    /// <summary>How many comments go with it when it is merged (design 8.23.7: the confirmation says so).</summary>
    public int Comments { get; init; }

    /// <summary>The proposals it is about (design 8.33.7), those that can be shown.</summary>
    public IReadOnlyList<ProposalTitle> Proposals { get; init; } = [];

    /// <summary>The MPs it mentions (design 8.36).</summary>
    public IReadOnlyList<MpFacts> Mps { get; init; } = [];

    /// <summary>The members with a public profile it mentions (design 8.36), those who may be mentioned now.</summary>
    public IReadOnlyList<PublicProfileFacts> Members { get; init; } = [];
}

/// <summary>
/// The moderators' queue (design 8.12.3): bills' records that need a look, and arguments; at most a hundred of each, and how
/// many there are in all (owner, 2026-11-18: "Rodoma 100 iš N").
/// </summary>
public sealed record ModerationItems(IReadOnlyList<QueueRecord> Records, IReadOnlyList<QueueReason> Reasons)
{
    public int RecordsTotal { get; init; }

    public int ReasonsTotal { get; init; }
}

/// <summary>
/// A moderator writes or corrects a bill's description (design 8.12.3, 8.13); <c>FromDraft</c>: it started from an AI draft.
/// <c>DescriptionUrl</c>: the official text's address, which becomes the record's; empty or null clears it (decided by the
/// owner on 2026-11-14).
/// </summary>
public sealed record ModeratorDescription(
    string Description, string Statement, bool FromDraft, string? DescriptionUrl = null, string? PlainTitle = null, bool WrittenByAi = false);

/// <summary>
/// One action on a bill's description and readable title (design 8.13.1), public: <c>ChangedAt</c> is shared by what one action changed.
/// <c>OldText</c>/<c>NewText</c> mean something only when <c>TextChanged</c> (null new text: removed; null old: the first one);
/// <c>OldTitle</c>/<c>NewTitle</c> only when <c>TitleChanged</c> (null: none); <c>OldUrl</c>/<c>NewUrl</c>, the official text's
/// address, only when <c>UrlChanged</c> (null: none). <c>Confirmed</c>: a moderator confirmed an AI summary as it was. <c>Checked</c>: the
/// description was found accurate against newer text without a change (design 8.13.3), by a <c>person</c> or an <c>ai</c> agent; null otherwise.
/// <c>Statement</c>: the public statement (design 8.13), a moderator's or the summary job's AI's; null where none was given.
/// </summary>
public sealed record DescriptionRevision(
    DateTimeOffset ChangedAt, string? OldText, string? NewText, bool TextChanged, string? OldTitle, string? NewTitle, bool TitleChanged,
    string? OldUrl, string? NewUrl, bool UrlChanged, bool Confirmed, string? Statement, string? Checked = null);

/// <summary>A bill's readable title with the source of the description it is kept with (design 8.13.1).</summary>
public sealed record PlainTitleInfo(string Title, string Source);

/// <summary>
/// One write of a bill's description (design 7.2, "What each run brought"; 8.13): when, whether it was the first text, a changed
/// one or a removal (<c>ImportLogEntryKinds.Description*</c>), the description's source now (null once removed), never who.
/// </summary>
public sealed record DescriptionWrite(string BillNumber, DateTimeOffset At, string Change, string? Source);

/// <summary>
/// An AI draft (design 8.11.4): the description and, when the answer was valid, the readable title, the public statement
/// (8.13) and the address of the document it rests on (only for a document the reader read, never for pasted text).
/// </summary>
public sealed record DescriptionDraft(string Draft, string? PlainTitle, string? Statement, string? DescriptionUrl);

/// <summary>
/// The Appeals module (design 8). Every operation that acts for a person takes their account id; moderation operations
/// take the moderator. No operation returns another person's position.
/// </summary>
public interface IAppealsModule
{
    /// <summary>
    /// Who wrote the bill's latest shown arguments and comments in their own name and may be mentioned (design 8.36), the latest first,
    /// up to <see cref="PersonMentionLimits.OnBill"/>, without <paramref name="reader"/>. Public anyway beside those texts.
    /// </summary>
    Task<IReadOnlyList<PublicProfileFacts>> MentionableWritersAsync(string billNumber, Guid reader, CancellationToken cancellationToken);

    Task<AppealRulesInfo> RulesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Active bills (design 8.12.5) in the asked order, activity by default; or the closed records.
    /// </summary>
    Task<BillListPage> ListAsync(BillListQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// The bill as people take part on it, the same for everyone: its record, or the empty open state for an active bill
    /// without one. <c>bill.not-found</c> for an unknown bill, <c>record.not-found</c> for a finished bill nobody took
    /// part in (the page shows the bill only).
    /// </summary>
    Task<Result<BillRecordInfo>> GetAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>
    /// The record's description only (<see cref="RecordDescription"/>), for the link previews: found and not found as
    /// <see cref="GetAsync"/>, without counting the sides or reading the arguments.
    /// </summary>
    Task<Result<RecordDescription>> RecordDescriptionAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>
    /// One page of a side's published arguments (design 8.12.1, owner 2026-11-19), public and the same for everyone, in the
    /// page's order; <c>side.invalid</c> for another side, <c>record.not-found</c> for a bill without a shown record.
    /// </summary>
    Task<Result<ReasonPage>> ReasonsAsync(string billNumber, string side, string? cursor, int? limit, CancellationToken cancellationToken);

    /// <summary>One published argument of a shown record (a link to it); <c>reason.not-found</c> for any other, the same for all.</summary>
    Task<Result<ReasonOnBill>> ReasonAsync(Guid reasonId, CancellationToken cancellationToken);

    Task<Result<MyBillRecord>> MineAsync(string billNumber, Guid userId, CancellationToken cancellationToken);

    /// <summary>The description's and the readable title's edits (oldest first, one entry per action), public; no editor is named. Empty for a bill without a record.</summary>
    Task<Result<IReadOnlyList<DescriptionRevision>>> HistoryAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>
    /// The readable titles (design 8.13.1) of the given bills, by number, one query: only bills whose record is open or closed and has
    /// one, with the source of its description. For composing other modules' lists.
    /// </summary>
    Task<IReadOnlyDictionary<string, PlainTitleInfo>> PlainTitlesAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);

    /// <summary>
    /// The descriptions written, changed or removed from <paramref name="from"/> to before <paramref name="to"/>, oldest first, of
    /// records shown in public (open or closed), for the public log of what reached the site (design 7.2). Never who.
    /// </summary>
    Task<IReadOnlyList<DescriptionWrite>> DescriptionWritesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);

    /// <summary>
    /// Takes or changes the person's side. The value is true when the person had no side on the bill before (a first side,
    /// for which the host follows the bill, design 8.11.2), false when their side was kept or changed.
    /// </summary>
    Task<Result<bool>> TakePositionAsync(string billNumber, Guid userId, string side, CancellationToken cancellationToken);

    /// <summary>
    /// Withdraws the person's side (design 8.7, owner 2026-11-18: pressing the pressed button again). With
    /// <paramref name="side"/> only that side is withdrawn: a withdrawal of a side the person no longer has changes nothing.
    /// Their "Man svarbu" marks stay and stop counting.
    /// </summary>
    Task<Result<Unit>> ClearPositionAsync(string billNumber, Guid userId, string? side, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<ReasonInfo>>> FindSimilarAsync(string billNumber, NewReason request, CancellationToken cancellationToken);

    Task<Result<ReasonCreated>> WriteReasonAsync(string billNumber, Guid userId, NewReason request, CancellationToken cancellationToken);

    /// <summary>
    /// The author edits their argument's text and side while the record is open and nobody has reacted (design 8.2, owner
    /// 2026-11-17): <c>reason.reacted</c> after a "Man svarbu" or a comment; <c>reason.edit-author-only</c> for someone else's.
    /// The status after the edit: <c>pending</c> when pre-screening flagged the new text.
    /// </summary>
    Task<Result<ReasonCreated>> EditReasonAsync(Guid reasonId, Guid userId, NewReason request, CancellationToken cancellationToken);

    /// <summary>"Man svarbu" on an argument; the answer is the number of the bill the argument is on.</summary>
    Task<Result<string>> EndorseAsync(Guid reasonId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Takes back one's "Man svarbu"; the answer is the number of the bill the argument is on.</summary>
    Task<Result<string>> RemoveEndorsementAsync(Guid reasonId, Guid userId, CancellationToken cancellationToken);

    /// <summary>The author withdraws their own argument while the bill is open (design 8.2).</summary>
    Task<Result<Unit>> WithdrawReasonAsync(Guid reasonId, Guid userId, CancellationToken cancellationToken);

    /// <summary>The caller's own writing restriction that holds now, or <c>null</c> (design 8.3).</summary>
    Task<MyRestriction?> MyRestrictionAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<Unit>> ReportAsync(Guid userId, NewReport request, CancellationToken cancellationToken);

    /// <summary>"The date is wrong" or "this is being voted sooner", with a link (design 8.4); participants only.</summary>
    Task<Result<Unit>> FlagDateAsync(string billNumber, Guid userId, NewFlag request, CancellationToken cancellationToken);

    /// <summary>
    /// Each given bill's row as the lists show it (design 8.12.5): its public numbers and its readable title (8.13.1), read once
    /// for all of them; bills not in the catalogue are missing.
    /// </summary>
    Task<IReadOnlyDictionary<string, BillRecordState>> BillStatesAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);

    /// <summary>
    /// The numbers of the bills marked "Aktualus" (design 8.13.4), which the lists' filter keeps: described, open or
    /// closed, never a hidden record.
    /// </summary>
    Task<IReadOnlySet<string>> BroadInterestBillsAsync(CancellationToken cancellationToken);

    /// <summary>The tags (design 8.13.5) of those of the given bills whose page shows any, by number, one query. For composing other modules' lists.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> TagsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);

    /// <summary>
    /// The caller's own side on each given bill that has one, in one read (design 8.7, the front page): the person's own,
    /// never anyone else's. A bill whose record the moderators hid is left out, as its page shows no taking part.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> MySidesAsync(Guid userId, IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.26.2: every closed record (hidden ones are left out) with its closing vote and its frozen counts, the latest
    /// closed first. Aggregates only.
    /// </summary>
    Task<IReadOnlyList<ClosedRecordFacts>> ClosedRecordsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.26.4: the caller's own side on every closed record (hidden ones are left out), with the record's closing vote.
    /// The person's own, never anyone else's; read per request and never stored elsewhere.
    /// </summary>
    Task<IReadOnlyList<MyClosedSide>> MyClosedSidesAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.26.6: a short text that changes whenever the set of closed records changes (one closes, is hidden or
    /// restored), so a kept copy of the analytics is made again. No person in it.
    /// </summary>
    Task<string> ClosedRecordsVersionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// How the Seimas finished each of the given bills that it has (design 8.11.2, a member's followed bills): the same rule as
    /// taking part closing (a closed record, a final vote, a rejection the closing job has still to apply), read for all of
    /// them at once; a bill not finished, or not in the catalogue, is missing. Nothing about any person.
    /// </summary>
    Task<IReadOnlyDictionary<string, BillEnd>> BillEndsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);
}

/// <summary>
/// How the Seimas finished a bill (design 8.11.2): <paramref name="Reason"/> a <see cref="ClosingReasons"/> value (<c>vote</c>,
/// the final vote; <c>rejected</c>; <c>withdrawn</c>; <c>adopted</c>) on the Vilnius <paramref name="Day"/>.
/// </summary>
public sealed record BillEnd(string Reason, DateOnly Day);

/// <summary>
/// A moderator's close of a record (design 8.1 step 6): <paramref name="Reason"/> <c>rejected</c> or <c>withdrawn</c>, the day of
/// that decision (not in the future), the source on lrs.lt and the statement.
/// </summary>
public sealed record RecordClosure(string Reason, DateOnly DecidedOn, string SourceUrl, string Statement);

/// <summary>
/// A closed record as the analytics page compares it (design 8.26.2): the vote that closed it, its frozen counts and its readable
/// title (design 8.13.1), null without one.
/// </summary>
public sealed record ClosedRecordFacts(string BillNumber, long ClosingVoteId, DateTimeOffset ClosedAt, SideCounts Counts, string? PlainTitle = null);

/// <summary>The caller's own side (<c>for</c> or <c>against</c>) on a closed record, and the vote that closed it (design 8.26.4).</summary>
public sealed record MyClosedSide(string BillNumber, long ClosingVoteId, string Side);

/// <summary>Moderation after the fact (design 8.12.3). Every action is audited; an argument's author is told why.</summary>
public interface IAppealsModeration
{
    /// <summary>
    /// The queue (design 8.3): the bills' records (<paramref name="records"/>) and the arguments (<paramref name="reasons"/>),
    /// each at most a hundred with its total; a list not asked for is empty with a total of 0, so each tab reads only its own.
    /// </summary>
    Task<ModerationItems> QueueAsync(bool records, bool reasons, CancellationToken cancellationToken);

    /// <summary>
    /// "Projektai be aprašymo" (design 8.3, owner 2026-11-25): bills without a description that members asked a description for ("Prašau aprašymo", 8.13.2, open or finished bills alike) or, while active,
    /// that at least one participant, published argument or follower pays attention to; the most asks first, then the most
    /// attention (<c>UndescribedRules</c>); at most a hundred, with the total. Only numbers the bill's page shows; nothing
    /// about who.
    /// </summary>
    Task<UndescribedBills> UndescribedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// "Tikrintini aprašymai" (design 8.13.3): bills whose description was made or last checked before their Svarstymas or
    /// before their adopted law was published, the longest waiting first; then the AI texts nobody has read, those people want
    /// most first; at most a hundred, with the total.
    /// </summary>
    Task<DescriptionChecks> DescriptionChecksAsync(CancellationToken cancellationToken);

    /// <summary>
    /// How many items the queue's two lists, "Be aprašymo", the hidden records and arguments and the restrictions hold
    /// (design 8.3): each by its own query, with the same filter as its list, without reading the lists.
    /// </summary>
    Task<AppealsModerationCounts> CountsAsync(CancellationToken cancellationToken);

    /// <summary>"Palikti": keeps a reported or flagged record as it is; its open reports and date flags close.</summary>
    Task<Result<Unit>> KeepRecordAsync(Guid recordId, string? statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>Hides a bill's record: taking part on the bill closes; sides and arguments are kept unseen (design 8.12.3).</summary>
    Task<Result<Unit>> HideRecordAsync(Guid recordId, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// Closes an open record because the Seimas rejected the bill or its initiators withdrew it (design 8.1 step 6, owner
    /// 2026-11-19): under the bill's lock, the counts frozen, the reason, the day and the lrs.lt source kept and shown; audited
    /// <c>record.closed</c>. Followers hear of it through the follow emails. <c>moderation.wrong-state</c> on a record that is not
    /// open or whose bill's final vote is recorded.
    /// </summary>
    Task<Result<Unit>> CloseRecordAsync(Guid recordId, RecordClosure closure, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// Undoes a moderator's close (design 8.1 step 6): the record is open again with its live counts; never one closed by a
    /// vote (<c>moderation.wrong-state</c>). Audited <c>record.reopened</c>; nobody is told.
    /// </summary>
    Task<Result<Unit>> ReopenRecordAsync(Guid recordId, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// Writes or corrects the description of an active bill (design 8.12.3, 8.13), creating the bill's record if needed:
    /// shown at once, recorded in the public history, audited with the required statement.
    /// </summary>
    Task<Result<Unit>> WriteDescriptionAsync(string billNumber, ModeratorDescription request, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// Confirms an AI summary nobody has read (design 8.13): the text stays and its label becomes "Sukurta DI · taisė
    /// žmonės" (<c>ai-draft</c>). Audited with the optional note; open reports on the description close.
    /// </summary>
    Task<Result<Unit>> ConfirmDescriptionAsync(string billNumber, string? note, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the bill's description checked against the Seimas's newer text with nothing wrong (design 8.13.3, "Patikrinta,
    /// netikslumų nėra"): text, title, source and day stay; the check and its required statement (which text was compared) go
    /// into the public history, marked when <paramref name="writtenByAi"/>. Open or closed records with a description; audited
    /// <c>moderation.record.check</c>; answers no report.
    /// </summary>
    Task<Result<Unit>> CheckDescriptionAsync(string billNumber, string statement, bool writtenByAi, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the bill "Aktualus" or takes the mark off (design 8.13.4), on an open or closed record with a
    /// description. The statement of a mark is the reason its page shows; of a removal, for staff. The AI does not judge the bill
    /// again. Audited <c>moderation.record.interest</c> or <c>moderation.record.uninterest</c>; answers no report.
    /// </summary>
    Task<Result<Unit>> SetBroadInterestAsync(string billNumber, bool marked, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the bill's description, whatever made it (design 8.13), with a required statement: the bill then says it has
    /// none, the removal is in the public history, and the summary job never writes a description on the bill again.
    /// </summary>
    Task<Result<Unit>> RemoveDescriptionAsync(string billNumber, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>The state a moderator's controls on the bill's page need; <c>bill.not-found</c> for an unknown bill.</summary>
    Task<Result<ModerationBillState>> BillStateAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>
    /// The bill's record for a moderator's action on it (design 8.12.1: an action creates it): found or created on an
    /// active bill. Creating it alone shows nothing new and is not an action.
    /// </summary>
    Task<Result<Guid>> EnsureRecordAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>Hidden records and reasons, newest hide first, with who hid them, when and why (design 8.3).</summary>
    Task<HiddenItems> HiddenAsync(CancellationToken cancellationToken);

    /// <summary>Brings a hidden record back as it was (design 8.12.3): open, or closed if it had closed.</summary>
    Task<Result<Unit>> RestoreRecordAsync(Guid recordId, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>Brings a hidden reason back as published, while its bill is open; its marks are gone (design 8.3).</summary>
    Task<Result<Unit>> RestoreReasonAsync(Guid reasonId, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>Sets the bill's own threshold with a public statement (design 8.12.2); it stays until a moderator changes it.</summary>
    Task<Result<Unit>> SetThresholdAsync(Guid recordId, int threshold, string statement, StaffActor moderator, CancellationToken cancellationToken);

    Task<Result<Unit>> PublishReasonAsync(Guid reasonId, string? statement, StaffActor moderator, CancellationToken cancellationToken);

    Task<Result<Unit>> HideReasonAsync(Guid reasonId, string statement, StaffActor moderator, CancellationToken cancellationToken);

    Task<Result<Unit>> MergeReasonAsync(Guid reasonId, Guid intoReasonId, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>Holds sending for the bill (design 8.4): it enters no summary until released.</summary>
    Task<Result<Unit>> HoldAsync(Guid recordId, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>Releases a held bill: summaries take it again by their rules.</summary>
    Task<Result<Unit>> ReleaseAsync(Guid recordId, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>Corrects the planned date or stage of the bill (design 8.4); closes its open date flags.</summary>
    Task<Result<Unit>> SetPlannedAsync(Guid recordId, DateOnly date, string? stage, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// What a moderator sees before restricting the author of an argument (design 8.3): the display name, their arguments,
    /// earlier moderation actions on them and earlier restrictions. Never the address, a side or a mark.
    /// </summary>
    Task<Result<AuthorView>> AuthorOfReasonAsync(Guid reasonId, CancellationToken cancellationToken);

    /// <summary>
    /// Restricts the author of the argument from writing until a day (inclusive) or, with <paramref name="until"/> null,
    /// until lifted; audited and emailed with the moderators' <paramref name="contact"/> address. Returns the restriction id.
    /// </summary>
    Task<Result<Guid>> RestrictAuthorOfReasonAsync(Guid reasonId, DateOnly? until, string statement, StaffActor moderator, string? contact, CancellationToken cancellationToken);

    /// <summary>Restrictions that hold now, for the moderators' screen.</summary>
    Task<IReadOnlyList<RestrictionInfo>> RestrictionsAsync(CancellationToken cancellationToken);

    /// <summary>Lifts a restriction early (a moderator or an administrator); audited and emailed.</summary>
    Task<Result<Unit>> LiftRestrictionAsync(Guid restrictionId, string statement, StaffActor moderator, string? contact, CancellationToken cancellationToken);

    /// <summary>Whether an AI draft of a description can be asked for: a provider is configured (design 8.11.4).</summary>
    bool DraftAvailable { get; }

    /// <summary>Whether a reader of the bills' official documents exists, so a draft may be asked for without pasted text (design 8.11.4).</summary>
    bool ReadsOfficialTexts { get; }

    /// <summary>
    /// An AI draft of a neutral description from the pasted official text, or, with an empty one where a reader exists,
    /// from the bill's documents as read (design 8.11.4; <c>draft.source-unavailable</c> when none could be read):
    /// <c>draft.not-configured</c> without a provider; an answer not in the fixed form is <c>draft.failed</c>, one saying
    /// the source is not enough has no title.
    /// Audited (who, which bill, when; not the text), at most 20 an hour per moderator.
    /// </summary>
    Task<Result<DescriptionDraft>> DraftDescriptionAsync(string billNumber, string sourceText, StaffActor moderator, CancellationToken cancellationToken);
}

/// <summary>
/// A hidden record for the moderators' list (design 8.12.3). <paramref name="RestoresAs"/> is the status "Atkurti" gives it.
/// </summary>
public sealed record HiddenRecord(
    Guid Id, BillFacts Bill, string Description, DateTimeOffset? HiddenAt, string? HiddenBy, string? Statement, string RestoresAs);

/// <summary>A hidden reason for the moderators' list; it can be restored only while its bill's record is open.</summary>
public sealed record HiddenReason(
    Guid Id, BillFacts Bill, string Side, string Text, string? AuthorName, DateTimeOffset? HiddenAt, string? HiddenBy, string? Statement, bool Restorable);

/// <summary>Hidden records and arguments, each list at most two hundred, newest hide first, with how many there are in all.</summary>
public sealed record HiddenItems(IReadOnlyList<HiddenRecord> Records, IReadOnlyList<HiddenReason> Reasons)
{
    public int RecordsTotal { get; init; }

    public int ReasonsTotal { get; init; }
}

/// <summary>
/// A bill on the moderators' list "Projektai be aprašymo" (design 8.3): a bill without a description, and the numbers its page
/// shows: members' asks for a description (8.13.2), participants, published arguments and followers.
/// <paramref name="Finished"/>: the Seimas has finished the bill (its record closed, or no record and the bill not active).
/// </summary>
public sealed record UndescribedBill(
    BillFacts Bill, int Participants, int Arguments, int Followers, PlannedDate? Planned, int Asks = 0, bool Finished = false);

/// <summary>
/// "Prašau aprašymo" on one bill (design 8.13.2): how many members asked for its description, whether the caller did (null
/// for a visitor), and whether asking is possible now (the bill shows no description and its record is not hidden).
/// </summary>
public sealed record DescriptionAskState(int Asks, bool? Asked, bool Open);

/// <summary>
/// Members' asks for a bill's description (design 8.13.2, owner 2026-11-27): any bill that shows none, open or finished; once
/// per member per bill; only the count is public, never who asked.
/// </summary>
public interface IDescriptionAsks
{
    /// <summary>The count, the caller's own ask (with <paramref name="userId"/>) and whether asking is open; <c>bill.not-found</c>.</summary>
    Task<Result<DescriptionAskState>> StateAsync(string billNumber, Guid? userId, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for the bill's description; asking again changes nothing. <c>bill.not-found</c>; <c>description-ask.not-wanted</c>
    /// when the bill shows a description or its record is hidden.
    /// </summary>
    Task<Result<Unit>> AskAsync(string billNumber, Guid userId, CancellationToken cancellationToken);

    /// <summary>Takes the caller's ask back; without one, nothing changes.</summary>
    Task<Result<Unit>> WithdrawAsync(string billNumber, Guid userId, CancellationToken cancellationToken);
}

/// <summary>"Projektai be aprašymo" (design 8.3): at most a hundred bills in the list's order, and how many there are in all.</summary>
public sealed record UndescribedBills(IReadOnlyList<UndescribedBill> Bills, int Total);

/// <summary>
/// A bill on "Tikrintini aprašymai" (design 8.13.3): the bill, its readable title and the description's source, when its text
/// was made (<c>DescribedAt</c>) and last checked, why it is listed (<c>DescriptionCheckpoints</c>) and since when, the act for a
/// check after publication ("{kind} Nr. {number}", its address in TAR), whether the Seimas finished the bill, and for an AI text
/// nobody has read (<c>unread</c>, without a since) the numbers it is ordered by. <c>Note</c> is what the server's AI said of it
/// (<c>DescriptionCheckNotes</c>), with what it found.
/// </summary>
public sealed record DescriptionCheck(
    BillFacts Bill, string? PlainTitle, string DescriptionSource, DateTimeOffset? DescribedAt, DateTimeOffset? CheckedAt, string Checkpoint,
    DateTimeOffset? Since, string? ActKind, string? ActNumber, string? ActUrl, bool Finished, UnreadDescription? Unread = null,
    string? Note = null, string? Findings = null);

/// <summary>
/// What the AI texts nobody has read are ordered by on "Tikrintini aprašymai" (design 8.13.3): the numbers the bill's page
/// shows, as on "Projektai be aprašymo", and its planned date.
/// </summary>
public sealed record UnreadDescription(int Asks, int Participants, int Arguments, int Followers, PlannedDate? Planned);

/// <summary>"Tikrintini aprašymai": at most a hundred rows in the list's order, with how many there are in all.</summary>
public sealed record DescriptionChecks(IReadOnlyList<DescriptionCheck> Bills, int Total);

/// <summary>
/// How many items this module's moderators' lists hold (design 8.3, the tabs' counts): each counted by its own query with the
/// same filter as its list, numbers only. <paramref name="Records"/> and <paramref name="Reasons"/> are the queue's;
/// <paramref name="HiddenRecords"/> and <paramref name="HiddenReasons"/> are in "Paslėpti"; <paramref name="Restrictions"/>
/// are the restrictions that hold now.
/// </summary>
public sealed record AppealsModerationCounts(int Records, int Reasons, int Undescribed, int HiddenRecords, int HiddenReasons, int Restrictions, int DescriptionChecks = 0);

/// <summary>The caller's own writing restriction (design 8.3): its last day (null = until lifted) and the statement.</summary>
public sealed record MyRestriction(DateOnly? Until, string Statement);

/// <summary>An argument as a moderator sees it on the author's screen; its side is the argument's, public anyway.</summary>
public sealed record AuthorReason(Guid Id, string BillNumber, string Side, string Text, string Status, DateTimeOffset CreatedAt);

/// <summary>An earlier moderation action on the person's arguments or restrictions.</summary>
public sealed record ModerationEntry(string TargetKind, string Action, string? Statement, DateTimeOffset At);

/// <summary>A writing restriction for the moderators' screens; <c>Holds</c> is whether it applies now.</summary>
public sealed record RestrictionInfo(Guid Id, string? DisplayName, DateOnly? Until, string Statement, DateTimeOffset SetAt, bool Holds, DateTimeOffset? LiftedAt, string? LiftStatement);

/// <summary>The author's screen for a moderator (design 8.3). No address, no side, no mark.</summary>
public sealed record AuthorView(
    string? DisplayName,
    IReadOnlyList<AuthorReason> Reasons,
    IReadOnlyList<ModerationEntry> Actions,
    IReadOnlyList<RestrictionInfo> Restrictions);

/// <summary>
/// What one run of the summary job did (design 8.13). <paramref name="Status"/>: <c>off</c> (<c>Ai:SummariesPerDay</c> is
/// 0), <c>no-reader</c> (no official text can be read), <c>no-provider</c> (no AI provider configured), <c>done</c>.
/// </summary>
public sealed record SummaryRun(string Status, int Asked, int Made);

/// <summary>
/// The summary job (design 8.13), run by the worker: AI summaries for the bills on "Projektai be aprašymo", then for the other
/// active bills without a description, from their official text, shown at once with "Sukurta DI · žmonių neperžiūrėta".
/// </summary>
public interface IDescriptionSummaries
{
    Task<SummaryRun> RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// What one run of the check job did (design 8.13.3). <paramref name="Status"/>: <c>off</c> (<c>Ai:DescriptionChecksPerDay</c>
/// is 0), <c>no-reader</c> (none of the newest texts can be read), <c>no-provider</c>, <c>done</c>; then how many descriptions
/// the provider was asked about, and of them found accurate, corrected, or shown to moderators as looking wrong.
/// </summary>
public sealed record DescriptionCheckRunResult(string Status, int Asked = 0, int Accurate = 0, int Corrected = 0, int Found = 0);

/// <summary>
/// The check job (design 8.13.3; owner, 2026-12-22), run by the worker: descriptions that may be out of date are compared
/// with the bill's newest text or the published act. Accurate ones are marked checked, an AI text's wrong places corrected,
/// and what looks wrong in a text a person wrote is shown to moderators.
/// </summary>
public interface IDescriptionCheckRun
{
    Task<DescriptionCheckRunResult> RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// What one run did (design 8.13.4). <paramref name="Status"/>: <c>off</c> (<c>Ai:BroadInterestPerDay</c> is 0),
/// <c>no-provider</c>, <c>done</c>; then how many bills the provider was asked about, how many got an answer, and how many of
/// those are marked "Aktualus".
/// </summary>
public sealed record BroadInterestRunResult(string Status, int Asked = 0, int Judged = 0, int Marked = 0);

/// <summary>
/// "Aktualus" (design 8.13.4), run by the worker after the summary job: the AI judges from the bills' descriptions
/// which many people are likely to care about; a moderator can decide otherwise.
/// </summary>
public interface IBroadInterestRun
{
    Task<BroadInterestRunResult> RunAsync(CancellationToken cancellationToken);
}

/// <summary>What one run did (design 8.13.5). <paramref name="Status"/>: <c>off</c> (<c>Ai:TagsPerDay</c> is 0), <c>no-provider</c>, <c>done</c>; then how many bills the provider was asked about and how many were tagged.</summary>
public sealed record TagRunResult(string Status, int Asked = 0, int Tagged = 0);

/// <summary>The bills' tags (design 8.13.5), run by the worker after the summary job: the AI says what each described bill is about; a moderator can change it.</summary>
public interface ITagRun
{
    Task<TagRunResult> RunAsync(CancellationToken cancellationToken);
}

/// <summary>A tag and how many bills shown on the site have it.</summary>
public sealed record TagCount(string Tag, int Bills);

/// <summary>The moderators' work on the tags (design 8.13.5).</summary>
public interface ITagModeration
{
    /// <summary>A bill's tags; null for a bill that cannot have any: unknown, hidden or without a description.</summary>
    Task<IReadOnlyList<string>?> OfAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>The tags in use, by name.</summary>
    Task<IReadOnlyList<TagCount>> AllAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Renames a tag on every bill; to one in use it merges the two, to nothing it takes the tag off. The AI naming the old one again gives what it
    /// became. Returns on how many bills it changed; <c>tag.unknown</c>, or a validation error on <c>to</c>. Audited.
    /// </summary>
    Task<Result<int>> RenameAsync(string tag, string? to, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// Gives a bill with a description the typed tags in place of its own, separated by commas; none takes them off. The AI does not tag the bill after.
    /// Audited.
    /// </summary>
    Task<Result<Unit>> SetAsync(string billNumber, string tags, StaffActor moderator, CancellationToken cancellationToken);
}

/// <summary>Scheduled work of the Appeals module, run by the worker.</summary>
public interface IAppealsMaintenance
{
    /// <summary>
    /// Writes the daily aggregate of every bill's open or closed record for one Vilnius day: today's rows on every run, a
    /// finished day's once, by the first run after it ended. Returns how many rows were written.
    /// </summary>
    Task<int> AggregateDayAsync(DateOnly day, CancellationToken cancellationToken);

    /// <summary>Closes open records on a final vote or explicit rejection, freezes the counts, and returns how many closed.</summary>
    Task<int> CloseFinishedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Counts the confirmed persons on every record not closed and on their proposals (design 6.6), once a night. While fewer than
    /// <c>Identity:GroupMinimum</c> people wait to be counted, or left since the last count, those people change nothing yet. Returns
    /// how many numbers changed.
    /// </summary>
    Task<int> CountConfirmedAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Who wrote an item the moderators see (design 8.3), for the administrators' full lock of that person's account. The answer is the
/// account's id for the host to hand to Identity; it goes to no browser. Only the kinds the writing restriction is reached from:
/// <c>reason</c> (an argument), <c>comment</c> and <c>statement</c> (an organisation's, by the person who wrote it). An MP's
/// response is not among them: the restriction does not reach it, so neither does the lock.
/// </summary>
public interface IAuthorLookup
{
    /// <summary><c>reason.not-found</c>, <c>comment.not-found</c> or <c>statement.not-found</c> when the item or its author's account is gone.</summary>
    Task<Result<Guid>> AuthorOfAsync(string kind, Guid id, CancellationToken cancellationToken);
}

/// <summary>
/// The search of bills (design 8.12.5): one for every list of bills (the bill list, the votes, the statistics). It reads this
/// module's copy of the bill catalogue (<c>appeals.bill_card</c>): the number, the official title and the readable title.
/// </summary>
public interface IBillCards
{
    /// <summary>
    /// Makes the copy match the Parliament module's catalogue: a card for every bill, the official title current. Called after
    /// an import that changed something, after an agenda entry is saved, when the worker starts, and by whatever else adds bills
    /// (the tests' seeding); the search never calls it. The readable titles are never touched here.
    /// </summary>
    Task RefreshAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The numbers of the bills that match: every word of the query found in the number, the official title or the readable
    /// title, by stem or as part of a word with case and Lithuanian letters ignored, and every "#tag" among the bill's tags (design 8.13.5); words after the first
    /// <see cref="SearchText.MaxWords"/> are ignored. Null when the query has no words: no filter. Reads only; writes nothing.
    /// </summary>
    Task<IReadOnlyCollection<string>?> SearchAsync(string? query, CancellationToken cancellationToken);
}
