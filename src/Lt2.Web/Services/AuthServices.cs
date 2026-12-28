using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.Identity;
using Lt2.SharedKernel;

namespace Lt2.Web.Services;

/// <summary>
/// The handler of signing in, registering, passkeys and signing out (design 6.2, 6.4), the one place each operation is
/// written: the HTTP endpoints (<c>Endpoints/Auth</c>) and the server-rendered sign-in form and "Atsijungti"
/// (<see cref="ServerAuthApi"/>) call it. A sign-in or a registration that ended another account's session in this browser ends that account's kept
/// analytics comparison too (design 8.26.6). The answers never say whether an address is registered (the module's own rule).
/// </summary>
internal sealed class AuthWrites(IIdentityModule identity, AnalyticsCopies analytics)
{
    /// <summary>
    /// A code for the address, whether it is a member's or a new one, which gets a pending account (design 6.2); on a trial site
    /// without email a new address is signed in instead. <paramref name="user"/> is the browser's session before the request.
    /// </summary>
    public async Task<Result<RequestCodeResponse>> RequestCodeAsync(RequestCodeRequest request, ClaimsPrincipal user, CancellationToken ct)
    {
        var before = user.UserId();
        var result = await identity.RequestSignInCodeAsync(AuthMapping.ToRequest(request), ct);
        if (!result.IsSuccess)
        {
            return result.Error!;
        }

        Ended(result.Value.AccountChanged, before, analytics);
        return new RequestCodeResponse(result.Value.SignedIn, result.Value.AccountChanged);
    }

    public async Task<Result<SignInResponse>> SignInAsync(SignInRequest request, ClaimsPrincipal user, CancellationToken ct)
    {
        var before = user.UserId();
        return Answer(await identity.SignInWithCodeAsync(request.Email, request.Code, ct), before);
    }

    public async Task<Result<SignInResponse>> SignInWithPasskeyAsync(PasskeyCredentialRequest request, ClaimsPrincipal user, CancellationToken ct)
    {
        var before = user.UserId();
        return Answer(await identity.SignInWithPasskeyAsync(request.Credential, ct), before);
    }

    /// <summary>Ends the current session (its row is deleted) and clears the cookie; the endpoint and the "Atsijungti" form.</summary>
    public async Task SignOutAsync(ClaimsPrincipal? user)
    {
        // The member's kept analytics comparison ends with the session (design 8.26.6).
        if (user?.UserId() is { } id)
        {
            analytics.Forget(id);
        }

        await identity.SignOutAsync();
    }

    /// <summary>WebAuthn creation options for a new passkey of the signed-in account, as the module's JSON.</summary>
    public Task<Result<string>> PasskeyCreationOptionsAsync(ClaimsPrincipal user, CancellationToken ct) =>
        identity.GetPasskeyCreationOptionsAsync(user, ct);

    public Task<Result<Unit>> AddPasskeyAsync(PasskeyCredentialRequest request, ClaimsPrincipal user, string? ipHash, CancellationToken ct) =>
        identity.AddPasskeyAsync(user, request.Credential, request.Name, ipHash, ct);

    /// <summary>WebAuthn request options for passkey sign-in, as the module's JSON.</summary>
    public Task<Result<string>> PasskeyRequestOptionsAsync(CancellationToken ct) =>
        identity.GetPasskeyRequestOptionsAsync(ct);

    /// <summary>A proof-of-work challenge (design 6.4); null while <c>BotCheck:Enabled</c> is off.</summary>
    public async Task<BotChallengeResponse?> BotChallengeAsync(CancellationToken ct) =>
        await identity.NewBotChallengeAsync(ct) is { } challenge ? AuthMapping.ToResponse(challenge) : null;

    /// <summary>The answer of a sign-in.</summary>
    private Result<SignInResponse> Answer(Result<SignInOutcome> result, Guid? before) =>
        result.IsSuccess ? SignedIn(result.Value, before, analytics) : result.Error!;

    /// <summary>
    /// The answer of a sign-in, also of the MP's registration link (<c>RegistrationSignInEndpoint</c>). The other account's
    /// session ended as by signing out, and its kept analytics comparison with it (design 8.26.6).
    /// </summary>
    public static SignInResponse SignedIn(SignInOutcome outcome, Guid? before, AnalyticsCopies analytics)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(analytics);
        Ended(outcome.AccountChanged, before, analytics);
        return new SignInResponse(outcome.AccountChanged);
    }

    private static void Ended(bool accountChanged, Guid? before, AnalyticsCopies analytics)
    {
        if (accountChanged && before is { } previous)
        {
            analytics.Forget(previous);
        }
    }
}

/// <summary>The handler of what registering needs now (design 6.2), for the endpoint and the pages the server renders.</summary>
internal sealed class AuthReads(IIdentityModule identity)
{
    public async Task<RegistrationInfoResponse> RegistrationAsync(CancellationToken ct) =>
        new(await identity.RegistrationNeedsInvitationAsync(ct));
}

/// <summary>Mapping between the Identity module's sign-in types and the Auth contracts.</summary>
internal static class AuthMapping
{
    public static CodeRequest ToRequest(RequestCodeRequest request) =>
        new(request.Email, request.InvitationCode, request.OfficeInvitation, request.BotCheck);

    public static BotChallengeResponse ToResponse(BotChallenge challenge) => new()
    {
        Algorithm = challenge.Algorithm,
        Challenge = challenge.Challenge,
        MaxNumber = challenge.MaxNumber,
        Salt = challenge.Salt,
        Signature = challenge.Signature,
    };
}

/// <summary>
/// Server-side <see cref="IAuthApi"/> (design 3.1). The writes are sent by the browser over HTTP (<see cref="ServerWrites"/>), but
/// for the two that server-rendered forms send here, both through <see cref="AuthWrites"/> as their endpoints: the sign-in page's
/// form, with the endpoint's validator (the page carries its rate limit, and a visitor may ask, so there is no policy), and
/// "Atsijungti" (<c>SignOutForm</c>), whose endpoint has no policy, limit or validator.
/// </summary>
internal sealed class ServerAuthApi(AuthReads reads, AuthWrites writes, IHttpContextAccessor accessor, ErrorMapper errors) : IAuthApi
{
    public async Task<ApiResult<RegistrationInfoResponse>> GetRegistrationAsync(CancellationToken cancellationToken = default) =>
        ApiResult<RegistrationInfoResponse>.Ok(await reads.RegistrationAsync(cancellationToken));

    /// <summary>The sign-in page's form (design 6.2), which works before the browser has loaded anything.</summary>
    public async Task<ApiResult<RequestCodeResponse>> RequestCodeAsync(RequestCodeRequest request, CancellationToken cancellationToken = default)
    {
        var http = accessor.HttpContext;
        return await ServerWrites.RefusalAsync(http, null, request, errors, cancellationToken) is { } refused
            ? ApiResult<RequestCodeResponse>.Fail(refused)
            : errors.ToApiResult(await writes.RequestCodeAsync(request, http!.User, cancellationToken));
    }

    public Task<ApiResult<SignInResponse>> SignInAsync(SignInRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAuthApi>();

    /// <summary>The sign-out form (design 8.21).</summary>
    public async Task<ApiResult> SignOutAsync(CancellationToken cancellationToken = default)
    {
        await writes.SignOutAsync(accessor.HttpContext?.User);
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
