namespace Lt2.Api.Contracts.Me;

public sealed record MeResponse
{
    public Guid Id { get; init; }

    public string Email { get; init; } = "";

    public string? DisplayName { get; init; }

    /// <summary><c>person</c> while the identity is confirmed (design 6.2), else <c>email</c> once the address is proven, else <c>none</c>.</summary>
    public string VerificationLevel { get; init; } = "";

    /// <summary>The address is proven (a code sent to it was typed), also while <see cref="VerificationLevel"/> says <c>person</c>.</summary>
    public bool EmailProven { get; init; }

    /// <summary>The display name is the one the person confirmed and asked to show, and it is marked now (design 6.2, "Confirmed name").</summary>
    public bool NameConfirmed { get; init; }

    /// <summary>The person can confirm their identity at the provider now and has not (design 6.2): "Profilis" invites them. Never for an MP's own account.</summary>
    public bool IdentityInvited { get; init; }

    public IReadOnlyList<string> Roles { get; init; } = [];

    public int PasskeyCount { get; init; }

    /// <summary>
    /// This session was signed in with a passkey still on the account (design 6.2), not by an emailed code; the office
    /// invitation's page (design 8.5.3, owner 2026-11-17) offers its one button by it.
    /// </summary>
    public bool PasskeySession { get; init; }

    /// <summary>
    /// Design 6.2 (owner, 2026-12-14): this passkey session's passkey proves an address change without a code: it was added in
    /// such a session, or at least seven days ago. A member's other sessions change the address with the code to the address in use.
    /// </summary>
    public bool PasskeyProvesEmailChange { get; init; }

    /// <summary>
    /// Design 6.2: the account speaks for an organisation and this is not a passkey session. <c>locked</c>: its passkeys do not change
    /// here until the session becomes one, or the confirmed person is shown to be here again; <c>replaces</c>: the person was, and a new
    /// passkey replaces the others. Null for everyone else. Only in the answer to the browser.
    /// </summary>
    public string? PasskeyChange { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// <c>false</c> while the account is pending (design 6.2): the address is proven but the display name and the age
    /// declaration have not been given yet. A pending account can only complete the registration, see and end its
    /// sessions, export or delete what it holds, and sign out.
    /// </summary>
    public bool RegistrationComplete { get; init; }

    /// <summary>
    /// Design 6.2: a pending account holds no invitation while registering needs one, so completing the registration asks for a code.
    /// </summary>
    public bool InvitationNeeded { get; init; }

    /// <summary>
    /// The staff roles that work in this session: only when it was signed in with the account's staff passkey, after
    /// the role was activated (design 6.2). <see cref="Roles"/> lists every role granted.
    /// </summary>
    public IReadOnlyList<string> ActiveStaffRoles { get; init; } = [];

    /// <summary>A staff role was granted and its activation code has not been used yet.</summary>
    public bool AwaitingActivation { get; init; }

    /// <summary>The explicit consent to store positions (design 6.5) is given to the text version in force.</summary>
    public bool HasPositionConsent { get; init; }

    /// <summary>
    /// Design 6.5 (owner, 2026-11-19): no consent to the positions text in force (<see cref="HasPositionConsent"/> false), but one
    /// to an older text, not withdrawn. The person's sides and marks stay stored; the account page shows the consent's part with
    /// its withdrawal, and a line to read and accept the text in force.
    /// </summary>
    public bool PositionConsentOutdated { get; init; }

    /// <summary>
    /// Design 8.25.1 (owner, 2026-11-19): the public profile is on and no consent to the text in force stands for it: it was
    /// switched on under an earlier text and stays on. "Profilis" shows one line and a way to read the text in force and accept it.
    /// Only the person's own answer says so.
    /// </summary>
    public bool PublicProfileConsentOutdated { get; init; }

    /// <summary>
    /// The account holds an activated staff role, in any session. Deleting it needs a session signed in with its staff
    /// passkey, which is when <see cref="ActiveStaffRoles"/> is not empty (design 6.9).
    /// </summary>
    public bool StaffAccount { get; init; }

    /// <summary>
    /// Design 8.5.1: the proven address is this MP's official address and the account is not linked yet ("Perimti
    /// profilį"). Only in the answer to the browser: the page the server renders holds nothing about it (design 8.5.4).
    /// </summary>
    public Mps.MpOfferResponse? MpOffer { get; init; }

    /// <summary>Design 8.5.4: the MP the account speaks for, in which part, and whether this session may write; as <see cref="MpOffer"/>.</summary>
    public Mps.MpLinkResponse? Mp { get; init; }

    /// <summary>
    /// Design 8.22.2: a member who has not accepted the terms of use in force (an account older than them, or the terms changed).
    /// Until they accept, reading, the export, deleting the account and signing out work and other writes are refused with
    /// <c>terms.required</c>, so a page shows the acceptance screen instead. Always false for a pending account, which accepts
    /// them when completing its registration.
    /// </summary>
    public bool TermsRequired { get; init; }

    /// <summary>
    /// Design 8.19.2 (owner, 2026-11-17): for an account holding a staff role (<see cref="StaffAccount"/>, whatever this session
    /// is), the prepared summary to MPs nobody approved or declined yet that goes first; null otherwise and when there is none.
    /// Only in the answer to the browser, like <see cref="MpOffer"/>: the page the server renders holds nothing about it.
    /// </summary>
    public Digests.DigestReviewNoticeResponse? DigestReview { get; init; }
}

/// <summary>The version of the terms of use the client shows and accepts (design 8.22.2); the server accepts this one only.</summary>
public static class TermsText
{
    public const string Version = "2026-11-17";

