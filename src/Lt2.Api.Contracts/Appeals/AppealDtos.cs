namespace Lt2.Api.Contracts.Appeals;

// Design 8.8, 8.12. Codes are lower-case English words: side for | against; status open | closed | rejected (taking part
// closed by the moderators); reason status pending | published | hidden | merged; threshold set by default | moderator;
// description source moderator | ai-draft | ai (made by the summary job, read by nobody; design 8.13).
// Every active bill is open: the answers for one nobody has taken part on are the empty open state (no id, zero counts).
// No response carries another person's position or tells who took part first: the only side of a person any answer holds
// is the caller's own, in MyBillRecordResponse.

/// <summary>The limits of taking part, the same numbers the server enforces (design 8.2, <c>AGENTS.md</c>).</summary>
public static class AppealLimits
{
    public const int DescriptionMaxLength = 3000;

    /// <summary>The longest readable title a bill's record may carry (<c>bill_record.plain_title</c>, design 8.13.1); not a setting.</summary>
    public const int PlainTitleMaxLength = 90;

    public const int StatementMaxLength = 1000;
    public const int ReportTextMaxLength = 1000;

    /// <summary>
    /// What a report on the bills' route may be about: a bill's description (<c>record</c>), an argument, an organisation or an
    /// organisation's statement (design 8.14.14), or an MP's response (design 8.5.5), or a comment (design 8.23.8). A profile is
    /// reported through its own route.
    /// </summary>
    public static readonly IReadOnlyList<string> ReportTargets =
    [
        Lt2.Vocabulary.ReportTargets.Record, Lt2.Vocabulary.ReportTargets.Reason, Lt2.Vocabulary.ReportTargets.Organisation, Lt2.Vocabulary.ReportTargets.Statement,
        Lt2.Vocabulary.ReportTargets.Response, Lt2.Vocabulary.ReportTargets.Comment,
    ];

    /// <summary>The longest official text's address a description may carry (<c>record.description_url</c>, design 8.13).</summary>
    public const int DescriptionUrlMaxLength = 500;

    /// <summary>The pasted official text for an AI draft (design 8.11.4): never cut, so the form says the length instead.</summary>
    public const int DraftSourceMaxLength = 20_000;

    /// <summary>A date flag's link to its source and its note (design 8.4).</summary>
    public const int FlagLinkMaxLength = 500;

    public const int FlagNoteMaxLength = 1000;
}

/// <summary>
/// The official text's address a moderator may record with a description (design 8.13, decided by the owner on
/// 2026-11-14): empty, or an <c>https</c> address whose host is <c>lrs.lt</c> or under it (<c>e-seimas.lrs.lt</c>,
/// <c>www.lrs.lt</c>), with no user name or password, at most 500 characters. One rule for the form and the server.
/// </summary>
public static class OfficialTextAddress
{
    private const string Host = "lrs.lt";

