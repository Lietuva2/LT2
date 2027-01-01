using Lt2.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace Lt2.Identity.Domain;

/// <summary>An account. No password is ever set: sign-in is by emailed code or passkey (design 6.2).</summary>
internal sealed class User : IdentityUser<Guid>;

internal sealed class Role : IdentityRole<Guid>;

/// <summary>
/// <c>identity.profile</c>: the application's own facts about an account. While the account is pending (design 6.2) it
/// holds only the normalised address and the invitation code that was entered.
/// </summary>
internal sealed class Profile
{
    public Guid UserId { get; set; }

    public string? DisplayName { get; set; }

    /// <summary>
    /// <see cref="DisplayName"/> is the name the provider gave when the member confirmed their identity and asked to show it (design 6.2,
    /// "Confirmed name"). False again once the name is changed by hand or the confirmation is removed.
    /// </summary>
    public bool NameConfirmed { get; set; }

    /// <summary>Key for the one-account-per-address rule; see <see cref="EmailAddress.Normalize"/>.</summary>
    public string NormalizedEmail { get; set; } = "";

    /// <summary>The invitation whose use was counted when the registration was completed.</summary>
    public Guid? InvitationId { get; set; }

    /// <summary>
    /// The invitation code entered at registration (normalised); counted only on completion. Never an organisation's code
    /// (design 8.14.14, stage B): that one stays in the browser until completion and is not kept afterwards.
    /// </summary>
    public string? InvitationCode { get; set; }

    /// <summary>
    /// The level of the code the registration was completed with (design 6.2), or null without a code. For an
    /// organisation's code it is all that is kept: nothing names the code or the organisation.
    /// </summary>
    public int? InvitationLevel { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the registration was completed; <c>null</c> while the account is pending.</summary>
    public DateTimeOffset? RegisteredAt { get; set; }

    public bool IsPending => RegisteredAt is null;

    /// <summary>
    /// The credential id of the account's staff passkey, set when a role activation code is used (design 6.2). A staff
    /// role works only in a session signed in with this passkey. Cleared by a reset.
    /// </summary>
    public byte[]? StaffPasskeyId { get; set; }

    /// <summary>"Apie mane" (design 8.25.3): plain text, shown only on the public profile; null when there is none.</summary>
    public string? About { get; set; }

    public DateTimeOffset? AboutChangedAt { get; set; }

    /// <summary>A moderator hid the text (design 8.25.6): shown nowhere until the person writes another.</summary>
    public DateTimeOffset? AboutHiddenAt { get; set; }

    /// <summary>The moderator's statement with the hide, for the moderators' list; emailed to the person.</summary>
    public string? AboutHiddenStatement { get; set; }

    /// <summary>The day money first came in against one of the member's pledges (design 8.25.10); null for one who has not supported.</summary>
    public DateOnly? SupporterSince { get; set; }

    /// <summary>The member ticked "Rodyti „Rėmėjas“" (design 8.25.10): the public profile says so while it is public.</summary>
    public bool SupporterShown { get; set; }

    /// <summary>The member unticked "Leisti mane paminėti" (design 8.36): others' texts cannot mention them, and those that did show it no more.</summary>
    public bool MentionsOff { get; set; }

    /// <summary>The id of <c>/nariai/{id}</c> while the public profile is on (design 8.25.1); null while it is off.</summary>
    public string? PublicProfileId { get; set; }

    public DateTimeOffset? PublicSince { get; set; }

    /// <summary>
    /// An administrator locked the account (design 8.3): no sign-in, no public profile, no follow emails until it is unlocked.
    /// </summary>
    public DateTimeOffset? LockedAt { get; set; }

    /// <summary>The administrator's statement with the lock, for the administrators' list; also in the audit log and the email. Cleared when unlocked.</summary>
    public string? LockedStatement { get; set; }
}

/// <summary>
/// <c>identity.retired_profile_id</c> (design 8.25.1): an id of a profile switched off or of a deleted account. It is never
/// issued again and its address answers 410. No account is kept with it.
/// </summary>
internal sealed class RetiredProfileId
{
    public string Id { get; set; } = "";

