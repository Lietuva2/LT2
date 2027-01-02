using System.Data.Common;

namespace Lt2.SharedKernel;

/// <summary>
/// What the Appeals module needs to know about a member: implemented by the Identity module, which owns accounts and
/// consents (design 5.2). Never carries a position.
/// </summary>
/// <param name="UserId">The account.</param>
/// <param name="DisplayName">The public name, or <c>null</c> if the person gave none.</param>
/// <param name="Email">The address on the account, for notices to the author (moderation, design 8.3).</param>
/// <param name="MemberSince">When the registration was completed; the "accounts older than 30 days" count uses it.</param>
/// <param name="HasPositionConsent">The explicit consent to store positions (design 6.5) is given to the text in force and not withdrawn.</param>
/// <param name="IsMpAccount">
/// The account is an MP's own linked account (design 8.5.4: the MP's part of a <c>politician_link</c>, not an office
/// member's), read from the database on every call, so ending a link works at once. See <see cref="MpAccounts"/>.
/// </param>
/// <param name="IsLocked">An administrator locked the account (design 8.3): its follows send nothing.</param>
/// <param name="OlderPositionConsent">
/// No consent to the positions text in force, but one to an older text, not withdrawn (design 6.5): the person has taken part
/// before, and is asked again before the next side.
/// </param>
public sealed record ParticipantFacts(Guid UserId, string? DisplayName, string Email, DateTimeOffset MemberSince, bool HasPositionConsent, bool IsMpAccount = false, bool IsLocked = false,
    bool OlderPositionConsent = false);

/// <summary>
/// Design 8.5.4 <b>[decided by the owner, 2026-11-17]</b>: the MP's own linked account takes no part as a
/// participant (no side, no argument, no "Man svarbu", no party-support declaration, no organisation); the MP speaks through
/// the response. Office members are not restricted. This is the one place the rule is said: every action that checks its
/// participant refuses through <see cref="Refusal"/>. The islands do not show the forms it would refuse (design 8.5.4);
/// this refusal stays as the safety net.
/// </summary>
public static class MpAccounts
{
    public static readonly Error TakesNoPart = Error.Forbidden("mp.takes-no-part");

    /// <summary><see cref="TakesNoPart"/> for an MP's own account; null for anyone else (an unknown account included).</summary>
    public static Error? Refusal(ParticipantFacts? participant) => participant is { IsMpAccount: true } ? TakesNoPart : null;
}

/// <summary>
/// Design 8.5.5: where a notice about an MP's response goes. Implemented by Identity, which owns the links; nothing else of
/// a link leaves it (who the office members are, who wrote a response).
/// </summary>
public interface IMpLinks
{
    /// <summary>
    /// The own address of the account linked as the MP <paramref name="seimasPersonId"/> (the official address when the profile
    /// was taken over), or null when no account is linked as that MP now. Used only to write an outbox row; never logged.
    /// </summary>
    Task<string?> MpAccountAddressAsync(long seimasPersonId, CancellationToken cancellationToken);

    /// <summary>
    /// For each of <paramref name="userIds"/> linked now to an MP, as the MP's own account or an office member (design 8.5.2,
    /// 8.5.3), that MP's Seimas person number; accounts without a link are missing. Used only for the
    /// person's own news (design 8.35.1) and to leave an MP's own responses out of the follow email to the MP's account and office (design
    /// 8.20.1); never shown, logged or combined with anything else.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, long>> SpeaksForAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>
    /// The office members linked now (design 8.5.3) of the given MPs, with each one's own address: only for the copies of the
    /// MP's summaries (design 8.19.3, owner 2026-11-17), written to an outbox row and never logged, shown or stored elsewhere.
    /// </summary>
    Task<IReadOnlyList<OfficeMemberAddress>> OfficeMembersAsync(IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken);
}

/// <summary>An office member of an MP (design 8.5.3) as the summaries' copies need one: the account, its own address, the MP.</summary>
public sealed record OfficeMemberAddress(long SeimasPersonId, Guid UserId, string Email);