    /// <summary>The acceptance screen (design 8.22.2) and its parameter: the page to go back to afterwards.</summary>
    public const string AcceptancePage = "/taisykles/sutikimas";

    public const string BackParameter = "grizti";

    /// <summary>
    /// The acceptance screen with <paramref name="back"/> to return to: a path on this site only (one leading <c>/</c>, no
    /// <c>//</c>, no backslash); anything else is dropped and the screen goes to the front page. What the path has after its
    /// <c>#</c> (an organisation's invitation, design 6.8) stays after the <c>#</c> here too, so it is never sent to the server;
    /// the screen puts it back (<see cref="Next"/>).
    /// </summary>
    public static string AcceptanceLink(string? back)
    {
        var parts = (back ?? "").Split('#', 2);
        return Back(parts[0]) is { } path
            ? $"{AcceptancePage}?{BackParameter}={Uri.EscapeDataString(path)}{(parts.Length > 1 && parts[1].Length > 0 ? "#" + parts[1] : "")}"
            : AcceptancePage;
    }

    /// <summary>Where the acceptance screen goes on to: the page in <paramref name="back"/> with what the screen's own <paramref name="address"/> has after its <c>#</c>, or the front page.</summary>
    public static string Next(string? back, string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var hash = address.IndexOf('#', StringComparison.Ordinal);
        return Back(back) is { } path ? path + (hash < 0 ? "" : address[hash..]) : "/";
    }

