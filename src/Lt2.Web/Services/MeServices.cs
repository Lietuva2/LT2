using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Microsoft.AspNetCore.Authorization;

namespace Lt2.Web.Services;

/// <summary>
/// The handler of the signed-in person's own account reads (design 6.2, 6.5, 8.20), the one place each operation is written:
/// the HTTP endpoints (<c>Endpoints/Me</c>) and the pages the server renders (<see cref="ServerMeApi"/>) call it. Only ever the
/// caller's own account; without a session each answers <c>auth.required</c>, and the invitation, a member's read, checks
/// <see cref="Policies.Member"/> itself (<c>forbidden</c>).
/// </summary>
internal sealed class MeReads(IIdentityModule identity, Lt2.Notifications.IDigests digests, IInvitations invitations, IConfiguration configuration, IAuthorizationService authorization)
{
    private static readonly Error Unauthorized = Error.Unauthorized("auth.required");

    /// <summary>
    /// The account as <c>GET /me</c> answers it: with the MP offer or link, and, for a staff account (by its role, in any
    /// session), the prepared summary nobody approved or declined (design 8.19.2, owner 2026-11-17). Never for anyone else.
    /// </summary>
    public async Task<Result<MeResponse>> AccountAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var result = await identity.GetAccountAsync(user, withMp: true, ct);
        if (!result.IsSuccess)
        {
            return result.Error!;
        }

        var me = MeMapping.ToResponse(result.Value);
        if (result.Value.StaffAccount && await digests.PendingAsync(ct) is { } pending)
        {
            me = me with { DigestReview = new Lt2.Api.Contracts.Digests.DigestReviewNoticeResponse(pending.DueAt, pending.Bills, pending.Reasons) };
        }

        return me;
    }

    /// <summary>
    /// The account as a page rendered on the server sees it: without the MP offer or link (design 8.5.4: nothing about it is
    /// in the page the server renders) and without the prepared summary's notice (design 8.19.2). The island or script that
    /// shows them asks <c>GET /me</c> from the browser.
    /// </summary>
    public async Task<Result<MeResponse>> PageAccountAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var result = await identity.GetAccountAsync(user, withMp: false, ct);
        return result.IsSuccess ? MeMapping.ToResponse(result.Value) with { DigestReview = null } : result.Error!;
    }

    public async Task<Result<IReadOnlyList<SessionResponse>>> SessionsAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.UserId() is null)
        {
            return Unauthorized;
        }

        var sessions = await identity.GetSessionsAsync(user, ct);
        return Result<IReadOnlyList<SessionResponse>>.Success(sessions.Select(MeMapping.ToResponse).ToList());
    }

    public async Task<Result<IReadOnlyList<KnownBrowserResponse>>> KnownBrowsersAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var result = await identity.GetKnownBrowsersAsync(user, ct);
        return result.IsSuccess ? Result<IReadOnlyList<KnownBrowserResponse>>.Success(MeMapping.ToKnownBrowsers(result.Value)) : result.Error!;
    }

    /// <summary>The caller's own invitation code, made when first needed, with its link and count (design 6.2).</summary>
    public async Task<Result<MyInvitationResponse>> InvitationAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (await MemberAsync(user) is { } refusal)
        {
            return refusal;
        }

        var result = await invitations.MineAsync(user.UserId()!.Value, ct);
        return result.IsSuccess ? InvitationMapping.Map(result.Value, configuration) : result.Error!;
    }

    /// <summary>Everything the person gave (design 6.5), as the module assembles it; the endpoint makes it a download.</summary>
    public Task<Result<object>> ExportAsync(ClaimsPrincipal user, CancellationToken ct) => identity.ExportAsync(user, ct);

    /// <summary>What <see cref="Policies.Member"/> refuses for <paramref name="user"/>, as its endpoint answers it; null when it passes.</summary>
    private async Task<Error?> MemberAsync(ClaimsPrincipal user) =>
        (await authorization.AuthorizeAsync(user, Policies.Member)).Succeeded
            ? null
            : user.Identity?.IsAuthenticated == true ? Error.Forbidden("forbidden") : Unauthorized;
}

/// <summary>
/// The handler of the signed-in person's own account writes (design 6.2, 6.5, 8.20, 8.22.2), called by the endpoints
/// (<c>Endpoints/Me</c>), which apply the policy, the rate limit and the validator. The server's client sends none of them
/// (<see cref="ServerWrites"/>). Withdrawing the positions' consent or deleting the account ends the member's kept analytics
/// comparison (design 8.26.6).
/// </summary>
internal sealed class MeWrites(IIdentityModule identity, IInvitations invitations, IConfiguration configuration, AnalyticsCopies analytics)
{
    public Task<Result<Unit>> EndSessionAsync(Guid sessionId, ClaimsPrincipal user, CancellationToken ct) =>
        identity.EndSessionAsync(user, sessionId, ct);