/// <summary>
/// Design 8.19.3 (owner, 2026-11-17): when an office link ends (the member leaves or is removed, the MP's link ends, the account is
/// deleted), the member's copies of the MP's summaries end and their choice is deleted, in the caller's transaction.
/// Implemented by Notifications; called by Identity.
/// </summary>
public interface IOfficeCopiesEnd
{
    /// <summary>Of one member (<paramref name="userId"/>), of every member of one MP (<paramref name="seimasPersonId"/>), or of that pair.</summary>
    Task EndAsync(Guid? userId, long? seimasPersonId, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>Facts about members, for the Appeals module. Implemented by Identity.</summary>
public interface IParticipants
{
    /// <summary>A member whose registration is complete; <c>null</c> for an unknown or pending account.</summary>
    Task<ParticipantFacts?> FindAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The members among <paramref name="userIds"/> whose registration is complete, in one query; others are missing.</summary>
    Task<IReadOnlyDictionary<Guid, ParticipantFacts>> FindManyAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>Public display names (or <c>null</c> where none was given) of the given accounts that exist.</summary>
    Task<IReadOnlyDictionary<Guid, string?>> DisplayNamesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="DisplayNamesAsync"/>, with whether the name is a confirmed one (design 6.2, "Confirmed name"): both from one read, so the
    /// mark never stands beside the name before it. No name is marked while the site does not offer it, and an unmarked one says nothing of
    /// its owner: they may have confirmed their identity without showing their name.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, ShownName>> ShownNamesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);
}

/// <summary>A member's display name (null when none was given) and whether it stands with the mark "Patvirtintas vardas" now.</summary>
public sealed record ShownName(string? Name, bool Confirmed);

/// <summary>The explicit consent a person gives before their first position or first "Man svarbu" (design 6.5).</summary>
public static class PositionConsent
{
    public const string Kind = "positions";

    /// <summary>
    /// The version of the consent text in force. The text itself is in the client's resources under this version; a new
    /// wording gets a new version, and consents given to an older one are asked again. 2026-11-18 (owner): the text covers the
    /// "Man svarbu" marks as well as the sides (2026-11-13: sides only); 2026-12-23 (design 8.33.2): and the support of proposals;
    /// 2026-12-27 (design 8.33.8): and that the person is told by email what became of a proposal they support.
    /// 2026-12-28: asked in a dialog with a short text first, the whole text one press away. 2026-12-29 (design 8.34.1): and on
    /// their phone, when they turned notifications on. 2026-12-30: the short text names the three kinds of choices.
    /// </summary>
    public const string TextVersion = "2026-12-30";
}

/// <summary>
/// Deletes a person's positions, their "Man svarbu" marks and their support of proposals (design 8.33.2), inside the caller's transaction: withdrawing the consent
/// deletes the positions (design 6.5), and so will deleting the account. Implemented by the Appeals module.
/// </summary>
public interface IPositionErasure
{
    /// <summary>Returns how many positions were deleted.</summary>
    Task<int> EraseAsync(Guid userId, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Withdraws the person's sides (with their "Man svarbu" marks) on every bill whose record is not closed, as sides
    /// withdrawn by hand: the counts go down (design 8.5.2, the take-over). A closed record's counts are frozen and keep its
    /// sides. Returns how many sides were withdrawn.
    /// </summary>
    Task<int> WithdrawOpenSidesAsync(Guid userId, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Who confirmed their identity (design 6.2), told by Identity in its own transaction so that the counts of confirmed persons
/// (design 6.6) hold with it. Implemented by the Appeals module, which keeps only the accounts it is told and shows only numbers.
/// Deleting the account needs no call: <see cref="IAccountData.EraseAsync"/> removes the person there.
/// </summary>
public interface IConfirmedPersons
{
    /// <summary>The account's person is confirmed: its sides join the counts of confirmed persons with the next group (design 6.6).</summary>
    Task AddAsync(Guid userId, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The account's person removed the confirmation: its sides leave those counts.</summary>
    Task RemoveAsync(Guid userId, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Whether a moderator's writing restriction (design 8.3) holds for a person now, for the modules that write text others see
/// outside Appeals (design 6.2: changing the display name). Implemented by the Appeals module, which keeps the restrictions.
/// </summary>
public interface IWritingRestrictions
{
    Task<bool> IsRestrictedAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>
/// What one module holds of one person (design 6.5): exported on request, erased with the account. Implemented by Appeals
/// (positions, marks, arguments, appeals opened before 2026-11-14, reports, flags, draft requests) and by Notifications (follows and
/// the follow-email switches, design 8.11.2). The export holds only the person's own data.
/// </summary>
public interface IAccountData
{
    /// <summary>The key of this module's part in the export, for example <c>appeals</c>.</summary>
    string Section { get; }

    /// <summary>The person's data in this module, as plain data.</summary>
    Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the person's data in this module in the caller's transaction. Appeals the person opened stay, without a
    /// name. Counts fall; frozen summary snapshots are not touched.
    /// </summary>
    Task EraseAsync(Guid userId, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>A Seimas bill as the Appeals module refers to it: by its number, the natural key (design 3).</summary>
public sealed record BillFacts(string Number, string Title);

/// <summary>
/// The decisions (<see cref="BillDecision"/>) the Appeals module no longer counts because a moderator reopened the bill's record after them (design 8.1 step
/// 6), for what Parliament decides by a bill's end (the proposals to it, design 8.33.2). Implemented by the Appeals module.
/// </summary>
public interface IHandledRejections
{
    /// <summary>Of the given bills, those whose record is not closed though a decision was handled on it, each with when that decision was made.</summary>
    Task<IReadOnlyDictionary<string, DateTimeOffset>> ReopenedAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);
}

/// <summary>
/// The bills marked "Aktualus" (design 8.13.4), for the order Parliament has their proposals described in (design
/// 8.33.3). Implemented by the Appeals module.
/// </summary>
public interface IBroadInterestMarks
{
    /// <summary>The marked bills' numbers: described, open or closed, never a hidden record.</summary>
    Task<IReadOnlySet<string>> MarkedAsync(CancellationToken cancellationToken);
}

/// <param name="BroadInterest">It is marked "Aktualus" (design 8.13.4).</param>
/// <param name="Activity">How many take part, argue and follow, as "Projektai" orders its bills (design 8.12.5).</param>
public sealed record OpenBill(string Number, bool BroadInterest, int Activity);

/// <summary>The bills members may take part on, for the active bills under a member's news (design 8.35.1). Implemented by the Appeals module.</summary>
public interface IOpenBills
{
    /// <summary>Of the given bills, those "Projektai" offers as open (design 8.12.1).</summary>
    Task<IReadOnlyList<OpenBill>> AmongAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);
}

/// <summary>An open bill like one a member follows (design 8.35.5): which one it is like, and every tag both have, from the broad one to the narrow.</summary>
public sealed record SimilarBill(string Number, string LikeNumber, IReadOnlyList<string> Tags);

/// <summary>The bills like the ones a member follows, for under their news (design 8.35.5). Implemented by the Appeals module; it keeps nothing of what it is asked.</summary>
public interface ISimilarBills
{
    /// <summary>Up to <paramref name="take"/> bills "Projektai" offers as open that are like the <paramref name="followed"/> ones, without these and the <paramref name="except"/> ones.</summary>
    Task<IReadOnlyList<SimilarBill>> ToAsync(IReadOnlyCollection<string> followed, IReadOnlyCollection<string> except, int take, CancellationToken cancellationToken);
}

/// <summary>The committees known to have had a bill (design 8.32.2).</summary>
/// <param name="Main">The main one's slug; null while it is not known.</param>
/// <param name="All">Every one's slug, the main one included.</param>
public sealed record BillCommittees(string? Main, IReadOnlySet<string> All);

/// <summary>Which committees have had the bills, by the open data's agendas of their sittings (design 8.32.2). Implemented by the Parliament module.</summary>
public interface IBillCommittees
{
    /// <summary>The given bills' committees by bill number; a bill no committee is known of is missing.</summary>
    Task<IReadOnlyDictionary<string, BillCommittees>> OfAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);
}

/// <summary>Looks up bills by number. Implemented by the Parliament module.</summary>
public interface IBillCatalogue
{
    Task<BillFacts?> FindAsync(string number, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, BillFacts>> FindManyAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken);

    /// <summary>Every bill in the catalogue, active or finished, by number: what the Appeals module's search copy is made from (design 8.12.5).</summary>
    Task<IReadOnlyList<BillFacts>> AllAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Every active bill (design 8.12.1): in the catalogue and not finished, that is without a final vote
    /// (<see cref="FinalVoteAsync"/>), by number.
    /// </summary>
    Task<IReadOnlyList<BillFacts>> ActiveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The Seimas's final vote on the bill: the latest stage result at the adoption stage, or <c>null</c> while there is
    /// none. For an end no such vote tells of, see <see cref="DecisionsAsync"/>.
    /// </summary>
    Task<BillFinalVote?> FinalVoteAsync(string number, CancellationToken cancellationToken);

    /// <summary><see cref="FinalVoteAsync"/> for many bills in one query, by bill number; a bill without a final vote is missing.</summary>
    Task<IReadOnlyDictionary<string, BillFinalVote>> FinalVotesAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken);

    /// <summary>
    /// How the given bills ended without a final vote (<see cref="FinalVoteAsync"/>), keyed by bill number, with no later vote on
    /// the bill: an approved motion to reject in the full sitting proceedings; or what e-seimas's status says, a rejection, a
    /// withdrawal or an adoption whose vote the open data does not have (a secret ballot).
    /// </summary>
    Task<IReadOnlyDictionary<string, BillDecision>> DecisionsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken);

    /// <summary>The bills registered on <paramref name="since"/> or later, by number with the day; one whose day the sources do not say is missing.</summary>
    Task<IReadOnlyDictionary<string, DateOnly>> RegisteredSinceAsync(DateOnly since, CancellationToken cancellationToken);

    /// <summary>The stage-result votes on the given bills held at or after <paramref name="since"/>, oldest first (design 8.11.2).</summary>
    Task<IReadOnlyList<StageVoteFacts>> StageResultsAsync(IReadOnlyCollection<string> numbers, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Each given bill's latest stage-result vote, by bill number; a bill without one is missing.</summary>
    Task<IReadOnlyDictionary<string, StageVoteFacts>> LatestStageResultsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken);

    /// <summary>
    /// How the given MPs (Seimas person ids) voted in one vote: <c>for</c>, <c>against</c>, <c>abstain</c> or
    /// <c>did-not-vote</c>; an MP without a ballot is missing. Public data about a public office.
    /// </summary>
    Task<IReadOnlyDictionary<long, string>> ChoicesAsync(long voteId, IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken);

    /// <summary>
    /// <see cref="ChoicesAsync(long, IReadOnlyCollection{long}, CancellationToken)"/> for many votes in one query, by vote; a vote
    /// without a ballot of any of the given MPs is missing.
    /// </summary>
    Task<IReadOnlyDictionary<long, IReadOnlyDictionary<long, string>>> ChoicesAsync(
        IReadOnlyCollection<long> voteIds, IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken);
}

/// <summary>
/// A stage-result vote on a bill (design 8.11.2): what the follow emails tell. <c>HasResult</c>: per-MP votes were read
/// (never for a vote approved by consensus).
/// </summary>
public sealed record StageVoteFacts(
    long VoteId, string BillNumber, string? Stage, DateTimeOffset HeldAt, bool IsConsensus, bool HasResult, int? For, int? Against, int? Abstain, string? OfficialNote);

/// <summary>An MP as a follow refers to them: by the Seimas person id, stable across terms (design 8.11.2).</summary>
public sealed record MpFacts(long SeimasPersonId, string Slug, string FirstName, string LastName);

/// <summary>The vote that closes a record (design 8.1).</summary>
public sealed record BillFinalVote(long VoteId, DateTimeOffset HeldAt);

/// <summary>
/// How a bill ended without a final vote (design 7.2, "How a bill ended"): <paramref name="Reason"/> is one of
/// <see cref="ClosingReasons"/> but never its <c>vote</c>. A rejection names the vote, when it was held and its page on lrs.lt;
/// what only e-seimas's status tells of has no vote, the start of the day it names and the bill's e-seimas page.
/// </summary>
public sealed record BillDecision(string Reason, long? VoteId, DateTimeOffset HeldAt, string SourceUrl)
{
    /// <summary>Whether it was held by <paramref name="now"/> and no close or reopen of the bill's record has handled it (<paramref name="handledAt"/>).</summary>
    public bool IsPending(DateTimeOffset? handledAt, DateTimeOffset now) => HeldAt <= now && !(HeldAt <= handledAt);
}

/// <summary>
/// A bill's planned date on the Seimas agenda (design 5.1 planned_item, 8.4): entered a day at a time from the day's
/// agenda document (by the server or staff), listed by the agenda the Seimas approved, or corrected by a moderator, whose row takes precedence. Shown as
/// "Planuojama …", never as a countdown.
/// </summary>
/// <param name="Stage"><c>presentation</c>, <c>consideration</c>, <c>adoption</c>, or <c>null</c>.</param>
/// <param name="SourceUrl">For an entered date, the day's agenda document.</param>
/// <param name="SetByModerator">A moderator entered or corrected it.</param>
/// <param name="Approved">The Seimas approved the sitting's agenda with the bill on it, as the open data lists it (design 8.4).</param>
/// <param name="Since">
/// When the site first had this date for this bill (the earliest row with it, from any source), so a follower is not told of a
/// date that was already on the bill's page when they followed (design 8.11.2). Set by <see cref="IPlannedAgenda.DaysForBillsAsync"/>.
/// </param>
/// <param name="Position">
/// The bill's place in its day's agenda, 1 first (design 8.11.1, "The order within a day"); null when no row of that day
/// gives one. Set by <see cref="IPlannedAgenda.BetweenAsync"/>.
/// </param>
public sealed record PlannedDate(
    string BillNumber, DateOnly Date, string? Stage, string? SourceUrl, bool SetByModerator, bool Approved = false,
    DateTimeOffset? Since = null, int? Position = null);

/// <summary>
/// A sitting day whose agenda the Seimas approved, against the draft the site held for it (design 8.4, 8.11.1): the bills the
/// approved agenda added and those it left out, each in number order. Only for a day that had a draft.
/// </summary>
public sealed record ApprovedDayChanges(DateOnly Day, IReadOnlyList<string> Added, IReadOnlyList<string> Dropped);

/// <summary>
/// A bill's next day on its main committee's agenda (design 8.32): the committee's address and name, the day, the start of the
/// committee's first sitting that day when the open data lists one, the stage the agenda named, and when the site first had
/// this day for this bill (so a follower is not told of a day already on the bill's page when they followed).
/// </summary>
public sealed record BillCommitteeDay(
    string BillNumber, string Committee, string CommitteeName, DateOnly Day, DateTimeOffset? StartsAt, string? Stage, DateTimeOffset Since);

/// <summary>The committees' agendas, read by other modules. Implemented by the Parliament module.</summary>
public interface ICommitteeAgenda
{
    /// <summary>Each given bill's first day from <paramref name="from"/> on on its main committee's agenda, if any.</summary>
    Task<IReadOnlyDictionary<string, BillCommitteeDay>> NextForBillsAsync(IReadOnlyCollection<string> numbers, DateOnly from, CancellationToken cancellationToken);
}

/// <summary>Planned dates of bills. Implemented by the Parliament module.</summary>
public interface IPlannedAgenda
{
    /// <summary>
    /// The current planned date of each given bill that has one today or later (the first of its days, owner, 2026-12-04), with
    /// when the site first had that date.
    /// </summary>
    async Task<IReadOnlyDictionary<string, PlannedDate>> ForBillsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken) =>
        (await DaysForBillsAsync(numbers, cancellationToken)).ToDictionary(b => b.Key, b => b.Value[0], StringComparer.Ordinal);

    /// <summary>
    /// Every current planned day, today or later, of each given bill that has one, the earliest first, each with its own stage
    /// and when the site first had it: a bill considered on Tuesday and adopted on Thursday has both (design 8.4).
    /// </summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<PlannedDate>>> DaysForBillsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken);

    /// <summary>
    /// Every current planned item with a date in [<paramref name="from"/>, <paramref name="to"/>], with its place in its day; a bill
    /// on several days' agendas once on each.
    /// </summary>
    Task<IReadOnlyList<PlannedDate>> BetweenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// Each entered day in [<paramref name="from"/>, <paramref name="to"/>] with the agenda document its last entry named (design
    /// 8.11.1, a link beside each day).
    /// </summary>
    Task<IReadOnlyDictionary<DateOnly, string>> DayDocumentsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// The days in [<paramref name="from"/>, <paramref name="to"/>] whose approved agenda the open data lists and that had a
    /// entered draft when it came, with what the approval added and left out (design 8.4, "The approved agenda").
    /// </summary>
    Task<IReadOnlyList<ApprovedDayChanges>> ApprovedChangesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// A moderator's correction (design 8.4), written in the caller's transaction: it replaces the bill's moderator row
    /// and takes precedence over the agendas.
    /// </summary>
    Task CorrectAsync(string number, DateOnly date, string? stage, Guid moderatorUserId, string note, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// The points after which a bill's description is checked again (design 8.13.3): when the Seimas last recorded its
/// consideration-stage result, and the act adopted from it that the bill's page shows (7.2), with the day it was published in
/// the Teisės aktų registras, when the site first read it published there, its name ("{kind} Nr. {number}" parts) and its
/// address; and the address of the bill's current version on e-seimas, with when the site was given it in place of an earlier one
/// (null while the first one stands). Each part is null when there is none.
/// </summary>
public sealed record BillCheckpoints(
    string BillNumber, DateTimeOffset? ConsideredAt, DateOnly? ActPublishedOn, DateTimeOffset? ActReadAt, string? ActKind, string? ActNumber, string? ActUrl,
    string? ActId = null, string? VersionUrl = null, DateTimeOffset? VersionChangedAt = null);

/// <summary>The Seimas's points in a bill's way that make its description due a check (design 8.13.3). Implemented by the Parliament module.</summary>
public interface IBillCheckpoints
{
    /// <summary>The given bills' points; a bill with neither is left out.</summary>
    Task<IReadOnlyDictionary<string, BillCheckpoints>> ForBillsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken);
}