    /// <summary>The path to go back to, or null when <paramref name="back"/> is not a plain path on this site.</summary>
    public static string? Back(string? back) =>
        string.IsNullOrEmpty(back) || back.Length > 500 || !back.StartsWith('/') || back.StartsWith("//", StringComparison.Ordinal)
            || back.Contains('\\', StringComparison.Ordinal) || back.StartsWith(AcceptancePage, StringComparison.Ordinal)
            ? null
            : back;
}

/// <summary>Accepting the terms of use (design 8.22.2), given to the version the page showed; it must be the one in force.</summary>
public sealed record TermsAcceptanceRequest
{
    public string TextVersion { get; init; } = "";
}

/// <summary>The version of the consent text the client shows (design 6.5); the server accepts consent to this one only.</summary>
public static class PositionConsentText
{
    public const string Version = "2026-12-28";
}

/// <summary>
/// The explicit consent before a first position or a first "Man svarbu" (design 6.5), given to the text the page showed. The text version must
/// be the one in force.
/// </summary>
public sealed record PositionConsentRequest
{
    public string TextVersion { get; init; } = "";
}

/// <summary>The one-time code an administrator passed on, used in a passkey session (design 6.2).</summary>
public sealed record RoleActivationRequest
{
    public string Code { get; init; } = "";
}

/// <summary>
/// Completes a pending registration once the address is proven (design 6.2): the display name (optional) and the
/// declaration of being 18 or older. The invitation use is counted now; if the code held has run out, another may be
/// given here.
/// </summary>
public sealed record CompleteRegistrationRequest
{
    /// <summary>Optional name others will see next to what the person writes. Never shown with a side.</summary>
    public string? DisplayName { get; init; }

    /// <summary>The person declares they are 18 or older.</summary>
    public bool ConfirmsAdult { get; init; }

    /// <summary>
    /// "Sutinku su naudojimo taisyklėmis" (design 8.22.2): required; the version in force (<see cref="TermsText.Version"/>) is
    /// stored as the account's consent of kind <c>terms</c>.
    /// </summary>
    public bool AcceptsTerms { get; init; }

    /// <summary>Only when the code given at registration has run out or is no longer valid.</summary>
    public string? InvitationCode { get; init; }

    /// <summary>An MP office member's invitation code in place of an invitation code (design 8.5.3, owner 2026-11-17), checked again here.</summary>
    public string? OfficeInvitation { get; init; }
}

/// <summary>
/// Design 6.2: the address the account is to move to, and, from a session not signed in with a passkey, the code sent to the
/// address in use (<c>POST /me/email/proof-code</c>). The answer is the same whether the address is free or not.
/// </summary>
public sealed record EmailChangeRequest
{
    public string Email { get; init; } = "";

    /// <summary>The six-digit code sent to the address in use; none in a passkey session.</summary>
    public string? ProofCode { get; init; }
}

/// <summary>The six-digit code sent to the new address (design 6.2).</summary>
public sealed record EmailConfirmRequest
{
    public string Code { get; init; } = "";
}

/// <summary>The account's address once the change is confirmed.</summary>
public sealed record EmailChangedResponse(string Email);

/// <summary>The old address's link (design 6.2): its one-time code, from the page's <c>#</c> or typed there.</summary>
public sealed record EmailRestoreRequest
{
    public string Token { get; init; } = "";
}

public sealed record SessionResponse
{
    public Guid Id { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset LastSeenAt { get; init; }

    /// <summary>A short, coarse description of the browser, for recognising the session.</summary>
    public string? Device { get; init; }

    /// <summary>How the session was signed in: <c>otp</c> (email code) or <c>pop</c> (passkey).</summary>
    public string Method { get; init; } = "";

    public bool IsCurrent { get; init; }
}

/// <summary>
/// A browser known to the account (design 8.20.2): it has its own sign-in codes. Never the cookie or anything that
/// identifies it; <see cref="IsCurrent"/> marks the browser asking.
/// </summary>
/// <param name="Device">A short, coarse description of the browser when it last signed in, as for sessions.</param>
public sealed record KnownBrowserResponse(Guid Id, string? Device, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt, bool IsCurrent);

public static class PartyPublicLimits
{
    /// <summary>
    /// The version of the "Rodyti viešame profilyje" text the form shows (<c>UiText</c> <c>Party.PublicText</c>); the same as
    /// <c>PartyPublicConsent.TextVersion</c> in SharedKernel (a unit test). A new wording gets a new version in both.
    /// </summary>
    public const string ConsentVersion = "2026-11-17";
}