    public DateTimeOffset RetiredAt { get; set; }
}

/// <summary>
/// <c>identity.profile_report</c> (design 8.25.6): a member reported a public profile ("Apie mane" or impersonation). Kept by
/// Identity, which owns the profile; open until a moderator acts on the profile. Goes with either account.
/// </summary>
internal sealed class ProfileReport
{
    public Guid Id { get; set; }

    /// <summary>The account whose profile was reported.</summary>
    public Guid TargetUserId { get; set; }

    public Guid ReporterUserId { get; set; }

    /// <summary>One of the general report grounds or <c>impersonation</c>.</summary>
    public string Ground { get; set; } = "";

    public string? Text { get; set; }

    /// <summary><c>open</c>, then <c>closed</c> when a moderator acts on the profile.</summary>
    public string Status { get; set; } = "open";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }
}

/// <summary>
/// <c>identity.role_activation</c>: a one-time code that activates a granted staff role (design 5.2, 6.2). Only the hash
/// is stored; the code is shown once to whoever granted the role.
/// </summary>
internal sealed class RoleActivation
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Role { get; set; } = "";

    public byte[] CodeHash { get; set; } = [];

    public Guid? IssuedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }
}

/// <summary><c>identity.invitation</c>: registration during the closed trial is by invitation (design 5.2).</summary>
internal sealed class Invitation
{
    public Guid Id { get; set; }

    /// <summary>Stored in upper case; compared case-insensitively.</summary>
    public string Code { get; set; } = "";

    /// <summary>The code as typed for comparison: upper case, without dashes or spaces (a stored, generated column).</summary>
    public string Lookup { get; set; } = "";

    /// <summary>
    /// <c>team</c> (made by the team, with its own uses and expiry), <c>personal</c> (one per member, design 6.2) or
    /// <c>organisation</c> (one per organisation, design 8.14.14 stage B).
    /// </summary>
    public string Kind { get; set; } = InvitationKinds.Team;

    /// <summary>
    /// For a team code, who made it (if known); for a personal code, its member. Cleared when that account is deleted. Never
    /// set for an organisation's code: it belongs to the organisation, not to the representative who asked for it.
    /// </summary>
    public Guid? IssuedByUserId { get; set; }

    /// <summary>For an organisation's code: the organisation (an id of the Appeals module); otherwise null.</summary>
    public Guid? OrganisationId { get; set; }

    /// <summary>
    /// For an organisation's code: null while the organisation is active, otherwise <c>blocked</c> or <c>closed</c>
    /// (<see cref="Lt2.SharedKernel.OrganisationCodeStates"/>). Separate from an administrator's switch-off, which a lifted
    /// block does not undo.
    /// </summary>
    public string? OrganisationOff { get; set; }

    /// <summary>Team codes only: uses left. Personal codes are limited by a setting instead (0 = no limit).</summary>
    public int UsesLeft { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Registrations completed with this code. Never drops, also when an invited account is deleted.</summary>
    public int UsedCount { get; set; }

    /// <summary>Level 1: team codes; a personal code's level is its member's level plus one (design 6.2).</summary>
    public int Level { get; set; } = 1;

    /// <summary>Switched off by an administrator, or because its member deleted the account.</summary>
    public DateTimeOffset? SwitchedOffAt { get; set; }

    /// <summary>Replaced by its member with a new code.</summary>
    public DateTimeOffset? ReplacedAt { get; set; }

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();
}

internal static class InvitationKinds
{
    public const string Team = "team";
    public const string Personal = "personal";
    public const string Organisation = "organisation";
}

/// <summary>
/// <c>identity.feedback</c>: what a member told the team (design 8.10). <see cref="UserId"/> is set only when the member
/// allowed a reply; otherwise the item has a random id and only the day, so nothing leads back to its author.
/// </summary>
internal sealed class FeedbackItem
{
    public Guid Id { get; set; }

    public Guid? UserId { get; set; }

    /// <summary><c>bug</c>, <c>idea</c>, <c>unclear</c>, <c>other</c>, or none.</summary>
    public string? Kind { get; set; }

    public string Text { get; set; } = "";

    public string? PagePath { get; set; }

    public string? Browser { get; set; }

    /// <summary><c>new</c>, <c>seen</c> or <c>done</c>.</summary>
    public string Status { get; set; } = FeedbackStatuses.New;

