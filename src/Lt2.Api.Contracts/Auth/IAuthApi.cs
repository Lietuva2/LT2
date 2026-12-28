namespace Lt2.Api.Contracts.Auth;

/// <summary>Sign-in, registration and passkeys. Implemented over HTTP in the browser and in-process on the server.</summary>
public interface IAuthApi
{
    /// <summary>What registering needs now: the pages and the form say, and ask for, an invitation code only while one is needed (design 6.2).</summary>
    Task<ApiResult<RegistrationInfoResponse>> GetRegistrationAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Emails a code to the address, whether it is a member's or a new one; the answer says whether the browser is signed in
    /// already (a trial site without email, design 6.2).
    /// </summary>
    Task<ApiResult<RequestCodeResponse>> RequestCodeAsync(RequestCodeRequest request, CancellationToken cancellationToken = default);

    /// <summary>Signs in with the emailed code; the answer says whether the browser was signed in to another account (design 6.2).</summary>
    Task<ApiResult<SignInResponse>> SignInAsync(SignInRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IAuthApi>();

    Task<ApiResult> SignOutAsync(CancellationToken cancellationToken = default);

    /// <summary>WebAuthn creation options as JSON, for <c>PublicKeyCredential.parseCreationOptionsFromJSON</c>.</summary>
    Task<ApiResult<string>> GetPasskeyCreationOptionsAsync(CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IAuthApi>();

    Task<ApiResult> AddPasskeyAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IAuthApi>();

    /// <summary>WebAuthn request options as JSON, for <c>PublicKeyCredential.parseRequestOptionsFromJSON</c>.</summary>
    Task<ApiResult<string>> GetPasskeyRequestOptionsAsync(CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IAuthApi>();

    /// <summary>Signs in with a passkey; the answer says whether the browser was signed in to another account (design 6.2).</summary>
    Task<ApiResult<SignInResponse>> SignInWithPasskeyAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IAuthApi>();
}
