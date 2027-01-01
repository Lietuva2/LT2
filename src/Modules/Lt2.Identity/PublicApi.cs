using System.Security.Claims;
using Lt2.SharedKernel;

namespace Lt2.Identity;

/// <summary>
/// Signing in or registering with an address, as the module sees it (design 6.2); validated by the shared contracts first.
/// </summary>
/// <param name="InvitationCode">The code of an invitation link, if one brought the person; one that does not work is passed over.</param>
/// <param name="OfficeInvitation">An MP office member's invitation code in place of an invitation code (design 8.5.3, owner 2026-11-17).</param>
/// <param name="BotCheck">The solved proof of work (design 6.4), checked before anything about the address is looked up.</param>
public sealed record CodeRequest(string Email, string? InvitationCode = null, string? OfficeInvitation = null, string? BotCheck = null);

/// <summary>
/// A proof-of-work challenge in the ALTCHA format (design 6.4): the browser finds the number whose SHA-256 with the salt is
/// <paramref name="Challenge"/>, up to <paramref name="MaxNumber"/>; the server's HMAC of the challenge is <paramref name="Signature"/>.
/// </summary>
public sealed record BotChallenge(string Algorithm, string Challenge, int MaxNumber, string Salt, string Signature);

/// <summary>What a person gives once their address is proven (design 6.2), with the terms of use accepted (design 8.22.2).</summary>
public sealed record RegistrationCompletion(string? DisplayName, bool ConfirmsAdult, string? InvitationCode, bool AcceptsTerms, string? OfficeInvitation = null);

/// <summary>
/// The signed-in person's own account. <paramref name="StaffAccount"/>: the account holds an activated staff role (whatever
/// this session is), so deleting it needs a session signed in with its staff passkey (design 6.9).
/// <paramref name="HasPositionConsent"/>: the positions consent to the text in force; <paramref name="OlderPositionConsent"/>:
/// none to that text, but one to an older text not withdrawn (design 6.5, owner 2026-11-19).
/// <paramref name="OlderPublicProfileConsent"/>: the public profile is on and no consent to the text in force stands for it, so the
/// profile (switched on under an earlier text) stays on and the person is asked on the account page (design 8.25.1, owner 2026-11-19).
/// <paramref name="EmailProven"/>: a code or a link sent to the address came back, whatever <paramref name="VerificationLevel"/> says.
/// <paramref name="InvitationNeeded"/>: a pending account that holds no invitation while registering needs one, so the
/// registration's completion asks for it (design 6.2). <paramref name="NameConfirmed"/>: the display name is a confirmed one and marked now.
/// <paramref name="IdentityInvited"/>: the person can confirm their identity at the provider now and has not; never for an MP's own account.
/// </summary>
public sealed record AccountSummary(
    Guid Id,
    string Email,
    string? DisplayName,
    string VerificationLevel,
    bool EmailProven,
    IReadOnlyList<string> Roles,
    int PasskeyCount,
    DateTimeOffset CreatedAt,
    bool RegistrationComplete,
    IReadOnlyList<string> ActiveStaffRoles,
    bool AwaitingActivation,
    bool HasPositionConsent = false,
    bool StaffAccount = false,
    MpOffer? MpOffer = null,
    MpLinkState? Mp = null,
    bool TermsRequired = false,
    bool PasskeySession = false,
    bool OlderPositionConsent = false,
    bool OlderPublicProfileConsent = false,
    bool PasskeyProvesEmailChange = false,
    string? PasskeyChange = null,
    bool InvitationNeeded = false,
    bool NameConfirmed = false,
    bool IdentityInvited = false);

/// <summary>
/// A sign-in's outcome: <paramref name="AccountChanged"/> when the browser was signed in to another account, whose session
/// ended with this sign-in.
/// </summary>
public sealed record SignInOutcome(bool AccountChanged);

/// <summary>
/// The outcome of asking for a code (design 6.2): <paramref name="SignedIn"/> only on a trial site without email
/// (<c>Registration:WithoutEmail</c>), with <paramref name="AccountChanged"/> as for a sign-in.
/// </summary>
public sealed record CodeRequestOutcome(bool SignedIn, bool AccountChanged);

/// <summary>
/// Design 8.5.1: the account's proven address is this MP's official address and the account is not linked yet; it is
/// offered "Perimti profilį". Only the account's own answer says so.
/// </summary>
public sealed record MpOffer(string Slug, string FirstName, string LastName);

/// <summary>
/// Design 8.5.4: the MP the account is linked to, in which part (<c>mp</c> or <c>office</c>), and whether this session may
/// speak for the MP (a passkey session).
/// </summary>
public sealed record MpLinkState(string Slug, string FirstName, string LastName, string Part, bool MayWrite);

/// <summary>An MP whose profile is taken over (design 8.5.2), as the administrators' list holds one: the Seimas person number and since when.</summary>
public sealed record LinkedMp(long SeimasPersonId, DateTimeOffset Since);

/// <summary>An office member as the MP's account sees them (design 8.5.3): the display name and since when. Nobody else does.</summary>
public sealed record OfficeMember(Guid Id, string? DisplayName, DateTimeOffset Since);

/// <summary>The MP's office: its members and how many it may have.</summary>
public sealed record MpOffice(IReadOnlyList<OfficeMember> Members, int Limit);

/// <summary>
/// An office member's one-time invitation, shown once: its code (the secret after the link's <c>#</c>, also typed on the page,
/// design 8.5.3), when it stops working, and whether the site emailed it (owner, 2026-11-17).
/// </summary>
public sealed record OfficeInvitation(string Token, DateTimeOffset ExpiresAt, bool Emailed = false);

/// <summary>
/// For the pages (design 8.26.5): whether the accounts hold the demonstration's invented members (addresses
/// <c>demo.…@pavyzdys.test</c>, written only by the demonstration data, <c>src/Lt2.DemoData</c>, through the migrator), so every page says that members'
/// activity is invented. Read from the data, not from a setting someone could forget.
/// </summary>
public interface IInventedMembersNotice
{
    /// <summary>True while any invented demonstration member exists; cached for a minute.</summary>
    Task<bool> HoldsInventedMembersAsync(CancellationToken cancellationToken);
}

/// <summary>How many members there are (design 8.26.1, "Registruoti dalyviai"): one number for everybody, nobody in it.</summary>
/// <param name="Members">Accounts whose registration is completed; one still waiting for completion is not counted.</param>
/// <param name="JoinedSince">Of those, the ones that completed it at or after the moment asked for.</param>
public sealed record MemberCounts(int Members, int JoinedSince);

/// <summary>For the statistics page (design 8.26.1): the number of members, today.</summary>
public interface IMemberCounts
{
    /// <summary>The members, and of them those who became members at or after <paramref name="since"/>.</summary>
    Task<MemberCounts> CountAsync(DateTimeOffset since, CancellationToken cancellationToken);
}