    /// <summary>The team's internal note, for example the address of a GitHub issue.</summary>
    public string? Note { get; set; }

    /// <summary>The Vilnius day it came. No time, so an unlinked item cannot be matched to a request.</summary>
    public DateOnly CreatedOn { get; set; }

    /// <summary>The team's replies (linked items only), as JSON: when and what.</summary>
    public string Replies { get; set; } = "[]";

    /// <summary>Counted in a daily notice to the team already.</summary>
    public bool Noticed { get; set; }
}

/// <summary><c>identity.invitation_daily</c>: registrations completed per code and Vilnius day, for the administrators' chart.</summary>
internal sealed class InvitationDaily
{
    public Guid InvitationId { get; set; }

    public DateOnly Day { get; set; }

    public int Completed { get; set; }
}

/// <summary><c>identity.consent</c>: what a person agreed to, with the version of the text (design 5.2, 6.5).</summary>
internal sealed class Consent
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Kind { get; set; } = "";

    public string TextVersion { get; set; } = "";

    public DateTimeOffset GivenAt { get; set; }

    public DateTimeOffset? WithdrawnAt { get; set; }
}

internal static class ConsentKinds
{
    /// <summary>The self-declared confirmation of being 18 or older (design 6.2).</summary>
    public const string Adult = "age-18-or-older";

    /// <summary>Version of the registration text the confirmation was given against.</summary>
    public const string AdultTextVersion = "2026-11-12";

    /// <summary>The terms of use accepted (design 8.22.2), with their version: <see cref="Lt2.SharedKernel.TermsOfUse"/>.</summary>
    public const string Terms = Lt2.SharedKernel.TermsOfUse.Kind;
}

/// <summary>
/// <c>identity.bot_check_use</c> (design 6.4, 5.2): a proof-of-work challenge that has been used, kept until its own expiry so
/// that it cannot be used twice, also across web instances. The signature is the server's HMAC of the challenge: random, tied to
/// no address, no browser and no account. Housekeeping deletes the rows once expired.
/// </summary>
internal sealed class BotCheckUse
{
    /// <summary>Hex HMAC-SHA-256 of the challenge, 64 characters.</summary>
    public string Signature { get; set; } = "";

    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary><c>identity.sign_in_code</c>: an emailed one-time code, stored only as a hash.</summary>
internal sealed class SignInCode
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public byte[] CodeHash { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public int FailedAttempts { get; set; }

    /// <summary>Set when the code was used, or replaced by a newer one.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    /// <summary>
    /// The known browser that asked for it (design 6.2, 8.20.2): such a code is accepted only from that browser and counts
    /// only against that browser's allowance. Null for a code any browser may use, counted against the address's shared limits.
    /// </summary>
    public Guid? KnownDeviceId { get; set; }
}

/// <summary>
/// <c>identity.person_confirmation</c> (design 6.2): the account's person confirmed their identity. All that is kept: that they
/// did, when, whether an administrator did it by hand, and a keyed hash of the personal code, unique, so one person is confirmed on
/// one account only. Never the code, the name or the birth date; everyone confirmed is an adult, so no age either. Deleted when the person removes it and with the account.
/// </summary>
internal sealed class PersonConfirmation
{
    public Guid UserId { get; set; }

    /// <summary>The keyed hash of the personal code (<see cref="Infrastructure.PersonKeys"/>).</summary>
    public byte[] PersonHash { get; set; } = [];

    public DateTimeOffset ConfirmedAt { get; set; }

    /// <summary>An administrator confirmed it from the person's document, not the provider: they may take back only such a one.</summary>
    public bool ByAdministrator { get; set; }
}

/// <summary>
/// <c>identity.person_confirmation_attempt</c> (design 6.2): a member sent to the provider and not back yet. It ties the provider's
/// answer to the account and the session that asked, once, for <see cref="PersonConfirmationRules.Lifetime"/>; nothing about the
/// person. Counts towards the day's limits; deleted by the maintenance job after a day, and with the account.
/// </summary>
internal sealed class PersonConfirmationAttempt
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>One of <see cref="Lt2.Vocabulary.IdentityPurposes"/>.</summary>
    public string Purpose { get; set; } = "";

