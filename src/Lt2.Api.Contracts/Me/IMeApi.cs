namespace Lt2.Api.Contracts.Me;

/// <summary>The signed-in person's own account.</summary>
public interface IMeApi
{
    Task<ApiResult<MeResponse>> GetAsync(CancellationToken cancellationToken = default);

    Task<ApiResult<IReadOnlyList<SessionResponse>>> GetSessionsAsync(CancellationToken cancellationToken = default);

    Task<ApiResult> EndSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>The browsers known to the account (design 8.20.2), last seen first.</summary>
    Task<ApiResult<IReadOnlyList<KnownBrowserResponse>>> GetKnownBrowsersAsync(CancellationToken cancellationToken = default);

    /// <summary>"Pamiršti": the browser becomes a stranger to the account again (design 8.20.2).</summary>
    Task<ApiResult> ForgetKnownBrowserAsync(Guid id, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>Completes a pending registration (design 6.2).</summary>
    Task<ApiResult> CompleteRegistrationAsync(CompleteRegistrationRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>Uses a staff role activation code in the current passkey session (design 6.2).</summary>
    Task<ApiResult> ActivateRoleAsync(RoleActivationRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>
    /// A fresh confirmation with the staff passkey (design 6.2: the ten-minute rule for sensitive actions such as saving a
    /// setting); the assertion answers <see cref="Auth.IAuthApi.GetPasskeyRequestOptionsAsync"/>.
    /// </summary>
    Task<ApiResult> ConfirmPasskeyAsync(Auth.PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>
    /// Design 6.2: this code session on a staff account becomes a staff session with the account's staff passkey, under a new
    /// session key; the assertion answers <see cref="Auth.IAuthApi.GetPasskeyRequestOptionsAsync"/>. Any other passkey is
    /// refused with <c>passkey.staff-required</c>.
    /// </summary>
    Task<ApiResult> StartStaffSessionAsync(Auth.PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>
    /// Owner, 2026-11-17: this session becomes a passkey session with one of the account's own passkeys, in place (a staff
    /// session too with the staff passkey), under a new session key; the assertion answers
    /// <see cref="Auth.IAuthApi.GetPasskeyRequestOptionsAsync"/>. Another account's passkey is refused with
    /// <c>passkey.other-account</c>.
    /// </summary>
    Task<ApiResult> StartPasskeySessionAsync(Auth.PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>
    /// Design 6.2, changing the email address: a code to the address in use, for a session not signed in with a passkey. Refused
    /// for a staff account and the MP's own account, which prove it with a passkey.
    /// </summary>
    Task<ApiResult> SendEmailProofCodeAsync(CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>
    /// The new address with the proof (a passkey session, or the code to the address in use): a code goes to the new address. The
    /// answer is the same whether the address is free or not.
    /// </summary>
    Task<ApiResult> ChangeEmailAsync(EmailChangeRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>The code from the new address: the account moves to it; its other sessions end, this one goes on.</summary>
    Task<ApiResult<EmailChangedResponse>> ConfirmEmailChangeAsync(EmailConfirmRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>The old address's link (design 6.2): puts it back and ends every session of the account. No session needed.</summary>
    Task<ApiResult> RestoreEmailAsync(EmailRestoreRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>Gives the explicit consent to store positions (design 6.5).</summary>
    Task<ApiResult> GivePositionConsentAsync(PositionConsentRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>Accepts the terms of use in force (design 8.22.2): the one write an account that has not accepted them may make, besides signing out and deleting.</summary>
    Task<ApiResult> AcceptTermsAsync(TermsAcceptanceRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>Withdraws the consent; every position of the person is deleted (design 6.5).</summary>
    Task<ApiResult> WithdrawPositionConsentAsync(CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>Deletes the account and everything the person gave (design 6.5).</summary>
    Task<ApiResult> DeleteAccountAsync(CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();

    /// <summary>The caller's own invitation code and count (design 6.2).</summary>
    Task<ApiResult<MyInvitationResponse>> GetInvitationAsync(CancellationToken cancellationToken = default);

    /// <summary>A new code; the old one stops working; the count carries over.</summary>
    Task<ApiResult<MyInvitationResponse>> ReplaceInvitationAsync(CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IMeApi>();
}
