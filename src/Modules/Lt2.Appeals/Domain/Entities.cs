using Lt2.SharedKernel;

namespace Lt2.Appeals.Domain;

/// <summary>
/// <c>appeals.bill_record</c>: the bill's record, the Appeals module's own record of what people did on one Seimas bill (design
/// 5.3, 8.12.1). One per bill (open, closed or hidden), created when first needed: the first side, argument or description,
/// or a moderator's action on the bill. Nobody proposes, opens or approves it, and nothing public says who was first.
/// </summary>
internal sealed class BillRecord
{
    public Guid Id { get; set; }

    /// <summary>The Seimas bill number, the natural key of a bill (design 3). One record per bill (design 8.12.1).</summary>
    public string BillNumber { get; set; } = "";

    /// <summary>What the bill is about (design 8.13); empty while no description has been made.</summary>
    public string Description { get; set; } = "";

    /// <summary>
    /// The readable title beside the description (design 8.13.1): one line of at most 90 characters, kept with the description
    /// under the same source, day and history; null while there is none. Never without a description.
    /// </summary>
    public string? PlainTitle { get; set; }

    /// <summary>Who made the description: see <see cref="DescriptionSources"/>; null while there is none.</summary>
    public string? DescriptionSource { get; set; }

    /// <summary>
    /// The address of the official text the description was made from, when known (design 8.13): set by the summary job,
    /// kept while a moderator confirms or corrects that text, cleared when it is removed. Null for a moderator's own text.
    /// </summary>
    public string? DescriptionUrl { get; set; }

    /// <summary>
    /// The address of the bill's explanatory note, as the server last read it for the AI (design 8.13); null while it never did. A
    /// description made from this address says "Aiškinamasis raštas" beside it (<see cref="RecordRules.IsFromExplanatoryNote"/>).
    /// </summary>
    public string? ExplanatoryNoteUrl { get; set; }

    /// <summary>When the description's text was last made or changed (design 8.13: "the day it was made"); null without one.</summary>
    public DateTimeOffset? DescriptionAt { get; set; }

    /// <summary>
    /// When a moderator (or an AI agent in their session) last found the description still accurate against the Seimas's newer
    /// text without changing it (design 8.13.3, "Patikrinta, netikslumų nėra"); null when never so checked.
    /// </summary>
    public DateTimeOffset? DescriptionCheckedAt { get; set; }

    /// <summary>
    /// When the description was first compared with a newer text than the one at <see cref="DescriptionUrl"/> (design 8.13): a version
    /// still newer makes it due again but does not take this back. Null while it was not, and again once it is made from another document.
    /// </summary>
    public DateTimeOffset? DescriptionComparedAt { get; set; }

    /// <summary>
    /// "Aktualus" (design 8.13.4): whether many people are likely to care about the bill, as the AI judged from its
    /// description or a moderator decided; null while nobody has judged it.
    /// </summary>
    public bool? BroadInterest { get; set; }

    /// <summary>Why the bill is marked, shown on its page; null when it is not.</summary>
    public string? BroadInterestReason { get; set; }

    /// <summary>Who judged: one of <see cref="InterestJudges"/>; null while nobody has. The AI never judges after a moderator.</summary>
    public string? BroadInterestBy { get; set; }

    /// <summary>When the provider was last asked about the bill: counts towards <c>Ai:BroadInterestPerDay</c> and the next try.</summary>
    public DateTimeOffset? BroadInterestTriedAt { get; set; }

    /// <summary>What the bill is about (design 8.13.5), from the broad subject to the narrow one, as <see cref="TagRules.Normalise"/> keeps them; empty while it has none.</summary>
    public List<string> Tags { get; set; } = [];

    /// <summary>Who gave them: one of <see cref="TagGivers"/>; null while nobody has. The AI never tags after a moderator.</summary>
    public string? TagsBy { get; set; }

    /// <summary>When the provider was last asked for the bill's tags: counts towards <c>Ai:TagsPerDay</c> and the next try.</summary>
    public DateTimeOffset? TagsTriedAt { get; set; }