    public Task<Result<Unit>> ForgetKnownBrowserAsync(Guid id, ClaimsPrincipal user, CancellationToken ct) =>
        identity.ForgetKnownBrowserAsync(user, id, ct);

    public Task<Result<Unit>> CompleteRegistrationAsync(CompleteRegistrationRequest request, ClaimsPrincipal user, CancellationToken ct) =>
        identity.CompleteRegistrationAsync(user, MeMapping.ToCompletion(request), ct);

    public Task<Result<Unit>> ActivateRoleAsync(RoleActivationRequest request, ClaimsPrincipal user, string? ipHash, CancellationToken ct) =>
        identity.ActivateRoleAsync(user, request.Code, ipHash, ct);

    public Task<Result<Unit>> ConfirmPasskeyAsync(Lt2.Api.Contracts.Auth.PasskeyCredentialRequest request, ClaimsPrincipal user, CancellationToken ct) =>
        identity.ConfirmPasskeyAsync(user, request.Credential, ct);

    public Task<Result<Unit>> StartStaffSessionAsync(Lt2.Api.Contracts.Auth.PasskeyCredentialRequest request, ClaimsPrincipal user, string? ipHash, CancellationToken ct) =>
        identity.StartStaffSessionAsync(user, request.Credential, ipHash, ct);

    public Task<Result<Unit>> StartPasskeySessionAsync(Lt2.Api.Contracts.Auth.PasskeyCredentialRequest request, ClaimsPrincipal user, string? ipHash, CancellationToken ct) =>
        identity.StartPasskeySessionAsync(user, request.Credential, ipHash, ct);

    public Task<Result<Unit>> SendEmailProofCodeAsync(ClaimsPrincipal user, CancellationToken ct) =>
        identity.SendEmailProofCodeAsync(user, ct);

    /// <summary>The same answer whether the new address is free or not (the module's rule).</summary>
    public Task<Result<Unit>> ChangeEmailAsync(EmailChangeRequest request, ClaimsPrincipal user, CancellationToken ct) =>
        identity.ChangeEmailAsync(user, request.Email, request.ProofCode, ct);

    public async Task<Result<EmailChangedResponse>> ConfirmEmailChangeAsync(EmailConfirmRequest request, ClaimsPrincipal user, string? ipHash, CancellationToken ct)
    {
        var result = await identity.ConfirmEmailChangeAsync(user, request.Code, ipHash, ct);
        return result.IsSuccess ? new EmailChangedResponse(result.Value) : result.Error!;
    }

    public Task<Result<Unit>> RestoreEmailAsync(EmailRestoreRequest request, string? ipHash, CancellationToken ct) =>
        identity.RestoreEmailAsync(request.Token, ipHash, ct);

    public Task<Result<Unit>> GivePositionConsentAsync(PositionConsentRequest request, ClaimsPrincipal user, CancellationToken ct) =>
        identity.GivePositionConsentAsync(user, request.TextVersion, ct);

    public Task<Result<Unit>> AcceptTermsAsync(TermsAcceptanceRequest request, ClaimsPrincipal user, CancellationToken ct) =>
        identity.AcceptTermsAsync(user, request.TextVersion, ct);

    /// <summary>Every position of the person is deleted (design 6.5), and their kept analytics comparison with them.</summary>
    public Task<Result<Unit>> WithdrawPositionConsentAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        Forget(user);
        return identity.WithdrawPositionConsentAsync(user, ct);
    }

    /// <summary>The account and everything the person gave (design 6.5), and their kept analytics comparison with them.</summary>
    public Task<Result<Unit>> DeleteAccountAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        Forget(user);
        return identity.DeleteAccountAsync(user, ct);
    }

    /// <summary>A new invitation code; the old one stops working; the count carries over.</summary>
    public async Task<Result<MyInvitationResponse>> ReplaceInvitationAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.UserId() is not { } id)
        {
            return Error.Unauthorized("auth.required");
        }

        var result = await invitations.ReplaceAsync(id, ct);
        return result.IsSuccess ? InvitationMapping.Map(result.Value, configuration) : result.Error!;
    }

    public Task<Result<Unit>> WithdrawPartySupportAsync(ClaimsPrincipal user, string? ipHash, CancellationToken ct) =>
        identity.WithdrawPartySupportAsync(user, ipHash, ct);

    public Task<Result<Unit>> HidePartyAsync(ClaimsPrincipal user, string? ipHash, CancellationToken ct) =>
        identity.HidePartyAsync(user, ipHash, ct);

    private void Forget(ClaimsPrincipal user)
    {
        if (user.UserId() is { } id)
        {
            analytics.Forget(id);
        }
    }
}