    /// <summary>The member ticked that their confirmed name be shown (design 6.2): only then is the provider asked for it.</summary>
    public bool WithName { get; set; }

    /// <summary>The session that asked: only it may bring the answer back. Null for an administrator's code until a session of the account uses it, and once the confirmation the attempt was about is removed.</summary>
    public Guid? SessionId { get; set; }

    /// <summary>
    /// When the account's confirmed person was shown to be here, for replacing a lost passkey: good for
    /// <see cref="RepresentativeRules.ProofLifetime"/> in this session; emptied when the passkey is made.
    /// </summary>
    public DateTimeOffset? ProvenAt { get; set; }

    /// <summary>SHA-256 of the random <c>state</c> the provider returns with its answer, or the hash of an administrator's one-time code.</summary>
    public byte[] StateHash { get; set; } = [];

    /// <summary>The random value the provider must repeat in its signed answer; emptied when the attempt is used.</summary>
    public string Nonce { get; set; } = "";

    /// <summary>The secret half of the code exchange (PKCE); emptied when the attempt is used.</summary>
    public string CodeVerifier { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }
}

/// <summary>
/// <c>identity.email_change</c> (design 6.2, "Changing the email address"): a code sent to the address a member wants to move the
/// account to, with the rules of a sign-in code (ten minutes, five attempts, single use, the newest replaces the earlier ones),
/// stored only as a hash. A row is also written when the address belonged to another member's account and that account was
/// told instead (no code, <see cref="CodeHash"/> null): every email of a change to one address counts against that address's
/// limits. Deleted by the maintenance job after a day, and with the account.
/// </summary>
internal sealed class EmailChange
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>The new address as the member typed it; the account takes it as typed.</summary>
    public string Email { get; set; } = "";

    /// <summary>The new address's key for the one-account-per-address rule and its code limits.</summary>
    public string NormalizedEmail { get; set; } = "";

    /// <summary>The code's hash (salted with <see cref="Id"/>), or null when no code was sent (the address was taken).</summary>
    public byte[]? CodeHash { get; set; }

    /// <summary>The session that asked: the change is confirmed only from it, and it goes on under a new key.</summary>
    public Guid? SessionId { get; set; }

    /// <summary>How the member proved it was them: <c>passkey</c> or <c>code</c> (for the audit entry).</summary>
    public string Proof { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public int FailedAttempts { get; set; }

    /// <summary>Set when the code was used, replaced by a newer one, or made void by a change of the address.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }
}

/// <summary>
/// <c>identity.email_restore</c> (design 6.2): the one-time link the old address gets when the account's address changed, good
/// for seven days, its code stored only as a hash. It holds the old address, which it puts back; nothing else keeps an earlier
/// address, and the row goes with the account, when used, and after its seven days (the maintenance job).
/// </summary>
internal sealed class EmailRestore
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>The address in use before the change, as it was on the account.</summary>
    public string Email { get; set; } = "";

    public string NormalizedEmail { get; set; } = "";

    /// <summary><see cref="Lt2.Vocabulary.OneTimeCode.Hash"/> of the link's code.</summary>
    public byte[] TokenHash { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the change this link undoes was asked for: the passkeys added since go with the link's use (design 6.2).</summary>
    public DateTimeOffset ChangeStartedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Used, or made void when another of the account's links was used.</summary>
    public DateTimeOffset? UsedAt { get; set; }
}

/// <summary>
/// <c>identity.known_device</c> (design 6.2, 8.20.2): a browser that has signed in to the account. Holds the keyed hash of the
/// random identifier in its <c>__Host-lt2.device</c> cookie, never the identifier. Gives no access by itself: it only chooses
/// which code allowance and which code apply. Forgetting the row makes the browser a stranger again.
/// </summary>
internal sealed class KnownDevice
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>HMAC-SHA-256 of the cookie's identifier under <c>Security:DeviceHashKey</c>.</summary>
    public byte[] IdentifierHash { get; set; } = [];

    /// <summary>Browser and system as the sessions list says them ("Firefox, Windows"); null when unknown.</summary>
    public string? Label { get; set; }

    public DateTimeOffset FirstSeenAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }
}