    /// <summary>The numbers of the other bills its e-seimas page lists beside it (its package), as read for its tags: of one package one bill is suggested.</summary>
    public List<string> RelatedBills { get; set; } = [];

    /// <summary>When <see cref="RelatedBills"/> was read; null while it was not, and the tag run reads it for an open tagged bill.</summary>
    public DateTimeOffset? RelatedReadAt { get; set; }

    /// <summary>When reading it last failed: the next try is <see cref="TagRules.Retry"/> after.</summary>
    public DateTimeOffset? RelatedTriedAt { get; set; }

    /// <summary>See <see cref="BillRecordStatuses"/>.</summary>
    public string Status { get; set; } = BillRecordStatuses.Open;

    /// <summary>When the record was created.</summary>
    public DateTimeOffset OpenedAt { get; set; }

    /// <summary>
    /// Since when people could take part: the creation time on a new record, the publication time on one from before
    /// 2026-11-14. The daily aggregates start from it.
    /// </summary>
    public DateTimeOffset? PublishedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>The final adoption-stage vote that closed it; null for an end without one (design 8.1 step 6).</summary>
    public long? ClosingVoteId { get; set; }

    /// <summary>Why it closed: one of <see cref="ClosingReasons"/>; null while open.</summary>
    public string? ClosedReason { get; set; }

    /// <summary>
    /// For an end without a final vote: the day the Seimas rejected or adopted the bill or its initiators withdrew it; null
    /// otherwise.
    /// </summary>
    public DateOnly? ClosedDecidedOn { get; set; }

    /// <summary>For an end without a final vote: the source on lrs.lt (https, at most 500 characters); null otherwise.</summary>
    public string? ClosedSourceUrl { get; set; }

    /// <summary>
    /// When the last decision without a final vote that was handled, whatever it was, was made
    /// (<see cref="Lt2.SharedKernel.BillDecision.HeldAt"/>): applied by the closing job, or overruled by a moderator's reopen (whoever had closed the record). Kept on reopening so the same decision
    /// cannot close the record again; only a later one can.
    /// </summary>
    public DateTimeOffset? LastAutomaticRejectionAt { get; set; }

    /// <summary>The counts frozen when the record closed (design 8.1); null while open.</summary>
    public int? ClosedFor { get; set; }

    public int? ClosedForOlderThan30Days { get; set; }

    public int? ClosedAgainst { get; set; }

    public int? ClosedAgainstOlderThan30Days { get; set; }

    /// <summary>
    /// Of each side, the confirmed persons (design 6.2, 6.6) at the last night's count, only a number that may be shown; null
    /// otherwise. A closed record keeps the last one, as it keeps its counts.
    /// </summary>
    public int? ConfirmedFor { get; set; }

    public int? ConfirmedAgainst { get; set; }

    /// <summary><c>automatic</c> or <c>held</c> (design 8.4; used by the summaries).</summary>
    public string Sending { get; set; } = "automatic";

    /// <summary>
    /// The planned date a moderator kept the bill for ("Palikti", design 8.3): while the bill is planned for this date and
    /// stage it does not come back into the queue as "under its threshold on the agenda", unless it comes near its threshold
    /// (<see cref="RecordRules.UnderThresholdOnAgendaDue"/>). Null while never kept on the agenda.
    /// </summary>
    public DateOnly? AgendaKeptFor { get; set; }

    /// <summary>The planned stage when it was kept (with <see cref="AgendaKeptFor"/>); null for none.</summary>
    public string? AgendaKeptStage { get; set; }

    /// <summary>The participants when it was kept (with <see cref="AgendaKeptFor"/>).</summary>
    public int? AgendaKeptParticipants { get; set; }

    /// <summary>
    /// When a moderator last kept the bill ("Palikti", design 8.3): a surge in the queue counts only positions taken after it,
    /// so the same surge does not bring the bill back. The bill's page and the summaries' surge notes ignore it.
    /// </summary>
    public DateTimeOffset? SurgeKeptAt { get; set; }

    /// <summary>A moderator's own number for this bill (design 8.12.2); null = the default threshold of all bills.</summary>
    public int? Threshold { get; set; }

