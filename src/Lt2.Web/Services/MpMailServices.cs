using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Digests;
using Lt2.Identity;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Web.Endpoints.Admin;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>
/// The host's part of MP mail (design 8.19.4, 8.19.5): the linked account's choice goes through Identity's link, read from the
/// database per request (the MP's account or an office member, a passkey session); the administrator's test copy goes to the
/// administrator's own address, which only Identity knows.
/// </summary>
internal sealed class MpMailHost(IMpMail mail, IPoliticians politicians, IIdentityModule identity, IMpMailAdministration admin)
{
    public static readonly Error NotLinked = Error.NotFound("mp.not-linked");

    public static MpMailChoiceResponse Map(MpMailChoice c, bool withExtra = true) =>
        new(c.Slug, c.FirstName, c.LastName, c.Frequency, withExtra ? c.ExtraAddress : null, withExtra && c.ExtraConfirmed);

    /// <summary>The linked account's MP's choice; in a passkey session only, as for speaking for the MP (design 8.19.4).</summary>
    public async Task<Result<MpMailChoiceResponse>> MineAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var speaker = await SpeakerAsync(user, ct);
        if (!speaker.IsSuccess)
        {
            return speaker.Error!;
        }

        var choice = await mail.ForPersonAsync(speaker.Value.SeimasPersonId, ct);
        return choice.IsSuccess ? Map(choice.Value, withExtra: false) : choice.Error!;
    }

    public async Task<Result<MpMailChoiceResponse>> SetMineAsync(ClaimsPrincipal user, string frequency, CancellationToken ct)
    {
        var speaker = await SpeakerAsync(user, ct);
        if (!speaker.IsSuccess)
        {
            return speaker.Error!;
        }

        var choice = await mail.SetForPersonAsync(speaker.Value.SeimasPersonId, frequency, ct);
        return choice.IsSuccess ? Map(choice.Value, withExtra: false) : choice.Error!;
    }

    /// <summary>
    /// An office member's own choice of copies (design 8.19.3, owner 2026-11-17): only for an account in an MP's office, in any
    /// session (the member's own mail; it does not speak for the MP). <c>mp.not-office</c> for anyone else, the MP's own account
    /// included (it gets the summary itself).
    /// </summary>
    public async Task<Result<MpOfficeCopiesResponse>> OfficeCopiesAsync(ClaimsPrincipal user, string? frequency, CancellationToken ct)
    {
        if (await politicians.SpeakerAsync(user, ct) is not { Part: PoliticianParts.Office } member)
        {
            return NotOffice;
        }

        var choice = frequency is null
            ? await mail.OfficeCopiesAsync(member.UserId, member.SeimasPersonId, ct)
            : await mail.SetOfficeCopiesAsync(member.UserId, member.SeimasPersonId, frequency, ct);
        return choice.IsSuccess ? new MpOfficeCopiesResponse(choice.Value.Slug, choice.Value.FirstName, choice.Value.LastName, choice.Value.Frequency) : choice.Error!;
    }

    public static readonly Error NotOffice = Error.NotFound("mp.not-office");

    /// <summary>The test copy goes to the signed-in administrator's own address (design 8.19.5).</summary>
    public async Task<Result<Unit>> TestAsync(ClaimsPrincipal user, StaffActor administrator, CancellationToken ct)
    {
        var account = await identity.GetAccountAsync(user, withMp: false, ct);
        return account.IsSuccess ? await admin.SendIntroductionTestAsync(account.Value.Email, administrator, ct) : account.Error!;
    }

    private async Task<Result<MpSpeaker>> SpeakerAsync(ClaimsPrincipal user, CancellationToken ct) =>
        await politicians.SpeakerAsync(user, ct) is not { } speaker ? NotLinked
        : !speaker.MayWrite ? Error.Forbidden(PoliticianAccessCodes.PasskeyRequired)
        : speaker;
}

/// <summary>
/// Server-side <see cref="IMpMailApi"/>: the token pages (server-rendered, design 8.19.4) and the linked account's island's
/// first read. The token pages' forms write here with the endpoints' checks: the same validators
/// (<see cref="ServerWrites.RefusalAsync{T}"/>) and the same limits, which the pages carry themselves
/// (<c>RateLimitPolicies.MpMail</c> per address, <c>MpMailTokens</c> per token). The linked account's writes are sent by the
/// browser over HTTP.
/// </summary>
internal sealed class ServerMpMailApi(IMpMail mail, MpMailHost host, IHttpContextAccessor accessor, ErrorMapper errors) : IMpMailApi
{
    public async Task<ApiResult<MpMailChoiceResponse>> GetAsync(string token, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await mail.GetAsync(token, cancellationToken), c => MpMailHost.Map(c));

    public async Task<ApiResult<MpMailChoiceResponse>> SetFrequencyAsync(string token, MpMailFrequencyRequest request, CancellationToken cancellationToken = default) =>
        await RefusalAsync(request, cancellationToken) is { } refused
            ? ApiResult<MpMailChoiceResponse>.Fail(refused)
            : errors.ToApiResult(await mail.SetFrequencyAsync(token, request.Frequency, cancellationToken), c => MpMailHost.Map(c));

    public async Task<ApiResult> RenewAsync(string token, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await mail.RenewAsync(token, cancellationToken));