    /// <summary>What is stored: the trimmed address, or null for an empty field (which clears the address).</summary>
    public static string? Normalise(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool IsAcceptable(string? value)
    {
        var address = Normalise(value);
        if (address is null)
        {
            return true;
        }

        if (address.Length > AppealLimits.DescriptionUrlMaxLength || address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == '\\'))
        {
            return false;
        }

        const string Prefix = "https://";
        if (!address.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // No user name or password, not even an empty one: no "@" before the path.
        var authority = address[Prefix.Length..];
        var end = authority.IndexOfAny(['/', '?', '#']);
        if ((end < 0 ? authority : authority[..end]).Contains('@', StringComparison.Ordinal))
        {
            return false;
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0)
        {
            return false;
        }

        // The host itself or a name under it; "evil-lrs.lt" and "lrs.lt.evil.example" are other hosts.
        var host = uri.IdnHost;
        return host.Equals(Host, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + Host, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Both sides, always together, each with the count for accounts older than 30 days (design 6.6).</summary>
public sealed record SideCountsResponse(int For, int ForOlderThan30Days, int Against, int AgainstOlderThan30Days)
{
    /// <summary>How many of the side confirmed their identity (design 6.2, 6.6), as of the last night's count; null when too few to say.</summary>
    public int? ForConfirmed { get; init; }

    public int? AgainstConfirmed { get; init; }
}

/// <summary>The bill's public threshold and the progress towards it (design 8.12.2).</summary>
/// <param name="SetBy"><c>default</c> (the same for all bills) or <c>moderator</c> (this bill's own, with <c>Note</c>).</param>
public sealed record ThresholdResponse(int Value, string SetBy, string? Note, int Participants, bool Reached, bool EnteredSummaries);

/// <summary>A bill as a row or a heading names it: its number, the official title and, when its record has one, the readable title (design 8.13.1).</summary>
public sealed record BillRefResponse(string Number, string Title, string? PlainTitle = null);

/// <summary>
/// A proposal an argument or a comment is about (design 8.33.7), as the line under the text shows it: a link by its short title,
/// and who made it, the MPs' <paramref name="Authors"/> in the source's order or the <paramref name="Institution"/>.
/// </summary>
public sealed record NamedProposalResponse(Guid Id, string Title, IReadOnlyList<string> Authors, string? Institution);

/// <summary>An MP an argument or a comment mentions (design 8.36), as the line under the text shows them: a link to the profile.</summary>
public sealed record MentionedMpResponse(string Slug, string Name);

/// <summary>A member with a public profile whom an argument or a comment mentions (design 8.36): a link to their page.</summary>
public sealed record MentionedMemberResponse(string ProfileId, string Name);

/// <summary>
/// An argument. <c>AuthorProfileId</c> is the public profile id of an author who switched "Viešas profilis" on (design 8.25.4):
/// the name links to <c>/nariai/{id}</c>; null for everyone else.
/// </summary>
public sealed record ReasonResponse(Guid Id, string Side, string Text, string? AuthorName, int Endorsements, string Status, DateTimeOffset CreatedAt, string? AuthorProfileId = null)
{
    /// <summary>The code of what it says now, once it was edited in public (design 8.35.4): a page tells by it which text stood on the screen.</summary>
    public Guid? Revision { get; init; }

    /// <summary>How many comments the argument shows ("Komentarai (n)", design 8.23.6, 8.23.14); never counted anywhere else.</summary>
    public int Comments { get; init; }

    /// <summary>The name is the one the author confirmed (design 6.2, "Confirmed name"): shown with its mark.</summary>
    public bool NameConfirmed { get; init; }

    /// <summary>The proposals to the bill it is about (design 8.33.7), those its author named that can be shown.</summary>
    public IReadOnlyList<NamedProposalResponse> Proposals { get; init; } = [];

    /// <summary>The MPs it mentions (design 8.36).</summary>
    public IReadOnlyList<MentionedMpResponse> Mps { get; init; } = [];

    /// <summary>The members with a public profile it mentions (design 8.36).</summary>
    public IReadOnlyList<MentionedMemberResponse> Members { get; init; } = [];
}

/// <summary>The card beside a public profile's name (design 8.25.4): once per person in a bill's answer; no follower number.</summary>
public sealed record AuthorCardResponse(string ProfileId, string Name, string? About);

/// <summary>How many published arguments each side has (design 8.12.1): what a side's "Rodoma 2 iš 15" counts.</summary>
public sealed record ReasonTotalsResponse(int For, int Against)
{
    public int Of(string side) => side == Sides.For ? For : Against;
}

/// <summary>
/// One page of a side's published arguments (design 8.12.1, owner 2026-11-19), in the page's order: the counted "Man svarbu"
/// marks, most first, then the oldest first. <c>Total</c> is the side's count, <c>NextCursor</c> where the next page starts
/// (null after the last), <c>Cards</c> the public profiles among this page's names (design 8.25.4).
/// </summary>
public sealed record ReasonPageResponse(string Side, IReadOnlyList<ReasonResponse> Items, int Total, string? NextCursor, IReadOnlyList<AuthorCardResponse>? Cards = null);

/// <summary>One published argument and its bill (a link to it, <c>?argumentas=</c>, design 8.12.1), with its author's card.</summary>
public sealed record ReasonOnBillResponse(string BillNumber, ReasonResponse Reason, IReadOnlyList<AuthorCardResponse>? Cards = null);

/// <summary>
/// The arguments' pages (design 8.12.1, owner 2026-11-19): the bill's answer carries each side's first <see cref="First"/>, and
/// <c>GET …/record/reasons?side=&amp;cursor=&amp;limit=</c> the rest, <see cref="Step"/> at a time on the page. A value the
/// API would not take falls back to the nearest one allowed, never to an error.
/// </summary>
public static class ReasonLimits
{
    /// <summary>Each side's arguments shown first.</summary>
    public const int First = 2;

    /// <summary>The arguments "Rodyti daugiau argumentų" adds under a side (owner, 2026-11-19: a list of texts, 20 a press).</summary>
    public const int Step = ListPaging.TextStep;

    /// <summary>The most one answer holds.</summary>
    public const int Max = 100;

    /// <summary>
    /// The page's address parameters (owner, 2026-11-19): how many of a side's arguments the page shows, so it grows without
    /// script (<c>?argumentai-uz=22</c>); the other side's, the responses' and the comments' parameters stay as they were.
    /// </summary>
    public static string Parameter(string side) => side == Sides.For ? ForParameter : AgainstParameter;

    public const string ForParameter = "argumentai-uz";

    public const string AgainstParameter = "argumentai-pries";
}

/// <summary>
/// A bill as people take part on it (design 8.12.1). <c>Id</c> is the bill's record, null while it has none (nobody took
/// part and no moderator acted). <c>Description</c> is empty while there is none. A hidden record (<c>rejected</c>) carries
/// only the moderators' <c>HiddenStatement</c>. <c>DescriptionUrl</c> is the official text the description was made from,
/// when known, and <c>DescriptionAt</c> when its text was made or last changed (design 8.13). <c>Reasons</c> holds each
/// side's first <see cref="ReasonLimits.First"/> arguments only, <c>ReasonTotals</c> how many each side has (owner,
/// 2026-11-19); the rest comes a page at a time (<see cref="IAppealsApi.GetReasonsAsync"/>). On a closed record
/// <c>ClosedReason</c> says why (design 8.1 step 6): <c>vote</c>, the final vote <c>ClosingVoteId</c>; <c>rejected</c> or
/// <c>withdrawn</c>, a moderator recorded that the Seimas rejected the bill or its initiators withdrew it on <c>ClosedDecidedOn</c>,
/// as <c>ClosedSourceUrl</c> on lrs.lt says. <c>DescriptionReported</c> is true while a report about the description is open
/// (design 8.13.1, "Off the site": the link preview then carries neither the description nor the readable title); it says
/// nothing of the report or who made it. <c>DescriptionCheckedAt</c> is when the description was last found accurate against
/// the Seimas's newer text without a change (design 8.13.3). <c>BroadInterest</c> is the mark "Aktualus" (8.13.4).
/// </summary>
public sealed record BillRecordResponse(
    Guid? Id,
    BillRefResponse Bill,
    string Status,
    string Description,
    string? DescriptionSource,
    SideCountsResponse Counts,
    ThresholdResponse Threshold,
    IReadOnlyList<ReasonResponse> Reasons,
    SurgeResponse? Surge = null,
    long? ClosingVoteId = null,
    DateTimeOffset? ClosedAt = null,
    PlannedDateResponse? Planned = null,
    string? HiddenStatement = null,
    string? DescriptionUrl = null,
    DateTimeOffset? DescriptionAt = null,
    IReadOnlyList<AuthorCardResponse>? Cards = null,
    ReasonTotalsResponse? ReasonTotals = null,
    string? ClosedReason = null,
    DateOnly? ClosedDecidedOn = null,
    string? ClosedSourceUrl = null,
    string? PlainTitle = null,
    bool DescriptionReported = false,
    DateTimeOffset? DescriptionCheckedAt = null,
    BroadInterestResponse? BroadInterest = null)
{
    /// <summary>
    /// Whether <c>DescriptionUrl</c> is the bill's explanatory note, as the server read it (design 8.13): the page then names the
    /// link "Aiškinamasis raštas". False also when the site does not know what the document is.
    /// </summary>
    public bool DescriptionFromNote { get; init; }

    /// <summary>
    /// Whether the description, made from the bill's text at <c>DescriptionUrl</c>, was compared with a newer one since (design 8.13): the page
    /// then leaves out the link to an earlier version of the bill. False for one made from any other document.
    /// </summary>
    public bool DescriptionCompared { get; init; }

    /// <summary>What the bill is about (design 8.13.5), from the broad subject to the narrow one, without "#"; empty while it has none.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}

/// <summary>
/// The bill is marked "Aktualus" (design 8.13.4): many people are likely to care about it. <c>Reason</c> says why, in
/// one sentence; <c>By</c> who judged so (<c>ai</c>, from the description, or <c>moderator</c>). Null on a bill not marked.
/// </summary>
public sealed record BroadInterestResponse(string Reason, string By);

/// <summary>
/// What a bill's link previews take from its record (design 8.13.1, "Off the site"; <c>GET /bills/{number}/record/description</c>):
/// the same <c>Status</c>, <c>Description</c>, <c>DescriptionSource</c>, <c>PlainTitle</c> and <c>DescriptionReported</c> as
/// <see cref="BillRecordResponse"/>, read without its counts or arguments.
/// </summary>
public sealed record RecordDescriptionResponse(string Status, string Description, string? DescriptionSource, string? PlainTitle, bool DescriptionReported)
{
    /// <summary>The same part of a record already read in full (the bill's own page).</summary>
    public static RecordDescriptionResponse Of(BillRecordResponse record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new(record.Status, record.Description, record.DescriptionSource, record.PlainTitle, record.DescriptionReported);
    }
}

/// <summary>
/// The bill's planned date on the Seimas agenda (design 8.4): shown as "Planuojama …", never a countdown. <c>Approved</c>: the
/// Seimas approved the sitting's agenda with the bill on it, as the open data lists it.
/// </summary>
public sealed record PlannedDateResponse(DateOnly Date, string? Stage, string? SourceUrl, bool SetByModerator, bool Approved = false);

/// <summary>"The date is wrong" (<c>date-wrong</c>) or "this is being voted sooner" (<c>sooner</c>), with a link.</summary>
public sealed record FlagRequest
{
    public string Kind { get; init; } = "";

    public string Link { get; init; } = "";

    public string? Note { get; init; }

    /// <summary>
    /// The date the person says is right, when they know it ("Tikroji data (jei žinote)", owner, 2026-11-17): typed in the form
    /// as <c>yyyy-MM-dd</c> text and sent as a date; shown to the moderators with the flag. Optional.
    /// </summary>
    public DateOnly? Date { get; init; }
}

/// <summary>The surge note (design 6.6): in the last hours, this share of positions came from accounts made in those hours.</summary>
public sealed record SurgeResponse(int SharePercent, int WindowHours);

/// <summary>
/// How the Seimas finished a bill (design 8.11.2, "Seimas baigė svarstyti"; 8.12.5, "Baigti"): <paramref name="Reason"/> a
/// <c>ClosingReasons</c> value (<c>vote</c>, the final vote; <c>rejected</c>; <c>withdrawn</c>; <c>adopted</c>) on the Vilnius
/// <paramref name="Day"/>.
/// </summary>
public sealed record BillEndResponse(string Reason, DateOnly Day);

/// <summary>
/// A bill in <c>/projektai</c> (design 8.12.5); <c>Id</c> null while it has no record; <c>Arguments</c> its published
/// arguments; <c>LastActivityAt</c> its last activity (owner, 2026-11-17: a side, an argument, a comment, an organisation's
/// statement or an MP's response), null while there was none. A time per bill, never who. The row is the agenda's
/// (design 8.12.5, owner 2026-11-23): <c>Planned.Stage</c> is its stage tag, <c>Status</c> with <c>Counts</c>, <c>Threshold</c> and
/// <c>Summary</c> are the record's public numbers (<c>open</c>, or <c>closed</c> on the closed tab; a hidden record is not
/// listed).
/// </summary>
public sealed record BillListItemResponse(
    Guid? Id, BillRefResponse Bill, string Status, SideCountsResponse Counts, ThresholdResponse Threshold, PlannedDateResponse? Planned, int Arguments,
    DateTimeOffset? LastActivityAt = null)
{
    /// <summary>The bill's earliest committee day from today, "Komitete planuojama …" (design 8.32.4); null when none is entered.</summary>
    public Parliament.CommitteePlanResponse? Committee { get; init; }

    /// <summary>The Seimas's latest stage result on the bill, with its stage (owner, 2026-12-29); null when it voted no stage of it.</summary>
    public Agenda.AgendaSeimasResponse? Seimas { get; init; }

    /// <summary>How and when the Seimas finished the bill, by which the closed tab is ordered (owner, 2026-12-29); null on the active tab.</summary>
    public BillEndResponse? End { get; init; }

    /// <summary>Whether the bill is marked "Aktualus", which its row shows (design 8.13.4); left out when it is not.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool BroadInterest { get; init; }

    /// <summary>What the bill is about, which its row shows (design 8.13.5); none while it has no description or is not tagged.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}

/// <summary>
/// One page of a tab of <c>/projektai</c> and the tab's <paramref name="Total"/>. With a search, <see cref="OtherTotal"/> is
/// how many bills the same search keeps in the other tab, without the planned filter (design 8.12.5); null without a search.
/// </summary>
public sealed record BillListResponse(IReadOnlyList<BillListItemResponse> Items, int Total, string? NextCursor)
{
    public int? OtherTotal { get; init; }

    /// <summary>How many bills of the tab the same request keeps without <c>broadInterest</c>.</summary>
    public int AllTotal { get; init; }

    /// <summary>How many of <see cref="AllTotal"/> are marked "Aktualus" (design 8.13.4).</summary>
    public int BroadInterestTotal { get; init; }
}

/// <summary>The caller's own part on a bill. Never cached, never shown to anyone else.</summary>
public sealed record MyBillRecordResponse(
    string? Side,
    IReadOnlyList<Guid> Endorsed,
    int? EndorsementsLeft,
    IReadOnlyList<ReasonResponse> MyReasons,
    int? ReasonsLeft,
    bool HasPositionConsent)
{
    /// <summary>The caller's own arguments they may edit now (design 8.2, owner 2026-11-17: until someone reacts).</summary>
    public IReadOnlyList<Guid> Editable { get; init; } = [];

    /// <summary>
    /// The moderator's statement beside each of the caller's own hidden arguments in <c>MyReasons</c> (owner, 2026-11-17: the
    /// author sees them in place, greyed, with it). Never in any public answer.
    /// </summary>
    public IReadOnlyDictionary<Guid, string> HiddenStatements { get; init; } = new Dictionary<Guid, string>();

    /// <summary>
    /// The caller's own marks in <c>Endorsed</c> that do not count now (owner, 2026-11-18): given without a side, or on the
    /// other side's argument; shown pressed with a short note. Never in any public answer.
    /// </summary>
    public IReadOnlyList<Guid> Uncounted { get; init; } = [];

    /// <summary>
    /// Whether the caller follows the bill (design 8.11.2): read with the rest, so the bill page's follow button learns from
    /// the same answer what a first side taken on the page did, without a request of its own.
    /// </summary>
    public bool Following { get; init; }

    /// <summary>The bill's proposals the caller supports (design 8.33.2). Never in any public answer.</summary>
    public IReadOnlyList<Guid> SupportedProposals { get; init; } = [];

    /// <summary>The caller has a published argument on some bill: the form no longer says that their name stands beside it.</summary>
    public bool HasPublishedReason { get; init; }
}

/// <summary>
/// The numbers the forms show (design 8.2, 8.12.2). <c>ReasonsPerPerson</c> and <c>EndorsementsPerPerson</c> are the
/// settings' current limits per person per bill; 0 means no limit. <c>TextMaxLength</c> is the setting
/// <c>Texts:MaxLength</c>, the longest text of an argument, an organisation's statement or an MP's response, in characters;
/// 0 means no limit but <see cref="MemberTextLimits.Ceiling"/>. In <see cref="MyBillRecordResponse"/> a <c>null</c>
/// "left" means no limit. <c>AiSummaries</c>: the summary job can make descriptions (design 8.13: a provider configured,
/// official texts readable, <c>Ai:SummariesPerDay</c> not 0); while false nothing promises one.
/// </summary>
public sealed record AppealRulesResponse(int ThresholdDefault, int ThresholdMinimum, int TextMaxLength, int ReasonsPerPerson, int EndorsementsPerPerson, int DescriptionMaxLength, bool AiSummaries = false)
{
    /// <summary>The setting <c>Appeals:MinReasonWords</c>: fewer words make an argument too short, which the form asks about (owner, 2026-11-17); 0 = off.</summary>
    public int MinReasonWords { get; init; }
}

/// <summary>A written or edited argument: <c>pending</c> when pre-screening flagged it for a moderator, otherwise <c>published</c>.</summary>
public sealed record ReasonCreatedResponse(Guid Id, string Status);

/// <summary>
/// The caller's own writing restriction (design 8.3), never anyone else's: whether one holds, its last day (null = until
/// lifted) and the moderator's statement.
/// </summary>
public sealed record MyRestrictionResponse(bool Restricted, DateOnly? Until, string? Statement);

public sealed record PositionRequest
{
    public string Side { get; init; } = "";
}

public sealed record ReasonRequest
{
    public string Side { get; init; } = "";

    public string Text { get; init; } = "";

    /// <summary>The proposals to the bill it is about (design 8.33.7), up to <see cref="ProposalMentionLimits.PerText"/>; none takes away those an edited argument had.</summary>
    public IReadOnlyList<Guid> ProposalIds { get; init; } = [];

    /// <summary>The MPs it mentions (design 8.36), by their profiles' slugs; none takes away those an edited text had.</summary>
    public IReadOnlyList<string> MpSlugs { get; init; } = [];

    /// <summary>The members it mentions (design 8.36), by the ids of their public profiles; with the MPs up to <see cref="PersonMentionLimits.PerText"/>.</summary>
    public IReadOnlyList<string> ProfileIds { get; init; } = [];
}

/// <summary>A report (design 8.3, Digital Services Act notice and action) on a bill's description or an argument.</summary>
public sealed record ReportRequest
{
    /// <summary><c>record</c> (the bill's description) or <c>reason</c>.</summary>
    public string TargetKind { get; init; } = "";

    public Guid TargetId { get; init; }

    /// <summary>One of <see cref="ReportGrounds"/>.</summary>
    public string Ground { get; init; } = "";

    public string? Text { get; init; }
}

/// <summary>
/// One edit of a bill's description and readable title (design 8.2, 8.13.1: it keeps its edit history; one action is one
/// entry). Who edited is not shown. <c>OldText</c> and <c>NewText</c> mean something only when <c>TextChanged</c> (a null new
/// text is a removal, a null old text the first text); <c>OldTitle</c> and <c>NewTitle</c> only when <c>TitleChanged</c> (null
/// is none); <c>OldUrl</c> and <c>NewUrl</c>, the official text's address, only when <c>UrlChanged</c> (null is none).
/// <c>Confirmed</c>: a moderator confirmed an AI summary as it was. <c>Statement</c>: the public statement (design 8.13),
/// a moderator's or the summary job's AI's; null where none was given. <c>Checked</c>: found accurate against the Seimas's
/// newer text without a change (design 8.13.3), <c>person</c> or <c>ai</c> (<c>DescriptionCheckers</c>); null otherwise.
/// </summary>
public sealed record DescriptionRevisionResponse(
    DateTimeOffset ChangedAt, string? OldText, string? NewText, bool TextChanged, string? OldTitle, string? NewTitle, bool TitleChanged,
    string? OldUrl, string? NewUrl, bool UrlChanged, bool Confirmed, string? Statement, string? Checked = null);

/// <summary>
/// "Prašau aprašymo" on one bill (design 8.13.2): <c>Asks</c>, how many members asked for its description; <c>Asked</c>, whether
/// the caller did (null for a visitor); <c>Open</c>, whether asking is possible now (the bill shows no description and its
/// record is not hidden). Never who asked.
/// </summary>
public sealed record DescriptionAskResponse(int Asks, bool? Asked, bool Open);

/// <summary>An open bill like another (design 8.13.5).</summary>
/// <param name="Title">The readable title, the official one while there is none.</param>
/// <param name="Tag">The tag both have that says the most.</param>
public sealed record SimilarBillResponse(string Number, string Title, bool BroadInterest, IReadOnlyList<string> Tags);