    /// <summary>See <see cref="ThresholdSetters"/>.</summary>
    public string ThresholdSetBy { get; set; } = ThresholdSetters.Default;

    /// <summary>A moderator's public statement for setting the bill's own threshold, shown on the bill's page (design 8.4).</summary>
    public string? ThresholdNote { get; set; }

    /// <summary>When the bill first entered a summary really sent to MPs; from then on it stays eligible (design 8.12.2).</summary>
    public DateTimeOffset? FirstSummarisedAt { get; set; }

    /// <summary>
    /// The bill's last activity (design 8.12.5, owner 2026-11-17: "Naujausia veikla"): the latest side taken, changed or
    /// withdrawn, argument published, comment written, organisation's statement made public or changed, or MP's response made
    /// public or changed. Set by <see cref="Application.RecordActivity"/> in the same transaction as each; one time per bill,
    /// nothing per person. Null while there was none.
    /// </summary>
    public DateTimeOffset? LastActivityAt { get; set; }

    public DateTimeOffset ChangedAt { get; set; }

    /// <summary>A copy of the row's values, untracked: what <see cref="Application.RecordsOfRequest"/> gives each caller.</summary>
    public BillRecord Copy() => (BillRecord)MemberwiseClone();
}

/// <summary>
/// <c>appeals.summary_attempt</c>: the summary job's last try on a bill (design 8.13), one row per bill: when, how it
/// ended, and when the bill may be tried again. Never a text. A bill gets a row even while it has no record.
/// </summary>
internal sealed class SummaryAttempt
{
    public string BillNumber { get; set; } = "";

    public DateTimeOffset TriedAt { get; set; }

    /// <summary>See <see cref="SummaryOutcomes"/>.</summary>
    public string Outcome { get; set; } = "";

    /// <summary>Whether the provider was asked: only those tries count towards <c>Ai:SummariesPerDay</c>.</summary>
    public bool AskedProvider { get; set; }

    public DateTimeOffset RetryAfter { get; set; }
}

/// <summary>How a summary job's try on a bill ended (design 8.13).</summary>
internal static class SummaryOutcomes
{
    /// <summary>A summary was stored as the bill's description.</summary>
    public const string Made = "made";

    /// <summary>The official text could not be read (or was longer than the provider is given).</summary>
    public const string Unavailable = "unavailable";

    /// <summary>No e-seimas address of the bill's text is known, so there was nothing to read.</summary>
    public const string NoAddress = "no-address";

    /// <summary>The provider said the text is not enough to tell what the bill changes; nothing was stored.</summary>
    public const string Insufficient = "insufficient";

    /// <summary>The provider refused, cut off or failed; nothing was stored.</summary>
    public const string Failed = "failed";

    /// <summary>A person wrote or removed the description meanwhile, or the bill got a newer version than the one read; nothing was stored.</summary>
    public const string Overtaken = "overtaken";
}

/// <summary>
/// <c>appeals.description_check_attempt</c>: the check job's last try on a bill's description (design 8.13.3), one row per
/// bill. No person.
/// </summary>
internal sealed class DescriptionCheckAttempt
{
    public string BillNumber { get; set; } = "";

    public DateTimeOffset TriedAt { get; set; }

    /// <summary>See <see cref="DescriptionCheckOutcomes"/>.</summary>
    public string Outcome { get; set; } = "";

    /// <summary>The Vilnius day the provider was last asked about the bill; null when it never was.</summary>
    public DateOnly? AskedOn { get; set; }

    /// <summary>How many times it was asked on <see cref="AskedOn"/>: each counts towards <c>Ai:DescriptionChecksPerDay</c>, whatever later tries come to.</summary>
    public int Asks { get; set; }

    /// <summary>When it may be tried again short of a later point; null: only after one.</summary>
    public DateTimeOffset? RetryAfter { get; set; }

    /// <summary>What it found wrong in a text a person wrote, for moderators; null otherwise.</summary>
    public string? Findings { get; set; }
}