/// <summary><c>identity.session</c>: one signed-in browser. The cookie holds only the id (design 6.2: "my sessions").</summary>
internal sealed class Session
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>The authentication ticket, protected with ASP.NET Core data protection.</summary>
    public byte[] Ticket { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary><c>otp</c> or <c>pop</c>, see <c>AuthenticationMethods</c>.</summary>
    public string Method { get; set; } = "";

    /// <summary>Coarse browser and system description, never the full user agent.</summary>
    public string? Device { get; set; }

    /// <summary>For a passkey session: the credential id of the passkey it was signed in with.</summary>
    public byte[]? PasskeyId { get; set; }

    /// <summary>When the session's passkey was last used (sign-in or confirmation), for the ten-minute rule.</summary>
    public DateTimeOffset? PasskeyConfirmedAt { get; set; }
}

/// <summary>
/// <c>identity.politician_link</c> (design 5.2, 8.5.2, 8.5.3): an account that speaks for an MP, as the MP or as an office
/// member, tied to the Seimas's person number so it survives a change of the official address. One open link per account;
/// one open MP link per person. An ended link stays with when and why it ended; it goes with the account. Who is linked is
/// never public: the profile shows only that the MP's part is taken (<see cref="CreatedAt"/>).
/// </summary>
internal sealed class PoliticianLink
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>The Seimas's person number (<c>asmens_id</c>).</summary>
    public long SeimasPersonId { get; set; }

    /// <summary><see cref="PoliticianParts.Mp"/> or <see cref="PoliticianParts.Office"/>.</summary>
    public string Part { get; set; } = "";

    /// <summary>How it was verified: <c>takeover-link</c> (the official mailbox and a new passkey) or <c>office-invitation</c>.</summary>
    public string VerifiedBy { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>For an office member: the MP's account that made the invitation.</summary>
    public Guid? AddedByUserId { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>Who ended it: the account itself, the MP's account (an office member removed) or an administrator.</summary>
    public Guid? EndedByUserId { get; set; }

    /// <summary><c>given-up</c>, <c>left</c>, <c>removed</c>, <c>administrator</c>, <c>mp-ended</c> or <c>account-deleted</c>.</summary>
    public string? EndReason { get; set; }
}

/// <summary>
/// <c>identity.politician_token</c> (design 5.2): the one-time token of a take-over link (24 hours, sent to the official
/// address) or of an office member's invitation (7 days, shown once to the MP's account). Only its hash is stored.
/// </summary>
internal sealed class PoliticianToken
{
    public Guid Id { get; set; }

    /// <summary><see cref="PoliticianTokenKinds.Takeover"/>, <see cref="PoliticianTokenKinds.Registration"/> or <see cref="PoliticianTokenKinds.Office"/>.</summary>
    public string Kind { get; set; } = "";

    public long SeimasPersonId { get; set; }

    /// <summary>A take-over link: the account it was sent for; an invitation: the MP's account that made it.</summary>
    public Guid UserId { get; set; }

    public byte[] TokenHash { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Used, or replaced by a newer take-over link.</summary>
    public DateTimeOffset? UsedAt { get; set; }
}

internal static class PoliticianTokenKinds
{
    public const string Takeover = "takeover";
    public const string Office = "office";

    /// <summary>
    /// A take-over link sent with a registration to an official address (design 8.5.2): it signs the pending account in as well,
    /// and is limited and replaced on its own, apart from the links "Perimti profilį" sends.
    /// </summary>
    public const string Registration = "register";
}

/// <summary>
/// <c>identity.party_support</c> (design 5.2): the party a person says they support. Private and optional; used only for
/// group numbers of at least 20 (design 6.3). One party per person; changing it overwrites, withdrawing deletes.
/// </summary>
internal sealed class PartySupport
{
    public Guid UserId { get; set; }

    /// <summary>The party as named by the nominating party of MPs in the open data.</summary>
    public string Party { get; set; } = "";

    public DateTimeOffset GivenAt { get; set; }
}
/// <summary>
/// <c>identity.pledge_campaign</c> (design 8.30.1): a goal VšĮ LT2.0 asks pledges for. Open until the end of its last day, then
/// awaiting its outcome until an administrator closes it; once closed it keeps only its totals.
/// </summary>
internal sealed class PledgeCampaign
{
    public Guid Id { get; set; }

    public string Title { get; set; } = "";

    /// <summary>What the money makes possible: plain text, laid out as paragraphs and lists.</summary>
    public string Text { get; set; } = "";

    /// <summary>Whole euros.</summary>
    public int Goal { get; set; }

    /// <summary>What the estimate is for ("Pirmųjų veiklos metų sąmata"); none: only "Sąmata". Shown only with its costs.</summary>
    public string? EstimateTitle { get; set; }

    /// <summary>What a reader needs to know about the whole estimate, under its total: plain text.</summary>
    public string? EstimateNote { get; set; }

    /// <summary>The last Vilnius day pledges are taken; none: until the campaign is closed.</summary>
    public DateOnly? LastDay { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary><c>reached</c> or <c>not-reached</c> once closed.</summary>
    public string? Outcome { get; set; }

    /// <summary>The totals kept when it closed (the pledges themselves are deleted then).</summary>
    public int ClosedSum { get; set; }

    public int ClosedCount { get; set; }

    /// <summary>
    /// What came in without a payment code (transfers, cash, other support), entered by an administrator at any time, and the
    /// day; a paid pledge that is withdrawn, or deleted when the campaign closes unreached, adds its paid sum here.
    /// </summary>
    public int? Received { get; set; }

    public DateOnly? ReceivedOn { get; set; }

    /// <summary>
    /// When the Paysera link first went to the pledgers while the campaign was open, the goal reached (design 8.30.1): from
    /// then on a new pledge's confirmation asks for the payment, the monthly emails go, and the campaign can close only reached.
    /// </summary>
    public DateTimeOffset? PayLinkSentAt { get; set; }
}

/// <summary>
/// <c>identity.pledge_milestone</c> (design 8.30.1): a step of a campaign, the sum and what it makes possible ("at 3 000 €
/// the site goes live"); at most <see cref="PledgeRules.MilestonesMax"/>, one per sum, deleted with the campaign.
/// </summary>
internal sealed class PledgeMilestone
{
    public Guid Id { get; set; }

    public Guid CampaignId { get; set; }

    /// <summary>Whole euros.</summary>
    public int Amount { get; set; }

    public string Text { get; set; } = "";
}

/// <summary>
/// <c>identity.pledge_cost</c> (design 8.30.1): a line of the campaign's estimate, what the money is needed for; at most
/// <see cref="PledgeRules.CostsMax"/>, deleted with the campaign.
/// </summary>
internal sealed class PledgeCost
{
    public Guid Id { get; set; }

    public Guid CampaignId { get; set; }

    public string Name { get; set; } = "";

    /// <summary>What the cost is and how it was reckoned.</summary>
    public string? Note { get; set; }

    /// <summary>The campaign's milestone the cost belongs to, by its sum; null for none.</summary>
    public int? Milestone { get; set; }

    /// <summary>Whole euros: once, or each month (<c>PledgeKinds</c>).</summary>
    public int Amount { get; set; }

    public string Kind { get; set; } = PledgeKinds.Once;

    /// <summary>The months of a monthly cost; 1 for a one-time one.</summary>
    public int Months { get; set; } = 1;
}

/// <summary>
/// A payment started through Paysera (design 8.30.5): the order Paysera made for it and what came in against it. No name, address
/// or network address; the pledge only by its code, none for support given without one.
/// </summary>
internal sealed class PledgePayment
{
    public Guid Id { get; set; }

    public Guid CampaignId { get; set; }

    /// <summary>Our reference on Paysera's order (<c>purchase.reference</c>), <see cref="PaymentRules.NewReference"/>.</summary>
    public string PaymentReference { get; set; } = "";

    /// <summary>Paysera's order identifier.</summary>
    public string OrderId { get; set; } = "";

    /// <summary>The pledge's payment code, or null for support without a pledge.</summary>
    public string? Reference { get; set; }

    /// <summary>
    /// Support without a pledge given by a signed-in member (owner, 2026-12-05): once paid, it hides the campaign's strip for
    /// that member and makes them a supporter (8.25.10). Cleared when the account goes.
    /// </summary>
    public Guid? UserId { get; set; }

    /// <summary>The cents asked.</summary>
    public long Cents { get; set; }

    /// <summary>The cents Paysera reported paid so far and already counted.</summary>
    public long PaidCents { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? PaidAt { get; set; }
}

/// <summary>A Paysera webhook already handled, by its <c>X-Paysera-Callback-Id</c>; kept 30 days.</summary>
internal sealed class PaymentCallback
{
    public string Id { get; set; } = "";

    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>
/// <c>identity.pledge_received</c> (design 8.30.1): one entry of "Gauta be pažado", what came in without a pledge, each adding to
/// <see cref="PledgeCampaign.Received"/>: an administrator's sum with its description (negative to correct a mistake), or one
/// the site added itself (<c>PledgeReceivedSources</c>). Nothing about the payer. Goes with its campaign.
/// </summary>
internal sealed class PledgeReceived
{
    public Guid Id { get; set; }

    public Guid CampaignId { get; set; }

    /// <summary>Whole euros added; negative only for an administrator's correction.</summary>
    public int Euros { get; set; }

    /// <summary><c>PledgeReceivedSources</c>.</summary>
    public string Source { get; set; } = "";

    /// <summary>An administrator's description; null for the site's own entries.</summary>
    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// <c>identity.pledge</c> (design 8.30.2): one address's promise to a campaign, with its payment code; one per address per
/// campaign. Its address is never shown to anyone, staff included; an administrator sees only a code's amount, kind and what
/// was paid. Deleted when the campaign closes unreached; when reached, kept for the payments, with its address and account only
/// until it is paid in full or <see cref="KeepUntil"/> has passed.
/// </summary>
internal sealed class Pledge
{
    public Guid Id { get; set; }

    public Guid CampaignId { get; set; }

    /// <summary>The member's account when a member pledged; the outcome goes to the account's address then.</summary>
    public Guid? UserId { get; set; }

    /// <summary>The address as typed (a visitor) or the account's (a member); none once a reached campaign has closed.</summary>
    public string? Email { get; set; }

    public string? NormalizedEmail { get; set; }

    /// <summary>
    /// The payment code (<c>LT2-7KQ4</c>, design 8.30.2): the pledger writes it in a transfer's purpose and an administrator
    /// enters what came in against it. Kept when the pledge is changed; unique in the campaign.
    /// </summary>
    public string Reference { get; set; } = "";

    /// <summary>Whole euros received against <see cref="Reference"/>, entered by an administrator.</summary>
    public int Paid { get; set; }

    /// <summary>Whole euros: once, or each month.</summary>
    public int Amount { get; set; }

    /// <summary><c>once</c> or <c>monthly</c>.</summary>
    public string Kind { get; set; } = PledgeKinds.Once;

    /// <summary>The months of a monthly pledge; 1 for a one-time one.</summary>
    public int Months { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// After a reached close, the last Vilnius day its address (or account) is kept for reminders (<c>PledgeRules.KeepUntil</c>);
    /// the address goes sooner when the pledge is paid in full. None while the campaign is open, and once the address is gone.
    /// </summary>
    public DateOnly? KeepUntil { get; set; }

    /// <summary>When an administrator's reminder last went to it (at most one per <c>PledgeRules.RemindEvery</c>).</summary>
    public DateTimeOffset? RemindedAt { get; set; }
}

/// <summary>
/// <c>identity.pledge_request</c> (design 8.30.2): a visitor's pledge, or its withdrawal, waiting for the code emailed to the
/// address. Typing the code applies it; the newest replaces the earlier ones; deleted after a day either way.
/// </summary>
internal sealed class PledgeRequest
{
    public Guid Id { get; set; }

    public Guid CampaignId { get; set; }

    public string Email { get; set; } = "";

    public string NormalizedEmail { get; set; } = "";

    public int Amount { get; set; }

    public string Kind { get; set; } = PledgeKinds.Once;

    public int Months { get; set; } = 1;

    /// <summary>The code withdraws the address's pledge instead of making one.</summary>
    public bool Withdraw { get; set; }

    /// <summary>The code's hash (salted with <see cref="Id"/>); null when nothing was sent (the address's limits were used up).</summary>
    public byte[]? CodeHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public int FailedAttempts { get; set; }

    /// <summary>Set when the code was used or replaced by a newer one.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }
}