/// <summary>
/// MPs on the platform (design 8.5.1 to 8.5.4): the take-over of a profile through a link to the official address and a new
/// passkey, the office, giving the profile up, an administrator's end of a link. Every request that speaks for an MP reads
/// the link and the session from the database. Who is linked to which MP and who the office members are is never public.
/// </summary>
public interface IPoliticians
{
    /// <summary>
    /// "Perimti profilį": sends a take-over link to the account's own address when it is the official address of the MP
    /// <paramref name="slug"/>; a new link replaces the old one; at most three a day per MP. Also replaces a lost passkey.
    /// </summary>
    Task<Result<Unit>> ClaimAsync(ClaimsPrincipal user, string slug, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction: checks the link's token and that the address is still the MP's official address, stores the new
    /// passkey, removes the account's other passkeys and their sessions, links the account and withdraws its sides; audited,
    /// the official address told. The session then becomes a passkey session.
    /// </summary>
    Task<Result<MpLinkState>> TakeOverAsync(ClaimsPrincipal user, string token, string credentialJson, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.5.2: the take-over link sent with a registration to an official address signs its pending account in, under a new
    /// session key; the link proves the address as a code does and stays for the take-over. Every link that does not work, and an
    /// account that is not pending, gets the one answer <c>mp.link-invalid</c>.
    /// </summary>
    Task<Result<SignInOutcome>> SignInWithRegistrationLinkAsync(string token, CancellationToken cancellationToken);

    /// <summary>The MP's account gives the profile up; an office member leaves. A passkey session.</summary>
    Task<Result<Unit>> EndOwnAsync(ClaimsPrincipal user, string? ipHash, CancellationToken cancellationToken);

    /// <summary>The office members, for the MP's account only.</summary>
    Task<Result<MpOffice>> OfficeAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>
    /// A one-time invitation for an office member (seven days), made by the MP's account in a passkey session; emailed by the site
    /// to <paramref name="email"/> when one is given (owner, 2026-11-17), the address kept only in the outbox row.
    /// </summary>
    Task<Result<OfficeInvitation>> InviteOfficeMemberAsync(ClaimsPrincipal user, string? email, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// A member accepts an office invitation and becomes an office member of that MP (design 8.5.3): in a passkey session, or
    /// (owner, 2026-11-17) in a code session with <paramref name="newPasskey"/> (a passkey made now, stored in the same
    /// transaction) or <paramref name="passkey"/> (an assertion with one of the account's passkeys); the session then becomes
    /// a passkey session under a new key.
    /// </summary>
    Task<Result<MpLinkState>> AcceptOfficeInvitationAsync(ClaimsPrincipal user, string token, string? newPasskey, string? passkey, string? ipHash, CancellationToken cancellationToken);

    /// <summary>The MP's account removes an office member, in a passkey session.</summary>
    Task<Result<Unit>> RemoveOfficeMemberAsync(ClaimsPrincipal user, Guid memberId, string? ipHash, CancellationToken cancellationToken);

    /// <summary>An administrator ends an MP's link with a statement (the caller checks the fresh confirmation).</summary>
    Task<Result<Unit>> EndByAdministratorAsync(string slug, string statement, StaffActor administrator, CancellationToken cancellationToken);

    /// <summary>
    /// The administrators' list (design 8.5.2): every MP whose profile is taken over now (an open MP link), with the Seimas person number
    /// and since when, oldest first. Nothing of the account.
    /// </summary>
    Task<IReadOnlyList<LinkedMp>> LinkedAsync(CancellationToken cancellationToken);

    /// <summary>The public trace (design 8.5.2): of the given MPs, those whose profile is taken over, and since when.</summary>
    Task<IReadOnlyDictionary<long, DateTimeOffset>> TakenOverAsync(IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken);

    /// <summary>
    /// Whom the signed-in account speaks for (design 8.5.4, 8.5.5), read from the database on every call: the MP's Seimas person
    /// number, in which part, and whether this session may write (a passkey session). Null for an account without an open link.
    /// </summary>
    Task<MpSpeaker?> SpeakerAsync(ClaimsPrincipal user, CancellationToken cancellationToken);
}

/// <summary>
/// The account speaking for an MP (design 8.5.4): who it is, for which MP (the Seimas person number), as the MP's own account
/// (<c>mp</c>) or an office member (<c>office</c>), and whether this session may write. Only the host sees it; no public answer
/// or log names the account.
/// </summary>
public sealed record MpSpeaker(Guid UserId, long SeimasPersonId, string Part, bool MayWrite);

/// <summary>
/// What the current session may do as staff (design 6.2): the staff roles that work in it (only when signed in with the
/// account's staff passkey, after activation) and whether a passkey confirmation is fresh (the last ten minutes).
/// </summary>
public sealed record StaffSession(IReadOnlyList<string> ActiveRoles, bool RecentlyConfirmed)
{
    public static readonly StaffSession None = new([], false);

    public bool Has(params string[] roles) => ActiveRoles.Any(roles.Contains);
}

/// <summary>
/// What the menu of a signed-in page offers this session (design 8.21), and the person's own name for its button.
/// </summary>
/// <param name="StaffRoles">The staff roles that work in this session (<see cref="StaffSession.ActiveRoles"/>).</param>
/// <param name="StaffKeyNeeded">The account has an activated staff role, but this session is not a staff session.</param>
/// <param name="SpeaksForMp">The account is an MP's or an MP's office member's (an open link, design 8.5.4).</param>
/// <param name="TermsRequired">The terms of use in force are not accepted yet (design 8.22.2).</param>
/// <param name="Name">The display name, or the address while there is none; null for an account that is no more.</param>
public sealed record SessionMenu(IReadOnlyList<string> StaffRoles, bool StaffKeyNeeded, bool SpeaksForMp, bool TermsRequired, string? Name)
{
    public static readonly SessionMenu Plain = new([], false, false, false, null);
}

/// <summary>Who performs an administrative action, for the audit log.</summary>
/// <param name="UserId"><c>null</c> for the server itself (the migrator).</param>
/// <param name="Role">The role acted in, for example <c>administrator</c> or <c>system</c>.</param>
/// <param name="IpHash">Keyed hash of the client address, never the address.</param>
public sealed record Actor(Guid? UserId, string Role, string? IpHash = null)
{
    public static readonly Actor Server = new(null, "system");
}

/// <summary>A role grant: the one-time activation code, shown once and never stored in plain text.</summary>
public sealed record RoleGrant(string ActivationCode, DateTimeOffset ExpiresAt);

/// <summary>
/// Staff role administration (design 6.2): grants with a one-time activation code, and resets. Used by the
/// administrator API and by the migrator for the first administrator.
/// </summary>
public interface IIdentityAdministration
{
    /// <summary>
    /// Gives the account with this address a staff role, inactive until the returned code is used in a passkey session.
    /// Fails with <c>account.not-found</c> for an unknown or pending account.
    /// </summary>
    Task<Result<RoleGrant>> GrantRoleAsync(string email, string role, Actor actor, CancellationToken cancellationToken);

    /// <summary>Removes the account's passkeys; its staff roles stay inactive until a new activation code is used.</summary>
    Task<Result<Unit>> ResetAccountAsync(string email, Actor actor, CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.3, the full lock: in one transaction every session of the account ends and no sign-in works until it is unlocked,
    /// its public profile is not shown and its follows send nothing; its texts stay. Audited with the statement (no address); the
    /// person gets one email with it and <paramref name="contact"/>. The caller checks the administrator and the fresh confirmation.
    /// <c>statement.required</c>, <c>account.not-found</c>, <c>account.lock-self</c>, <c>account.lock-staff</c> (it holds an active staff
    /// role: remove the role first), <c>account.locked</c> (already).
    /// </summary>
    Task<Result<Unit>> LockAccountAsync(string email, string statement, StaffActor administrator, string? contact, CancellationToken cancellationToken);

    /// <summary>Unlocks the account, with a statement; audited; one email. <c>account.not-locked</c> when it is not locked.</summary>
    Task<Result<Unit>> UnlockAccountAsync(string email, string statement, StaffActor administrator, string? contact, CancellationToken cancellationToken);

    /// <summary>
    /// The full lock (as <see cref="LockAccountAsync"/>) of the account whose id the host found from an item its person wrote
    /// (design 8.3); the address is read here only to send the notice, never returned. Also <c>account.not-found</c> for an id no
    /// completed account holds.
    /// </summary>
    Task<Result<Unit>> LockAccountByIdAsync(Guid userId, string statement, StaffActor administrator, string? contact, CancellationToken cancellationToken);

    /// <summary>Unlocks the account by its id (from <see cref="LockedAccountsAsync"/>), with a statement; audited; one email.</summary>
    Task<Result<Unit>> UnlockAccountByIdAsync(Guid userId, string statement, StaffActor administrator, string? contact, CancellationToken cancellationToken);

    /// <summary>The locked accounts, newest lock first: id, display name, when, the statement. Never the address.</summary>
    Task<IReadOnlyList<LockedAccount>> LockedAccountsAsync(CancellationToken cancellationToken);
}

/// <summary>A locked account for the administrators (design 8.3): never its address.</summary>
public sealed record LockedAccount(Guid UserId, string? DisplayName, DateTimeOffset LockedAt, string? Statement);

/// <summary>One signed-in browser.</summary>
public sealed record SessionSummary(
    Guid Id,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    string? Device,
    string Method,
    bool IsCurrent);

/// <summary>
/// A browser known to the account (design 8.20.2): the browser and system it said when it last signed in, when it first and
/// last signed in, and whether it is the browser asking. Never the cookie or its hash.
/// </summary>
public sealed record KnownBrowserSummary(Guid Id, string? Label, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt, bool IsCurrent);

/// <summary>
/// The Identity module's public interface. Operations that sign in or out act on the current HTTP context.
/// No operation reveals whether an email address is registered (design 6.2).
/// </summary>
public interface IIdentityModule
{
    /// <summary>
    /// The one request of signing in and registering: emails a code to the address, making a pending account for a new one. The
    /// answer never says which it was; a missing or wrong proof of work (<c>bot-check.failed</c>, design 6.4) is refused first.
    /// </summary>
    Task<Result<CodeRequestOutcome>> RequestSignInCodeAsync(CodeRequest request, CancellationToken cancellationToken);

    /// <summary>Whether registering needs an invitation now (<c>Registration:RequireInvitation</c>, design 6.2).</summary>
    Task<bool> RegistrationNeedsInvitationAsync(CancellationToken cancellationToken);

    /// <summary>Completes the signed-in person's pending registration and makes the account a member.</summary>
    Task<Result<Unit>> CompleteRegistrationAsync(ClaimsPrincipal user, RegistrationCompletion completion, CancellationToken cancellationToken);

    /// <summary>A new proof-of-work challenge (design 6.4), or null while <c>BotCheck:Enabled</c> is off.</summary>
    Task<BotChallenge?> NewBotChallengeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Signs in with the emailed code under a new session key. A browser signed in to another account ends that session, as
    /// by signing out, and the outcome says so (<see cref="SignInOutcome.AccountChanged"/>).
    /// </summary>
    Task<Result<SignInOutcome>> SignInWithCodeAsync(string email, string code, CancellationToken cancellationToken);

    Task SignOutAsync();

    Task<Result<string>> GetPasskeyCreationOptionsAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a passkey. On an account with an active staff role this needs a staff-passkey session with a fresh
    /// confirmation. The person is told by email.
    /// </summary>
    Task<Result<Unit>> AddPasskeyAsync(ClaimsPrincipal user, string credentialJson, string? name, string? ipHash, CancellationToken cancellationToken);

    /// <summary>A fresh passkey confirmation for the current staff-passkey session (the ten-minute rule).</summary>
    Task<Result<Unit>> ConfirmPasskeyAsync(ClaimsPrincipal user, string credentialJson, CancellationToken cancellationToken);

    /// <summary>
    /// Design 6.2: the signed-in account's code session becomes a staff session by an assertion with the account's own staff
    /// passkey, under a new session key (the old session ends); refused with <c>passkey.staff-required</c> for any other
    /// passkey or an account without an activated staff role, changing nothing. Audited; no email.
    /// </summary>
    Task<Result<Unit>> StartStaffSessionAsync(ClaimsPrincipal user, string credentialJson, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// Uses a role activation code in the current passkey session: that passkey becomes the staff passkey and every
    /// other passkey on the account is removed.
    /// </summary>
    Task<Result<Unit>> ActivateRoleAsync(ClaimsPrincipal user, string code, string? ipHash, CancellationToken cancellationToken);

    /// <summary>What the current session may do as staff; checked on every staff request.</summary>
    Task<StaffSession> GetStaffSessionAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>
    /// What the menu offers this session (design 8.21), read for every page of a signed-in session in the same one statement as
    /// <see cref="GetStaffSessionAsync"/>.
    /// </summary>
    Task<SessionMenu> GetSessionMenuAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    Task<Result<string>> GetPasskeyRequestOptionsAsync(CancellationToken cancellationToken);

    /// <summary>Signs in with a passkey under a new session key; as <see cref="SignInWithCodeAsync"/> for a browser signed in to another account.</summary>
    Task<Result<SignInOutcome>> SignInWithPasskeyAsync(string credentialJson, CancellationToken cancellationToken);

    /// <summary>
    /// The signed-in account's session becomes a passkey session by an assertion with one of its own passkeys, under a new
    /// session key (the old session ends); a staff session too when it is the account's staff passkey. Another account's
    /// passkey is refused with <c>passkey.other-account</c>, an assertion that fails with <c>passkey.invalid</c>, changing
    /// nothing. Audited; no email.
    /// </summary>
    Task<Result<Unit>> StartPasskeySessionAsync(ClaimsPrincipal user, string credentialJson, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// The signed-in account. <paramref name="withMp"/>: also the MP offer or link (design 8.5.4), for the browser's own
    /// <c>GET /me</c> only; a page rendered on the server never shows them, so it does not ask.
    /// </summary>
    Task<Result<AccountSummary>> GetAccountAsync(ClaimsPrincipal user, bool withMp, CancellationToken cancellationToken);

    Task<IReadOnlyList<SessionSummary>> GetSessionsAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    Task<Result<Unit>> EndSessionAsync(ClaimsPrincipal user, Guid sessionId, CancellationToken cancellationToken);

    /// <summary>The signed-in person's known browsers (design 8.20.2), last seen first.</summary>
    Task<Result<IReadOnlyList<KnownBrowserSummary>>> GetKnownBrowsersAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>"Pamiršti": the browser becomes a stranger to the account again (design 8.20.2); <c>known-browser.not-found</c>.</summary>
    Task<Result<Unit>> ForgetKnownBrowserAsync(ClaimsPrincipal user, Guid id, CancellationToken cancellationToken);

    /// <summary>Records the explicit consent to store positions against the text version in force (design 6.5).</summary>
    Task<Result<Unit>> GivePositionConsentAsync(ClaimsPrincipal user, string textVersion, CancellationToken cancellationToken);

    /// <summary>
    /// Accepts the terms of use (design 8.22.2) for a member, against the version in force only (<c>terms.version</c>
    /// otherwise); accepting a version already accepted changes nothing.
    /// </summary>
    Task<Result<Unit>> AcceptTermsAsync(ClaimsPrincipal user, string textVersion, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the signed-in account is a member who must accept the terms in force before writing (design 8.22.2), read from
    /// the database: false for a visitor and for a pending account (which accepts them when completing its registration).
    /// </summary>
    Task<bool> TermsRequiredAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>Withdraws the consent and, in the same transaction, deletes every position of the person (design 6.5).</summary>
    Task<Result<Unit>> WithdrawPositionConsentAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>The party no longer shown: <c>party-public</c> withdrawn at once (open behind the terms, design 8.22.2).</summary>
    Task<Result<Unit>> HidePartyAsync(ClaimsPrincipal user, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// The party support withdrawn (design 5.2): the party removed, its consent withdrawn and the party no longer shown; open
    /// behind the terms (design 8.22.2). Giving one is the "Profilis" form's (<see cref="IMemberProfiles.SaveAsync"/>).
    /// </summary>
    Task<Result<Unit>> WithdrawPartySupportAsync(ClaimsPrincipal user, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// Design 6.2, changing the email address: a code to the address in use, the proof a code session gives (the account's code
    /// like any other, with the sign-in code's limits). Refused where a code proves nothing: a staff account
    /// (<c>passkey.staff-required</c>, <c>passkey.confirmation-required</c>) and the MP's own account (<c>mp.passkey-required</c>).
    /// </summary>
    Task<Result<Unit>> SendEmailProofCodeAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>
    /// The new address, with the proof: a passkey session, or <paramref name="proofCode"/> sent to the address in use
    /// (<c>email.proof-required</c> without it, <c>auth.code-invalid</c> on <c>proofCode</c> for a wrong one). Refused for an address
    /// that is no address (<c>email.invalid</c>), a disposable one (<c>email.disposable</c>) or the one in use (<c>email.same</c>).
    /// Otherwise the same answer whatever the address: a code goes to it, or another member's account holding it is told.
    /// </summary>
    Task<Result<Unit>> ChangeEmailAsync(ClaimsPrincipal user, string email, string? proofCode, CancellationToken cancellationToken);

    /// <summary>
    /// The code from the new address, in the session that asked: the account moves to it (<c>auth.code-invalid</c> otherwise), its
    /// other sessions end and this one goes on under a new key; the old address gets the link back. Answers the new address.
    /// </summary>
    Task<Result<string>> ConfirmEmailChangeAsync(ClaimsPrincipal user, string code, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// The old address's link (design 6.2): puts it back and ends every session of the account, without a session; one answer,
    /// <c>email.restore-invalid</c>, for a link that cannot.
    /// </summary>
    Task<Result<Unit>> RestoreEmailAsync(string token, string? ipHash, CancellationToken cancellationToken);

    /// <summary>Everything the person gave (design 6.5), their own data only.</summary>
    Task<Result<object>> ExportAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>Deletes the account and everything the person gave (design 6.5), and signs out.</summary>
    Task<Result<Unit>> DeleteAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken);
}

/// <summary>
/// Whether confirming one's identity (design 6.2) is offered here, and whether and when the caller confirmed theirs.
/// <paramref name="Invented"/>: the site's provider is the invented one of a trial site; <paramref name="ByAdministrator"/>: an
/// administrator confirmed it by hand; <paramref name="OnlyByAdministrator"/>: confirming is on without a provider, so an
/// administrator who sees the person's document is the one way; <paramref name="Counting"/>: confirming is switched on, so confirmed
/// persons are counted at night (design 6.6); <paramref name="NameOffered"/>: who confirms at the provider may take their name from it
/// (design 6.2, "Confirmed name"); <paramref name="NameShown"/>: the caller's name is such a one and is marked now;
/// <paramref name="NameTaken"/>: it is such a one, also while no name is marked.
/// </summary>
public sealed record IdentityConfirmation(
    bool Offered, DateTimeOffset? ConfirmedAt, bool Invented, bool ByAdministrator, bool OnlyByAdministrator, bool Counting, bool NameOffered, bool NameShown, bool NameTaken);

/// <summary>
/// What the provider's answer proved: the purpose it was started for (<see cref="Lt2.Vocabulary.IdentityPurposes"/>), and whether the confirmed name became
/// the display name; null when the person had not asked for that.
/// </summary>
public sealed record IdentityProof(string Purpose, bool? NameConfirmed = null);

/// <summary>
/// Whether the session may speak for an organisation (design 6.2): <paramref name="Refusal"/> is one of
/// <see cref="Lt2.Vocabulary.RepresentativeCodes"/> or null; <paramref name="From"/> the day the requirement holds from, null when none
/// is set; <paramref name="InForce"/> that it has come.
/// </summary>
public sealed record RepresentativeStanding(string? Refusal, DateOnly? From, bool InForce);

/// <summary>
/// The requirement on people who speak for an organisation (design 6.2, owner 2026-12-24): a confirmed identity and a passkey session,
/// from the day an administrator set. Read from the database per request; who represents which organisation is the Appeals module's.
/// </summary>
public interface IRepresentatives
{
    Task<RepresentativeStanding> StandingAsync(ClaimsPrincipal user, CancellationToken cancellationToken);
}

/// <summary>
/// Confirming one's identity (design 6.2), which only speaking for an organisation may need: at the provider with Smart-ID or
/// Mobile-ID, on one account only, or by an administrator who saw the person's document; never under 18 (<c>identity.underage</c>).
/// Codes: <c>identity.unavailable</c> (not offered), <c>identity.confirmed-already</c>, <c>identity.limit</c> (the day's starts are used up), <c>identity.attempt-invalid</c> (unknown, used, expired or another session's), <c>identity.not-confirmed</c> (the
/// provider did not confirm), <c>identity.other-account</c> (the person is confirmed on another account).
/// </summary>
public interface IIdentityConfirmation
{
    Task<Result<IdentityConfirmation>> MineAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>
    /// The provider's page to send the person to; it returns them to <paramref name="returnAddress"/>. <paramref name="purpose"/>:
    /// <c>confirm</c>, or <c>passkey</c> to show that the confirmed person is here and replace a representative's lost passkey
    /// (<c>identity.nothing-to-prove</c> where the passkeys are not locked, <c>identity.confirm-first</c> without a confirmation).
    /// <paramref name="withName"/>: the person asked that their name be taken from the provider and shown (<c>confirm</c> only; <c>identity.name-unavailable</c>
    /// while the site does not offer it, <c>writing.restricted</c> to a restricted member); without it the provider is not asked for the name.
    /// </summary>
    Task<Result<Uri>> StartAsync(ClaimsPrincipal user, string purpose, bool withName, string returnAddress, CancellationToken cancellationToken);

    /// <summary>
    /// What the provider returned with, in the session that started: the person is confirmed. The personal code is read, hashed and
    /// dropped here; it is stored and logged nowhere. Answers what the attempt was for (<see cref="Lt2.Vocabulary.IdentityPurposes"/>);
    /// for a passkey, somebody else than the account's confirmed person is refused (<c>identity.other-person</c>).
    /// </summary>
    Task<Result<IdentityProof>> CompleteAsync(ClaimsPrincipal user, string state, string code, string returnAddress, string? ipHash, CancellationToken cancellationToken);

    /// <summary>Removes the confirmation and its hash; nothing to remove is no refusal.</summary>
    Task<Result<Unit>> RemoveAsync(ClaimsPrincipal user, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// An administrator confirms the person of the account with this address, having seen their document: the personal code (on a
    /// trial site the invented person's number) is checked, hashed and dropped, as the provider's is. Needs the setting, not a
    /// provider. The person is told by email. Codes: <c>account.not-found</c>, <c>identity.code-invalid</c>, <c>identity.underage</c>,
    /// <c>identity.account-confirmed</c>, <c>identity.other-account</c>, <c>identity.unavailable</c>.
    /// </summary>
    Task<Result<Unit>> ConfirmByHandAsync(string email, string personalCode, StaffActor administrator, CancellationToken cancellationToken);

    /// <summary>
    /// Takes back a confirmation an administrator made, and only such a one (<c>identity.not-by-hand</c>): the person's own is theirs.
    /// The person is told by email.
    /// </summary>
    Task<Result<Unit>> RemoveByHandAsync(string email, StaffActor administrator, CancellationToken cancellationToken);

    /// <summary>
    /// An administrator who saw the person's document gives them a one-time code for replacing a lost passkey, when the personal code
    /// is that of the account's confirmed person (<c>identity.other-person</c>, <c>identity.account-not-confirmed</c> otherwise). Shown
    /// once, good for a day; a new one replaces the old.
    /// </summary>
    Task<Result<string>> PasskeyCodeByHandAsync(string email, string personalCode, StaffActor administrator, CancellationToken cancellationToken);

    /// <summary>The administrator's code, typed by the member it was made for: this session may replace the passkey (<c>identity.passkey-code-invalid</c> otherwise).</summary>
    Task<Result<Unit>> UsePasskeyCodeAsync(ClaimsPrincipal user, string code, CancellationToken cancellationToken);
}

/// <summary>Housekeeping run by the worker.</summary>
/// <summary>The worker's daily monthly emails of the pledges (design 8.30.4).</summary>
public interface IPledgeMonthly
{
    /// <summary>
    /// Emails the ask to pay, with the Paysera link, to each monthly pledge with something still to come whose last such email
    /// went a month ago or more, on a campaign whose pay link went out (open) or that closed reached; answers how many went.
    /// </summary>
    Task<int> SendAsync(CancellationToken cancellationToken);
}

public interface IIdentityMaintenance
{
    /// <summary>
    /// Deletes sign-in codes older than a day, expired sessions, known browsers not seen for a year (design 8.20.2), and
    /// accounts still pending after the configured number of days; returns how many rows went.
    /// </summary>
    Task<int> PurgeExpiredAsync(CancellationToken cancellationToken);
}

/// <summary>A member's own invitation code (design 6.2): the code, how many completed registration with their codes, and whether it is on.</summary>
/// <param name="Usable">The code would let a registration through now: on, not replaced, not used up (design 8.11.5).</param>
/// <param name="Needed">Registering needs an invitation now, so the form has a field to type the code in.</param>
public sealed record MyInvitation(string Code, int Completed, bool On, bool Usable = true, bool Needed = true);

public sealed record InvitationDay(DateOnly Day, int Completed);

/// <summary>
/// One code for administrators: a team code by its code, a personal code by its member's display name (null once deleted),
/// an organisation's code by <paramref name="OrganisationId"/> (the host names it). <paramref name="On"/> is the
/// administrator's switch; <paramref name="OrganisationOff"/> is <c>blocked</c> or <c>closed</c> while the organisation is.
/// </summary>
public sealed record InvitationCodeStats(
    Guid Id, string Kind, string? Label, int Completed, bool On, bool Replaced, IReadOnlyList<InvitationDay> Days, Guid? OrganisationId = null, string? OrganisationOff = null);

/// <summary>Registrations completed at one level: 1 by team codes, 2 by codes of level-1 people, and so on.</summary>
public sealed record InvitationLevel(int Level, int Completed);

/// <summary>
/// One team code in the administrators' full list (design 6.2): its code, registrations completed with it, uses left,
/// expiry, when it was made, the administrator's switch, and whether it lets a registration through now.
/// </summary>
public sealed record TeamCode(
    Guid Id, string Code, int Completed, int UsesLeft, DateTimeOffset? ExpiresAt, DateTimeOffset CreatedAt, bool On, bool Usable);

/// <summary>
/// The administrators' numbers (design 6.2): per day, per code, per level, and every team code (usable ones first).
/// Never who invited whom.
/// </summary>
public sealed record InvitationStats(
    DateOnly From,
    DateOnly To,
    int Total,
    IReadOnlyList<InvitationDay> Days,
    IReadOnlyList<InvitationCodeStats> Codes,
    IReadOnlyList<InvitationLevel> Levels,
    int WithoutCode,
    IReadOnlyList<TeamCode> TeamCodes);

/// <summary>Personal invitation codes and the administrators' numbers (design 6.2).</summary>
public interface IInvitations
{
    /// <summary>The member's own code, made when first needed.</summary>
    Task<Result<MyInvitation>> MineAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>A new code; the old one stops working; the count carries over. Not while an administrator has it switched off.</summary>
    Task<Result<MyInvitation>> ReplaceAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The last <paramref name="days"/> days; <paramref name="code"/> narrows the codes to one typed code.</summary>
    Task<InvitationStats> StatsAsync(int days, string? code, CancellationToken cancellationToken);

    /// <summary>An administrator switches a code off or on again, with a statement; audited.</summary>
    Task<Result<Unit>> SwitchAsync(Guid invitationId, bool on, string statement, Guid adminUserId, string role, string? ipHash, CancellationToken cancellationToken);
}

/// <summary>
/// An organisation's invitation code as its representatives see it (design 8.14.14, stage B): the code (null while none was
/// made), one number (everyone who completed registration with its codes), whether it lets a registration through now,
/// whether an administrator has it on, and whether it is off with its organisation (blocked or closed).
/// </summary>
public sealed record OrganisationInvitation(string? Code, int Completed, bool Usable, bool On, bool OffWithOrganisation);

/// <summary>
/// Organisations' invitation codes (design 8.14.14, stage B). The caller (the host) has checked with the Appeals module that
/// the person represents the organisation and whether it is active; this module knows only the organisation's id.
/// </summary>
public interface IOrganisationInvitations
{
    /// <summary>
    /// The organisation's current code, made when first asked for while it is active, at the level a personal code of
    /// <paramref name="requestedByUserId"/> would have; nothing of that person is kept on it.
    /// </summary>
    Task<Result<OrganisationInvitation>> ForOrganisationAsync(Guid organisationId, bool active, Guid requestedByUserId, CancellationToken cancellationToken);

    /// <summary>
    /// A new code; the old one stops working; the count carries over. Not while the organisation is not active
    /// (<c>invitation.organisation-inactive</c>) or an administrator has the code switched off (<c>invitation.organisation-switched-off</c>).
    /// </summary>
    Task<Result<OrganisationInvitation>> ReplaceAsync(Guid organisationId, bool active, CancellationToken cancellationToken);
}

/// <summary>
/// The "Profilis" form's state (design 8.28.5): the display name; "Apie mane", whether a moderator hid it (with the statement);
/// the public id while "Viešas profilis" is on and the consent text's version in force; <c>Texts:MaxLength</c>; the party
/// supported (private, design 5.2) and whether it is shown on the public profile (design 8.25.9: the consent
/// <c>party-public</c> in force while the profile is public); whether the member has supported and ticked "Rodyti „Rėmėjas“"
/// (design 8.25.10); whether the display name is a confirmed one and marked now (design 6.2).
/// </summary>
public sealed record MyProfileState(
    string? DisplayName, string? About, bool AboutHidden, string? AboutHiddenStatement, string? ProfileId, DateTimeOffset? PublicSince, string ConsentVersion,
    int TextMaxLength, string? Address, string? Party, bool PartyPublic, bool Supporter = false, bool SupporterShown = false, bool NameConfirmed = false)
{
    /// <summary>"Leisti mane paminėti" is ticked (design 8.36); it counts only while the profile is public.</summary>
    public bool Mentions { get; init; } = true;
}

/// <summary>
/// The whole "Profilis" form (design 8.28.5), saved whole or not at all: the display name, "Apie mane", "Viešas profilis" with
/// the version of the consent text the form showed, the party with its explicit consent, and "Rodyti viešame profilyje" with
/// the version of its text, and "Rodyti „Rėmėjas“" (design 8.25.10). An unticked box withdraws its consent.
/// </summary>
public sealed record ProfileForm(
    string? DisplayName, string? About, bool Public, string? PublicConsentVersion, string? Party, bool PartyConsent, bool PartyPublic, string? PartyPublicConsentVersion,
    bool SupporterShown = false, ProfileFormOpened? Opened = null)
{
    /// <summary>"Leisti mane paminėti" (design 8.36).</summary>
    public bool Mentions { get; init; } = true;
}

/// <summary>What the form was filled with when its page opened (design 8.28.5): a part sent as it was then was not touched.</summary>
public sealed record ProfileFormOpened(string? DisplayName, bool NameConfirmed, string? About, bool Public, string? Party, bool PartyPublic, bool SupporterShown)
{
    public bool Mentions { get; init; } = true;
}

/// <summary>A report of a profile as the moderators see it: never who reported.</summary>
public sealed record ProfileReportInfo(Guid Id, string Ground, string? Text, DateTimeOffset CreatedAt);

/// <summary>
/// A profile for the moderators (design 8.25.6): reported, or with "Apie mane" hidden. <paramref name="Id"/> is an opaque key
/// for the moderators' actions; no address, side, follow or party.
/// </summary>
public sealed record ProfileModerationItem(
    Guid Id, string? ProfileId, string? DisplayName, string? About, DateTimeOffset? HiddenAt, string? HiddenStatement, bool Restorable, IReadOnlyList<ProfileReportInfo> Reports);

/// <summary>How many profiles the moderators' lists hold (design 8.3, the tabs' counts): with an open report, and with "Apie mane" hidden; each by its own query with its list's filter.</summary>
public sealed record ProfileModerationCounts(int Reported, int Hidden);

/// <summary>Public profiles: the person's own form (design 8.25), reports and moderation (design 8.25.6).</summary>
public interface IMemberProfiles
{
    Task<Result<MyProfileState>> MineAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>
    /// Saves the whole "Profilis" form (design 8.28.5) in one transaction, or nothing: every changed part is checked first and
    /// every refusal is answered at once, each with its field (<see cref="Error.Refusals"/>): <c>display-name.too-long</c>,
    /// <c>about.too-long</c>, <c>about.personal-code</c>, <c>writing.restricted</c> (a changed name or text),
    /// <c>profile.consent-outdated</c>, <c>profile.name-required</c>, <c>party.unknown</c> (not one of
    /// <paramref name="parties"/>), <c>party.consent-required</c>, <c>party.consent-outdated</c>, <c>party.none</c>,
    /// <c>party.changed</c> (the party's box ticked beside another party than the one held now), <c>party.profile-off</c>, <c>mp.takes-no-part</c>, <c>supporter.none</c>. An unchanged part is not checked, written or audited.
    /// </summary>
    Task<Result<MyProfileState>> SaveAsync(ClaimsPrincipal user, ProfileForm form, IReadOnlyCollection<string> parties, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.25.1 (owner, 2026-11-19): a person whose profile is on under an earlier consent text accepts the text in force
    /// (<paramref name="textVersion"/> must be it, <c>profile.consent-outdated</c> otherwise): their earlier consents end and a
    /// <c>public-profile</c> consent to that version is recorded, audited; nothing else changes. <c>profile.not-public</c> while the
    /// profile is off; accepting what is accepted already changes nothing.
    /// </summary>
    Task<Result<Unit>> AcceptConsentAsync(ClaimsPrincipal user, string textVersion, string? ipHash, CancellationToken cancellationToken);

    /// <summary>"Viešas profilis" off and nothing else (design 8.25.1): open behind the terms (8.22.2) and under a writing restriction.</summary>
    Task<Result<MyProfileState>> SwitchOffAsync(ClaimsPrincipal user, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// A member reports a public profile: <c>member.not-found</c> for an id that is not public, <c>report.ground</c>,
    /// <c>report.too-long</c>, <c>member.required</c>; reporting again while one is open changes nothing.
    /// </summary>
    Task<Result<Unit>> ReportAsync(Guid reporterUserId, string profileId, string ground, string? text, CancellationToken cancellationToken);

    /// <summary>Profiles with open reports, then hidden texts, for the moderators.</summary>
    Task<IReadOnlyList<ProfileModerationItem>> QueueAsync(CancellationToken cancellationToken);

    /// <summary>How many profiles are reported and have "Apie mane" hidden (design 8.3), each by its own query, not by reading the list.</summary>
    Task<ProfileModerationCounts> ModerationCountsAsync(CancellationToken cancellationToken);

    /// <summary>Hides "Apie mane" with a statement emailed to the person; its open reports close; audited without the text.</summary>
    Task<Result<Unit>> HideAboutAsync(Guid id, string statement, StaffActor moderator, string? contact, CancellationToken cancellationToken);

    /// <summary>"Palikti": the open reports close and nothing changes; audited.</summary>
    Task<Result<Unit>> KeepAsync(Guid id, string? statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>Brings a hidden text back while the person has not written another; emailed; audited.</summary>
    Task<Result<Unit>> RestoreAboutAsync(Guid id, string statement, StaffActor moderator, string? contact, CancellationToken cancellationToken);
}

/// <summary>A report of a profile (design 8.25.6): its grounds are <see cref="ReportGrounds.Profile"/>.</summary>
public static class ProfileReportLimits
{
    public const int TextMaxLength = 1000;
}

/// <summary>What a member sends (design 8.10). <c>MayReply</c> decides whether the item is linked to the account at all.</summary>
public sealed record NewFeedback(string Text, string? Kind, string? PagePath, string? Browser, bool MayReply);

public sealed record FeedbackReply(DateTimeOffset At, string Text);

/// <summary>A feedback item for staff: the display name only on linked items; an unlinked item has no author.</summary>
public sealed record FeedbackInfo(
    Guid Id, string? Kind, string Text, string Status, string? Note, string? PagePath, string? Browser, DateOnly CreatedOn, bool Linked, string? DisplayName, IReadOnlyList<FeedbackReply> Replies);

/// <summary>Feedback from members to the team (design 8.10).</summary>
public interface IFeedback
{
    /// <summary>A member sends feedback; linked to the account only when they allow a reply. The per-account daily limit is the caller's.</summary>
    Task<Result<Unit>> SendAsync(Guid userId, NewFeedback feedback, CancellationToken cancellationToken);

    Task<IReadOnlyList<FeedbackInfo>> ListAsync(string? kind, string? status, CancellationToken cancellationToken);

    /// <summary>Changes an item's status and the team's note; audited with the old and new status and who did it, never a text (design 6.9).</summary>
    Task<Result<Unit>> UpdateAsync(Guid id, string status, string? note, StaffActor staff, CancellationToken cancellationToken);

    /// <summary>A reply to a linked item, sent through the outbox to the member's address; audited without its text.</summary>
    Task<Result<Unit>> ReplyAsync(Guid id, string text, StaffActor staff, CancellationToken cancellationToken);

    /// <summary>At most one notice a day to the team address with the number of new items; none when nothing is new.</summary>
    Task<int> SendNoticeAsync(string? teamAddress, CancellationToken cancellationToken);
}

/// <summary>What the feedback form suggests sending along (design 8.10): the page path only, the browser's name and version.</summary>
public static class FeedbackSuggestions
{
    public static string? PagePath(string? path) => Domain.FeedbackRules.PagePath(path);

    public static string? Browser(string? userAgent) => Domain.FeedbackRules.Browser(userAgent);
}

/// <summary>
/// A pledge campaign as the page and the administrators see it (design 8.30): never a pledge's address, only the totals.
/// <paramref name="State"/> is a <c>CampaignStates</c> value; <paramref name="Sum"/> counts monthly pledges times their months.
/// <paramref name="Received"/> is what came in without a payment code; <paramref name="ReceivedTotal"/> adds what was paid
/// against the codes; <paramref name="Outstanding"/> is what the pledges still promise beyond what they paid.
/// <paramref name="ReceivedPercent"/> and <paramref name="PledgedPercent"/> are the bar's two parts (<c>PledgeRules.Bar</c>).
/// </summary>
public sealed record PledgeCampaignInfo(
    Guid Id, string Title, string Text, int Goal, DateOnly? LastDay, string State, string? Outcome,
    long Sum, int Count, DateOnly? ClosedOn, int? Received, DateOnly? ReceivedOn, long ReceivedTotal, long Outstanding, int ReceivedPercent, int PledgedPercent,
    int GoalPercent, IReadOnlyList<PledgeMilestoneInfo> Milestones)
{
    /// <summary>Whether paying through Paysera is offered (design 8.30.5): the provider is configured.</summary>
    public bool PaysOnline { get; init; }

    /// <summary>The day the pay link first went out while the campaign was open (design 8.30.1); null before.</summary>
    public DateOnly? PayLinkSentOn { get; init; }

    /// <summary>What came in and what the pledges still promise together make the goal (<c>PledgeRules.GoalReached</c>).</summary>
    public bool GoalReached { get; init; }

    /// <summary>What the estimate is for, and what to know about the whole of it (design 8.30.1); null when not written.</summary>
    public string? EstimateTitle { get; init; }

    public string? EstimateNote { get; init; }

    /// <summary>The estimate's costs, the largest first; none when the campaign has no estimate.</summary>
    public IReadOnlyList<PledgeCostInfo> Costs { get; init; } = [];

    /// <summary>"Gauta be pažado" entry by entry, newest first; filled only for the administrators' list.</summary>
    public IReadOnlyList<PledgeReceivedInfo> ReceivedEntries { get; init; } = [];
}

/// <summary>A campaign's milestone: the sum, what it makes possible, and where it sits on the bar (whole percent).</summary>
public sealed record PledgeMilestoneInfo(int Amount, string Text, int Percent);

/// <summary>A milestone as an administrator writes it.</summary>
public sealed record PledgeStep(int Amount, string Text);

/// <summary>
/// A cost of the estimate: whole euros, once or each month (<c>PledgeKinds</c>), its whole sum, and the sum of the milestone it
/// belongs to, if any.
/// </summary>
public sealed record PledgeCostInfo(string Name, string? Note, int Amount, string Kind, int Months, long Total, int? Milestone = null);

/// <summary>
/// A cost as an administrator writes it; <paramref name="Months"/> only for a monthly one, <paramref name="Milestone"/> the sum of
/// one of the campaign's milestones or none.
/// </summary>
public sealed record PledgeCostLine(string Name, string? Note, int Amount, string Kind, int? Months, int? Milestone = null);

/// <summary>A pledge: whole euros, once or each month (<c>PledgeKinds</c>); <paramref name="Months"/> only for a monthly one.</summary>
public sealed record NewPledge(int Amount, string Kind, int? Months);

/// <summary>A member's own pledge on the current campaign.</summary>
public sealed record PledgeInfo(int Amount, string Kind, int Months, string Reference, int Paid)
{
    /// <summary>What paying through Paysera asks for now, in whole euros (<c>PaymentRules.PayNow</c>); 0 when nothing is due.</summary>
    public int PayNow => Domain.PaymentRules.PayNow(Amount, Kind, Months, Paid);
}

/// <summary>
/// An earlier campaign, closed reached, whose pledges are still kept for their payments (design 8.30.2): a member's own pledge on
/// it, or, for a visitor, <paramref name="Mine"/> null: only that some pledge can still be withdrawn there.
/// </summary>
public sealed record EarlierPledgeInfo(Guid CampaignId, string Title, DateOnly ClosedOn, PledgeInfo? Mine);

/// <summary>Where Paysera sends the payer back, and the webhook's address; all absolute.</summary>
public sealed record PaymentAddresses(string Success, string Failure, string Callback);

/// <summary>An entry of "Gauta be pažado" (design 8.30.1): the day (Vilnius), the euros, its source and an administrator's description.</summary>
public sealed record PledgeReceivedInfo(DateOnly Day, int Euros, string Source, string? Note);

/// <summary>What an administrator writes when opening or editing a campaign (design 8.30.1).</summary>
public sealed record PledgeCampaignDraft(string Title, string Text, int Goal, DateOnly? LastDay, IReadOnlyList<PledgeStep> Milestones)
{
    /// <summary>The estimate (design 8.30.1): what it is for, a note about the whole, and its costs; all optional.</summary>
    public string? EstimateTitle { get; init; }

    public string? EstimateNote { get; init; }

    public IReadOnlyList<PledgeCostLine> Costs { get; init; } = [];
}

/// <summary>
/// Pledges towards a goal (design 8.30). A member pledges in one step with the account's address; a visitor asks for a code
/// (with the bot check) and the pledge, or its withdrawal, applies once the code is typed. Every answer to a visitor is the same
/// whatever the address has. Administrators open, edit and close a campaign; closing emails every pledger and deletes the pledges.
/// </summary>
public interface IPledges
{
    /// <summary>The campaign not yet closed, or else the one closed last; null when there has never been one.</summary>
    Task<PledgeCampaignInfo?> CurrentAsync(CancellationToken cancellationToken);

    /// <summary>The member's own pledge on the current campaign (by the account's address), or null.</summary>
    Task<PledgeInfo?> MineAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// The campaigns before the current one whose pledges may still be withdrawn (closed reached), the last closed first: for a
    /// member, those with their own pledge, not yet paid in full; for a visitor (null), those that keep any pledge's address.
    /// </summary>
    Task<IReadOnlyList<EarlierPledgeInfo>> EarlierAsync(Guid? userId, CancellationToken cancellationToken);

    /// <summary>A member pledges, or replaces their pledge, on the open campaign; refused when the campaign named is not the open one.</summary>
    Task<Result<Unit>> PledgeAsMemberAsync(Guid userId, NewPledge pledge, Guid? campaignId, CancellationToken cancellationToken);

    /// <summary>A member withdraws their pledge on the campaign named (no pledge is no error); refused when none is.</summary>
    Task<Result<Unit>> WithdrawAsMemberAsync(Guid userId, Guid? campaignId, CancellationToken cancellationToken);

    /// <summary>
    /// A visitor asks for the code that applies <paramref name="pledge"/> (or, null, withdraws the address's pledge) on
    /// <paramref name="campaignId"/>: checked by the bot check first, then sent within the address's limits. A pledge that names
    /// no campaign is for the open one; a withdrawal that names none is refused. The answer is the same whether a code went or not.
    /// </summary>
    Task<Result<Unit>> RequestAsync(string email, NewPledge? pledge, Guid? campaignId, string? botCheck, CancellationToken cancellationToken);

    /// <summary>
    /// The code typed: the newest request of the address applies. One answer for every failure. The pledge's payment code, or
    /// null for a withdrawal.
    /// </summary>
    Task<Result<string?>> ConfirmAsync(string email, string code, CancellationToken cancellationToken);

    /// <summary>Every campaign, newest first, with its totals (administrators).</summary>
    Task<IReadOnlyList<PledgeCampaignInfo>> CampaignsAsync(CancellationToken cancellationToken);

    /// <summary>Opens a campaign; refused while another is not closed. Audited.</summary>
    Task<Result<Guid>> OpenAsync(PledgeCampaignDraft draft, StaffActor staff, CancellationToken cancellationToken);

    /// <summary>Edits a campaign not yet closed. Audited without the texts.</summary>
    Task<Result<Unit>> EditAsync(Guid id, PledgeCampaignDraft draft, StaffActor staff, CancellationToken cancellationToken);

    /// <summary>
    /// Closes a campaign with its outcome (<c>CampaignOutcomes</c>): every pledger is emailed (the code and the Paysera
    /// link when reached), the totals are kept, and the pledges are deleted (unreached) or kept without their addresses
    /// and accounts for the payments still to come (reached), in one transaction. Audited without the texts.
    /// </summary>
    Task<Result<Unit>> CloseAsync(Guid id, string outcome, StaffActor staff, CancellationToken cancellationToken);

    /// <summary>
    /// Adds an entry to "Gauta be pažado" at any time: <paramref name="euros"/> that came in without a pledge, with what it was
    /// (negative to correct a mistake; the total never goes below 0). Audited with the sum, not the description.
    /// </summary>
    Task<Result<Unit>> AddReceivedAsync(Guid id, int euros, string note, StaffActor staff, CancellationToken cancellationToken);

    /// <summary>
    /// Emails the ask to pay, with the code and the Paysera link, to every pledge not paid in full (at most once in 14 days
    /// each), once the goal is reached while open, or after a reached closing (design 8.30.1). Answers how many went.
    /// </summary>
    Task<Result<int>> SendPayLinkAsync(Guid id, StaffActor staff, CancellationToken cancellationToken);

    /// <summary>
    /// Starts a payment through Paysera (design 8.30.5), for anyone: with a payment code, what its pledge asks for now, in the
    /// newest campaign open or closed reached that has the code; without one, <paramref name="euros"/> as support without a pledge
    /// on the current campaign. Answers the address of Paysera's page.
    /// </summary>
    Task<Result<string>> StartPaymentAsync(string? reference, int? euros, Guid? memberId, PaymentAddresses addresses, CancellationToken cancellationToken);

    /// <summary>Whether the signed-in member's support without a pledge was paid on the current open campaign.</summary>
    Task<bool> GaveAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Whether Paysera's payment with this reference of ours was counted; null when there is no such payment.</summary>
    Task<bool?> PaymentReceivedAsync(string paymentReference, CancellationToken cancellationToken);

    /// <summary>Whether the member shows "Rėmėjas"; null when they have not supported (8.25.10). The page offers its box (owner, 2026-12-06).</summary>
    Task<bool?> SupporterShownAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Switches "Rėmėjas" on or off (8.25.10), from the box <c>/parama</c> offers after a counted payment (owner, 2026-12-06);
    /// audited <c>profile.supporter-on</c> / <c>-off</c> as from "Profilis". Switching on is refused <c>supporter.none</c> to a
    /// member who has not supported; switching off never is.
    /// </summary>
    Task<Result<Unit>> SetSupporterAsync(Guid userId, bool shown, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// Paysera's webhook (design 8.30.5): refused unless the raw body carries the client secret's signature; then each order it
    /// names that this site made is read back from Paysera and what was paid on it, beyond what was counted, is added to its
    /// pledge (or to "Gauta be pažado"), audited. A callback handled before, or naming no order of ours, changes nothing.
    /// </summary>
    Task<Result<Unit>> PaymentCallbackAsync(string? callbackId, byte[] body, string? signature, CancellationToken cancellationToken);
}