/// <summary>How the check job's try on a description ended (design 8.13.3).</summary>
internal static class DescriptionCheckOutcomes
{
    /// <summary>Nothing is wrong: the description was marked checked.</summary>
    public const string Accurate = "accurate";

    /// <summary>The wrong places of an AI text were changed.</summary>
    public const string Corrected = "corrected";

    /// <summary>Something looks wrong in a text a person wrote: kept in <c>findings</c>, the text unchanged.</summary>
    public const string Found = "found";

    /// <summary>The provider could not compare them.</summary>
    public const string Unsure = "unsure";

    /// <summary>The official text is longer than the provider is given.</summary>
    public const string TooLong = "too-long";

    /// <summary>The official text could not be read.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>The provider refused, cut off or failed, or its answer could not be used.</summary>
    public const string Failed = "failed";

    /// <summary>The description changed while the provider was answering; nothing was stored.</summary>
    public const string Overtaken = "overtaken";
}

/// <summary>
/// <c>appeals.ai_draft_request</c>: that a moderator asked for an AI draft of a description (design 8.11.4): who, which
/// bill, when; never the texts. For the hourly limit and for accepting a description as started from a draft.
/// </summary>
internal sealed class AiDraftRequest
{
    public Guid Id { get; set; }

    public Guid ModeratorUserId { get; set; }

    public string BillNumber { get; set; } = "";

    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>
    /// The address of the explanatory note read for the draft, null when none was: the bill may have no record yet, so the
    /// description saved from the draft takes it from here (<see cref="BillRecord.ExplanatoryNoteUrl"/>).
    /// </summary>
    public string? ExplanatoryNoteUrl { get; set; }
}

/// <summary>
/// <c>appeals.description_ask</c>: that a member pressed "Prašau aprašymo" on a bill without a description (design 8.13.2):
/// who, which bill, when. Keyed by the bill's number, since a finished bill nobody took part in has no record. Shown only
/// as a count; who asked is shown to nobody. Goes when a person's description is saved, and with the account.
/// </summary>
internal sealed class DescriptionAsk
{
    public Guid UserId { get; set; }

    public string BillNumber { get; set; } = "";

    public DateTimeOffset AskedAt { get; set; }
}

/// <summary>
/// <c>appeals.position</c>: one person's side on one bill (design 5.3). One row per person per record; changing the side
/// overwrites it, and no history of earlier sides is kept anywhere.
/// </summary>
internal sealed class Position
{
    public Guid RecordId { get; set; }

    public Guid UserId { get; set; }

    /// <summary><c>for</c> or <c>against</c>, see <see cref="Sides"/>.</summary>
    public string Side { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ChangedAt { get; set; }

    /// <summary>
    /// When the person's registration was completed, copied from Identity when the position is taken, so the count for
    /// accounts older than 30 days (design 6.6) is read from this table alone.
    /// </summary>
    public DateTimeOffset MemberSince { get; set; }
}

/// <summary>An argument or a comment, which may mention proposals to its bill (design 8.33.7), MPs and members with a public profile (design 8.36).</summary>
internal interface IMentioningText
{
    Guid[] ProposalIds { get; }

    long[] MpIds { get; }

    string[] ProfileIds { get; }
}

/// <summary><c>appeals.reason</c>: a public argument for one side ("argumentas", design 5.3).</summary>
internal sealed class Reason : IMentioningText
{
    public Guid Id { get; set; }

    public Guid RecordId { get; set; }

    public string Side { get; set; } = "";

    public Guid AuthorUserId { get; set; }

    public string Text { get; set; } = "";

    /// <summary>The proposals to the same bill it is about (design 8.33.7), in the order its author chose them; the Parliament module's ids.</summary>
    public Guid[] ProposalIds { get; set; } = [];

    /// <summary>The MPs it mentions (design 8.36), by the Seimas person number, in the order its author chose them.</summary>
    public long[] MpIds { get; set; } = [];

    /// <summary>
    /// The members it mentions (design 8.36), by the public profile's id, in the order its author chose them. The id is retired when the
    /// profile is switched off or the account deleted, so nothing here leads to the person any more.
    /// </summary>
    public string[] ProfileIds { get; set; } = [];