/// <summary>Mapping between the Identity module's account types and the Me contracts.</summary>
internal static class MeMapping
{
    public static RegistrationCompletion ToCompletion(CompleteRegistrationRequest request) =>
        new(request.DisplayName, request.ConfirmsAdult, request.InvitationCode, request.AcceptsTerms, request.OfficeInvitation);

    public static MeResponse ToResponse(AccountSummary account) => new()
    {
        Id = account.Id,
        Email = account.Email,
        DisplayName = account.DisplayName,
        VerificationLevel = account.VerificationLevel,
        EmailProven = account.EmailProven,
        Roles = account.Roles,
        PasskeyCount = account.PasskeyCount,
        CreatedAt = account.CreatedAt,
        RegistrationComplete = account.RegistrationComplete,
        ActiveStaffRoles = account.ActiveStaffRoles,
        AwaitingActivation = account.AwaitingActivation,
        HasPositionConsent = account.HasPositionConsent,
        PositionConsentOutdated = account.OlderPositionConsent,
        PublicProfileConsentOutdated = account.OlderPublicProfileConsent,
        StaffAccount = account.StaffAccount,
        MpOffer = account.MpOffer is { } offer ? MpMapping.Map(offer) : null,
        Mp = account.Mp is { } link ? MpMapping.Map(link) : null,
        TermsRequired = account.TermsRequired,
        PasskeySession = account.PasskeySession,
        PasskeyProvesEmailChange = account.PasskeyProvesEmailChange,
        PasskeyChange = account.PasskeyChange,
        InvitationNeeded = account.InvitationNeeded,
    };

    public static SessionResponse ToResponse(SessionSummary session) => new()
    {
        Id = session.Id,
        CreatedAt = session.CreatedAt,
        LastSeenAt = session.LastSeenAt,
        Device = session.Device,
        Method = session.Method,
        IsCurrent = session.IsCurrent,
    };

    public static IReadOnlyList<KnownBrowserResponse> ToKnownBrowsers(IReadOnlyList<KnownBrowserSummary> browsers) =>
        browsers.Select(b => new KnownBrowserResponse(b.Id, b.Label, b.FirstSeenAt, b.LastSeenAt, b.IsCurrent)).ToList();
}

/// <summary>
/// Server-side <see cref="IMeApi"/> (design 3.1), for the pages the server renders and the islands it prerenders: the reads
/// from <see cref="MeReads"/>. <see cref="GetAsync"/> is <see cref="MeReads.PageAccountAsync"/>, the account without the MP
/// offer or link and the summary's notice, which only the browser asks for. Every write is sent by the browser over HTTP
/// (<see cref="ServerWrites"/>).
/// </summary>
internal sealed class ServerMeApi(MeReads reads, IHttpContextAccessor accessor, ErrorMapper errors) : IMeApi
{
    public async Task<ApiResult<MeResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.PageAccountAsync(User, cancellationToken));

    public async Task<ApiResult<IReadOnlyList<SessionResponse>>> GetSessionsAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.SessionsAsync(User, cancellationToken));

    public Task<ApiResult> EndSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public async Task<ApiResult<IReadOnlyList<KnownBrowserResponse>>> GetKnownBrowsersAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.KnownBrowsersAsync(User, cancellationToken));

    public Task<ApiResult> ForgetKnownBrowserAsync(Guid id, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> CompleteRegistrationAsync(CompleteRegistrationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> ActivateRoleAsync(RoleActivationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> ConfirmPasskeyAsync(Lt2.Api.Contracts.Auth.PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> StartStaffSessionAsync(Lt2.Api.Contracts.Auth.PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> StartPasskeySessionAsync(Lt2.Api.Contracts.Auth.PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> SendEmailProofCodeAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> ChangeEmailAsync(EmailChangeRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult<EmailChangedResponse>> ConfirmEmailChangeAsync(EmailConfirmRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> RestoreEmailAsync(EmailRestoreRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> GivePositionConsentAsync(PositionConsentRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> AcceptTermsAsync(TermsAcceptanceRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> WithdrawPositionConsentAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> DeleteAccountAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public async Task<ApiResult<MyInvitationResponse>> GetInvitationAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.InvitationAsync(User, cancellationToken));

    public Task<ApiResult<MyInvitationResponse>> ReplaceInvitationAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    private ClaimsPrincipal User => accessor.HttpContext?.User ?? new ClaimsPrincipal();
}