    public async Task<ApiResult<MpMailChoiceResponse>> AskExtraAsync(string token, MpMailExtraRequest request, CancellationToken cancellationToken = default) =>
        await RefusalAsync(request, cancellationToken) is { } refused
            ? ApiResult<MpMailChoiceResponse>.Fail(refused)
            : errors.ToApiResult(await mail.AskExtraAsync(token, request.Address, cancellationToken), c => MpMailHost.Map(c));

    public async Task<ApiResult<MpMailChoiceResponse>> RemoveExtraAsync(string token, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await mail.RemoveExtraAsync(token, cancellationToken), c => MpMailHost.Map(c));

    public async Task<ApiResult<MpMailChoiceResponse>> ConfirmExtraAsync(MpMailTokenRequest request, CancellationToken cancellationToken = default) =>
        await RefusalAsync(request, cancellationToken) is { } refused
            ? ApiResult<MpMailChoiceResponse>.Fail(refused)
            : errors.ToApiResult(await mail.ConfirmExtraAsync(request.Token, cancellationToken), c => MpMailHost.Map(c));

    public async Task<ApiResult> StopCopiesAsync(MpMailTokenRequest request, CancellationToken cancellationToken = default) =>
        await RefusalAsync(request, cancellationToken) is { } refused
            ? ApiResult.Fail(refused)
            : errors.ToApiResult(await mail.StopCopiesAsync(request.Token, cancellationToken));

    /// <summary>The endpoints' validator for the request; the token routes are anonymous, so no policy.</summary>
    private Task<ApiProblem?> RefusalAsync<T>(T? request, CancellationToken ct) => ServerWrites.RefusalAsync(accessor.HttpContext, policy: null, request, errors, ct);

    public async Task<ApiResult<MpMailChoiceResponse>> GetMineAsync(CancellationToken cancellationToken = default) =>
        accessor.HttpContext?.User is { } user
            ? errors.ToApiResult(await host.MineAsync(user, cancellationToken), c => c)
            : ApiResult<MpMailChoiceResponse>.Fail(errors.ToProblem(Error.Unauthorized("auth.required")));

    public Task<ApiResult<MpMailChoiceResponse>> SetMineAsync(MpMailFrequencyRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpMailApi>();

    public async Task<ApiResult<MpOfficeCopiesResponse>> GetOfficeCopiesAsync(CancellationToken cancellationToken = default) =>
        accessor.HttpContext?.User is { } user
            ? errors.ToApiResult(await host.OfficeCopiesAsync(user, null, cancellationToken), c => c)
            : ApiResult<MpOfficeCopiesResponse>.Fail(errors.ToProblem(Error.Unauthorized("auth.required")));

    public Task<ApiResult<MpOfficeCopiesResponse>> SetOfficeCopiesAsync(MpMailFrequencyRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpMailApi>();
}

/// <summary>Server-side <see cref="IMpSendingAdminApi"/> for the administrators' screens' first render: reads only.</summary>
internal sealed class ServerMpSendingAdminApi(
    IMpMailAdministration admin, IHttpContextAccessor accessor, ErrorMapper errors) : IMpSendingAdminApi
{
    public async Task<ApiResult<IntroductionResponse>> GetIntroductionAsync(CancellationToken cancellationToken = default) =>
        !await IsAdministratorAsync()
            ? Refused<IntroductionResponse>()
            : ApiResult<IntroductionResponse>.Ok(MpSendingMapping.Map(await admin.IntroductionAsync(cancellationToken)));

    public Task<ApiResult<IntroductionVersionResponse>> SaveIntroductionAsync(IntroductionRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpSendingAdminApi>();

    public Task<ApiResult> SendIntroductionTestAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpSendingAdminApi>();

    public Task<ApiResult<IntroductionSentResponse>> SendIntroductionAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpSendingAdminApi>();

    public async Task<ApiResult<SuppressionResponse>> GetSuppressionAsync(CancellationToken cancellationToken = default) =>
        !await IsAdministratorAsync()
            ? Refused<SuppressionResponse>()
            : ApiResult<SuppressionResponse>.Ok(MpSendingMapping.Map(await admin.SuppressionAsync(cancellationToken)));

    public Task<ApiResult> SuppressAsync(SuppressRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpSendingAdminApi>();

    public Task<ApiResult> UnsuppressAsync(UnsuppressRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpSendingAdminApi>();

    private ApiResult<T> Refused<T>() => ApiResult<T>.Fail(errors.ToProblem(Error.Forbidden("forbidden")));

    private async Task<bool> IsAdministratorAsync()
    {
        var http = accessor.HttpContext;
        if (http is null)
        {
            return false;
        }

        var authorization = http.RequestServices.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
        return (await authorization.AuthorizeAsync(http.User, http, Policies.Administrator)).Succeeded;
    }
}

internal static class MpSendingMapping
{
    public static IntroductionResponse Map(IntroductionState s) =>
        new(s.Current is { } c ? DigestMapping.Map(c) : null, s.Sent.Select(DigestMapping.Map).ToList(), s.WouldGoTo, s.MailMayLeave);

    public static SuppressionResponse Map(SuppressionView v) =>
        new(v.Mps.Select(m => new SuppressedMpResponse(m.EntryId, m.Slug, m.FirstName, m.LastName, m.Reason, m.Since)).ToList(), v.Others);

    public static IntroductionDraft Draft(IntroductionRequest? r) =>
        new(r?.Subject ?? "", r?.Text ?? "", r?.SignerName ?? "", r?.SignerRole ?? "");
}