    /// <summary>See <see cref="ReasonStatuses"/>.</summary>
    public string Status { get; set; } = ReasonStatuses.Published;

    public Guid? MergedIntoId { get; set; }

    /// <summary>When a moderator last looked at it; only seen arguments may appear in a summary (design 8.3).</summary>
    public DateTimeOffset? SeenAt { get; set; }

    public string[] ScreeningFlags { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// When it first became public (design 8.25.5: written unflagged, or published by a moderator); null while it never was.
    /// A restore keeps it.
    /// </summary>
    public DateTimeOffset? FirstPublicAt { get; set; }

    /// <summary>
    /// When its author last edited it (design 8.2, owner 2026-11-17: only until someone reacts); null while never. No earlier
    /// text is kept. An edit is new to readers again (design 8.11.8).
    /// </summary>
    public DateTimeOffset? EditedAt { get; set; }
}

/// <summary><c>appeals.endorsement</c>: "Man svarbu" on an argument of either side (design 5.3, 8.2); it counts only while the person's position is on the argument's side, read when counted (owner, 2026-11-18).</summary>
internal sealed class Endorsement
{
    public Guid ReasonId { get; set; }

    public Guid UserId { get; set; }

    /// <summary>The record of the argument, so the three-per-bill limit is one indexed count.</summary>
    public Guid RecordId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// <c>appeals.proposal_support</c> (design 5.3, 8.33.2): one person supports one proposal to a bill ("Palaikau"). Special-category
/// data, kept as a position is: no history, never shown for a person.
/// </summary>
internal sealed class ProposalSupport
{
    /// <summary>The proposal, a row of the Parliament module's.</summary>
    public Guid ProposalId { get; set; }

    public Guid UserId { get; set; }

    /// <summary>The bill's record, beside which the person's side is read (how many supporters ask to vote against).</summary>
    public Guid RecordId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary><c>appeals.report</c>: notice and action under the Digital Services Act (design 5.3, 8.3).</summary>
internal sealed class Report
{
    public Guid Id { get; set; }

    /// <summary><c>record</c>, <c>reason</c>, <c>organisation</c> or <c>statement</c> (design 8.14.14).</summary>
    public string TargetKind { get; set; } = "";

    public Guid TargetId { get; set; }

    /// <summary>The bill's record the target belongs to; null for an organisation or its statement (design 8.14.14).</summary>
    public Guid? RecordId { get; set; }

    public Guid ReporterUserId { get; set; }

    /// <summary>One of <see cref="ReportGrounds"/>.</summary>
    public string Ground { get; set; } = "";

    public string? Text { get; set; }

    /// <summary><c>open</c> until a moderator acts on the target, then <c>closed</c>.</summary>
    public string Status { get; set; } = "open";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }
}

/// <summary>
/// <c>appeals.writing_restriction</c>: a moderator's restriction on an account's writing (design 8.3). It lives with the
/// writing rules it changes. <see cref="EndsAt"/> null means until lifted. Deleted with the account; no address is kept.
/// </summary>
internal sealed class WritingRestriction
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>The first moment the person may write again; null = until lifted.</summary>
    public DateTimeOffset? EndsAt { get; set; }

    public string Statement { get; set; } = "";

    public Guid SetByUserId { get; set; }

    public DateTimeOffset SetAt { get; set; }

    public DateTimeOffset? LiftedAt { get; set; }

    public Guid? LiftedByUserId { get; set; }

    public string? LiftStatement { get; set; }
}

/// <summary><c>appeals.moderation_action</c>: what a moderator did, with the statement sent to the author (design 5.3).</summary>
internal sealed class ModerationAction
{
    public Guid Id { get; set; }

    public Guid ModeratorUserId { get; set; }

    public string TargetKind { get; set; } = "";

    public Guid TargetId { get; set; }

    public string Action { get; set; } = "";

