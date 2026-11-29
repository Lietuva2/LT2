using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.Api.Contracts.Me;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>
/// The server-side implementation of the typed clients (design 3.1): what a component rendered on the server reads, in-process.
/// Every write is sent by the browser over HTTP (<see cref="ServerWrites"/>); the one a server-rendered form sends here is
/// "Atsijungti" (<c>SignOutForm</c>), through the endpoint's own handler.
/// </summary>
internal sealed class ServerAuthApi(IIdentityModule identity, IHttpContextAccessor accessor, AnalyticsCopies analytics) : IAuthApi
{
    public Task<ApiResult<RegisterResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAuthApi>();

    public Task<ApiResult> RequestCodeAsync(RequestCodeRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAuthApi>();

    public Task<ApiResult<SignInResponse>> SignInAsync(SignInRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAuthApi>();

    /// <summary>The sign-out form (design 8.21): the endpoint's handler; the endpoint has no policy, limit or validator.</summary>
    public async Task<ApiResult> SignOutAsync(CancellationToken cancellationToken = default)
    {
        await Endpoints.Auth.SignOutEndpoint.SignOutAsync(identity, accessor.HttpContext?.User, analytics);
        return ApiResult.Ok();
    }

    public Task<ApiResult<string>> GetPasskeyCreationOptionsAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAuthApi>();

    public Task<ApiResult> AddPasskeyAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAuthApi>();

    public Task<ApiResult<string>> GetPasskeyRequestOptionsAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAuthApi>();

    public Task<ApiResult<SignInResponse>> SignInWithPasskeyAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAuthApi>();
}

internal sealed class ServerMeApi(IIdentityModule identity, IHttpContextAccessor accessor, ErrorMapper errors, IInvitations invitations, IConfiguration configuration) : IMeApi
{
    /// <summary>
    /// The account as a page rendered on the server sees it: without the MP offer or link (design 8.5.4: nothing about it is
    /// in the page the server renders) and without the prepared summary's notice (design 8.19.2). The island or script that
    /// shows them asks <c>GET /me</c> from the browser.
    /// </summary>
    public async Task<ApiResult<MeResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await identity.GetAccountAsync(User, withMp: false, cancellationToken), account => Mapping.ToResponse(account) with { DigestReview = null });

    public async Task<ApiResult<IReadOnlyList<SessionResponse>>> GetSessionsAsync(CancellationToken cancellationToken = default)
    {
        var sessions = await identity.GetSessionsAsync(User, cancellationToken);
        return ApiResult<IReadOnlyList<SessionResponse>>.Ok(sessions.Select(Mapping.ToResponse).ToList());
    }

    public Task<ApiResult> EndSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public async Task<ApiResult<IReadOnlyList<KnownBrowserResponse>>> GetKnownBrowsersAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await identity.GetKnownBrowsersAsync(User, cancellationToken), Mapping.ToKnownBrowsers);

    public Task<ApiResult> ForgetKnownBrowserAsync(Guid id, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> CompleteRegistrationAsync(CompleteRegistrationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> ActivateRoleAsync(RoleActivationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> ConfirmPasskeyAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> StartStaffSessionAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    public Task<ApiResult> StartPasskeySessionAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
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

    public async Task<ApiResult<MyInvitationResponse>> GetInvitationAsync(CancellationToken cancellationToken = default)
    {
        if (User.UserId() is not { } id)
        {
            return ApiResult<MyInvitationResponse>.Fail(errors.ToProblem(Error.Unauthorized("auth.required")));
        }

        return errors.ToApiResult(await invitations.MineAsync(id, cancellationToken), mine => InvitationMapping.Map(mine, configuration));
    }

    public Task<ApiResult<MyInvitationResponse>> ReplaceInvitationAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMeApi>();

    private System.Security.Claims.ClaimsPrincipal User =>
        accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
}

/// <summary>Hand-written mapping between module types and API contracts.</summary>
internal static class Mapping
{
    public static Registration ToRegistration(RegisterRequest request) =>
        new(request.Email, request.InvitationCode, request.OfficeInvitation, request.BotCheck);

    public static RegistrationCompletion ToCompletion(CompleteRegistrationRequest request) =>
        new(request.DisplayName, request.ConfirmsAdult, request.InvitationCode, request.AcceptsTerms, request.OfficeInvitation);

    public static MeResponse ToResponse(AccountSummary account) => new()
    {
        Id = account.Id,
        Email = account.Email,
        DisplayName = account.DisplayName,
        VerificationLevel = account.VerificationLevel,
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

    public static ApiResult ToApiResult(this ErrorMapper errors, Result<Unit> result) =>
        result.IsSuccess ? ApiResult.Ok() : ApiResult.Fail(errors.ToProblem(result.Error!));

    /// <summary>A handler's answer as a server-side client returns it: the value, or the problem the endpoint would answer.</summary>
    public static ApiResult<T> ToApiResult<T>(this ErrorMapper errors, Result<T> result) => errors.ToApiResult(result, x => x);

    public static ApiResult<TOut> ToApiResult<TIn, TOut>(this ErrorMapper errors, Result<TIn> result, Func<TIn, TOut> map) =>
        result.IsSuccess ? ApiResult<TOut>.Ok(map(result.Value)) : ApiResult<TOut>.Fail(errors.ToProblem(result.Error!));
}