    public string? Statement { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// <c>appeals.revision</c>: edit history of descriptions, arguments and thresholds (design 5.3). Never used for
/// positions: a changed side leaves no trace.
/// </summary>
internal sealed class Revision
{
    public Guid Id { get; set; }

    public string EntityKind { get; set; } = "";

    public Guid EntityId { get; set; }

    public string Field { get; set; } = "";

    public string? OldValue { get; set; }

    public string? NewValue { get; set; }

    public Guid? ChangedByUserId { get; set; }

    public DateTimeOffset ChangedAt { get; set; }
}

/// <summary>
/// <c>appeals.daily_stat</c>: the daily aggregate counts per record (design 5.3), for the trend chart and surge
/// detection. Filled by the daily aggregation job. The only source of trends: no per-person history is stored.
/// </summary>
internal sealed class DailyStat
{
    public Guid RecordId { get; set; }

    public DateOnly Day { get; set; }

    public int ForCount { get; set; }

    public int AgainstCount { get; set; }

    public int ForOlderThan30Days { get; set; }

    public int AgainstOlderThan30Days { get; set; }

    /// <summary>Share of that day's new positions taken by accounts younger than 30 days.</summary>
    public decimal NewAccountShare { get; set; }

    /// <summary>When the row was computed: a row computed after its day ended is final (<see cref="DailyStatRules"/>).</summary>
    public DateTimeOffset? ComputedAt { get; set; }
}

/// <summary>
/// <c>appeals.flag</c>: a participant says the planned date is wrong or the bill is being voted sooner, with a link to
/// the source (design 8.4). A moderator corrects the date or keeps it; the flag then closes.
/// </summary>
internal sealed class Flag
{
    public Guid Id { get; set; }

    public Guid RecordId { get; set; }

    /// <summary><c>date-wrong</c> or <c>sooner</c>.</summary>
    public string Kind { get; set; } = "";

    public string Link { get; set; } = "";

    public string? Note { get; set; }

    /// <summary>The date the participant says is right, when they know it ("Tikroji data", owner, 2026-11-17); null if not given.</summary>
    public DateOnly? ProposedDate { get; set; }

    public Guid ReporterUserId { get; set; }

    public string Status { get; set; } = "open";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }
}

internal static class FlagKinds
{
    public const string DateWrong = "date-wrong";
    public const string Sooner = "sooner";

    public static readonly IReadOnlyList<string> All = [DateWrong, Sooner];

    /// <summary>A flag carries a link to where the right date can be seen: http or https, at most 500 characters.</summary>
    public static bool IsLink(string? link) =>
        link is { Length: > 0 and <= 500 } && Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
}

/// <summary>
/// <c>appeals.confirmed_person</c>: the accounts whose person confirmed their identity (design 6.2), as Identity tells
/// (<see cref="IConfirmedPersons"/>); nothing else about them. Only the night's count reads it.
/// </summary>
internal sealed class ConfirmedPerson
{
    public Guid UserId { get; set; }

    /// <summary>The numbers shown include this person; false while they wait for others to join with (<see cref="ConfirmedRules"/>).</summary>
    public bool Counted { get; set; }
}

/// <summary><c>appeals.confirmed_state</c>, one row: how many of the counted left since the last count. A number, never who.</summary>
internal sealed class ConfirmedState
{
    public const int OnlyId = 1;

    public int Id { get; set; } = OnlyId;

    public int Left { get; set; }
}

/// <summary>
/// <c>appeals.confirmed_support</c>: how many confirmed persons support a proposal (design 8.33.2) at the last night's count; a row only
/// where the number may be shown (<see cref="ConfirmedRules"/>).
/// </summary>
internal sealed class ConfirmedSupport
{
    public Guid ProposalId { get; set; }

    public Guid RecordId { get; set; }

    public int Supporters { get; set; }
}

/// <summary>
/// A tag a moderator renamed, merged into another or removed everywhere (design 8.13.5), so that the AI naming it again gives what it became.
/// </summary>
internal sealed class TagRename
{
    /// <summary>The old tag's <see cref="TagRules.Key"/>.</summary>
    public string FromKey { get; set; } = "";

    /// <summary>The tag it became; null when it was removed.</summary>
    public string? To { get; set; }

    public DateTimeOffset RenamedAt { get; set; }
}
