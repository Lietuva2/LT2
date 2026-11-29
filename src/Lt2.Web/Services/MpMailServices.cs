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
/// The handler of MP mail (design 8.19.4, 8.19.5), the one place each operation is written: <c>Endpoints/MpMail</c> and
/// <see cref="ServerMpMailApi"/> both call it. The token operations are anonymous (the token is the key; the endpoint's and
/// the page's limits and validators stand around them). The linked account's choice goes through Identity's link, read from
/// the database per request (the MP's account or an office member, a passkey session); the account's reads apply the
/// members' policy to the current request themselves (<c>auth.required</c>, <c>forbidden</c>), and over HTTP the endpoint's
/// <c>RequireAuthorization</c> answers first. The administrator's test copy goes to the administrator's own address, which
/// only Identity knows.
/// </summary>
internal sealed class MpMailReads(IMpMail mail, IPoliticians politicians, IIdentityModule identity, IMpMailAdministration admin, IHttpContextAccessor accessor)
{
    public static readonly Error NotLinked = Error.NotFound("mp.not-linked");

    public static readonly Error NotOffice = Error.NotFound("mp.not-office");

    public static MpMailChoiceResponse Map(MpMailChoice c, bool withExtra = true) =>
        new(c.Slug, c.FirstName, c.LastName, c.Frequency, withExtra ? c.ExtraAddress : null, withExtra && c.ExtraConfirmed);

    public async Task<Result<MpMailChoiceResponse>> GetAsync(string token, CancellationToken ct) =>
        Choice(await mail.GetAsync(token, ct));

    public async Task<Result<MpMailChoiceResponse>> SetFrequencyAsync(string token, string frequency, CancellationToken ct) =>
        Choice(await mail.SetFrequencyAsync(token, frequency, ct));

    public Task<Result<Unit>> RenewAsync(string token, CancellationToken ct) => mail.RenewAsync(token, ct);

    public async Task<Result<MpMailChoiceResponse>> AskExtraAsync(string token, string address, CancellationToken ct) =>
        Choice(await mail.AskExtraAsync(token, address, ct));

    public async Task<Result<MpMailChoiceResponse>> RemoveExtraAsync(string token, CancellationToken ct) =>
        Choice(await mail.RemoveExtraAsync(token, ct));

    public async Task<Result<MpMailChoiceResponse>> ConfirmExtraAsync(string token, CancellationToken ct) =>
        Choice(await mail.ConfirmExtraAsync(token, ct));

    public Task<Result<Unit>> StopCopiesAsync(string token, CancellationToken ct) => mail.StopCopiesAsync(token, ct);

    /// <summary>The one-click stop (RFC 8058): "Nesiųsti" for the token's MP.</summary>
    public Task<Result<Unit>> StopAsync(string token, CancellationToken ct) => mail.StopAsync(token, ct);

    /// <summary>The linked account's MP's choice; in a passkey session only, as for speaking for the MP (design 8.19.4).</summary>
    public async Task<Result<MpMailChoiceResponse>> MineAsync(CancellationToken ct)
    {
        if (await MemberAsync() is not { } user)
        {
            return Refused();
        }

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
    public async Task<Result<MpOfficeCopiesResponse>> OfficeCopiesAsync(CancellationToken ct) =>
        await MemberAsync() is { } user ? await OfficeCopiesAsync(user, null, ct) : Refused();

    /// <summary>Sets the office member's copies (<see cref="OfficeCopiesAsync(CancellationToken)"/>); sent by the browser only.</summary>
    public Task<Result<MpOfficeCopiesResponse>> SetOfficeCopiesAsync(ClaimsPrincipal user, string frequency, CancellationToken ct) =>
        OfficeCopiesAsync(user, frequency, ct);

    /// <summary>The test copy goes to the signed-in administrator's own address (design 8.19.5).</summary>
    public async Task<Result<Unit>> TestAsync(ClaimsPrincipal user, StaffActor administrator, CancellationToken ct)
    {
        var account = await identity.GetAccountAsync(user, withMp: false, ct);
        return account.IsSuccess ? await admin.SendIntroductionTestAsync(account.Value.Email, administrator, ct) : account.Error!;
    }

    private async Task<Result<MpOfficeCopiesResponse>> OfficeCopiesAsync(ClaimsPrincipal user, string? frequency, CancellationToken ct)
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

    private async Task<Result<MpSpeaker>> SpeakerAsync(ClaimsPrincipal user, CancellationToken ct) =>
        await politicians.SpeakerAsync(user, ct) is not { } speaker ? NotLinked
        : !speaker.MayWrite ? Error.Forbidden(PoliticianAccessCodes.PasskeyRequired)
        : speaker;

    /// <summary>The signed-in person of the current request when the members' policy lets them in.</summary>
    private async Task<ClaimsPrincipal?> MemberAsync() =>
        accessor.HttpContext?.User is { } user && user.UserId() is not null && await ServerStaff.IsAllowedAsync(accessor, Policies.Member) ? user : null;

    private Error Refused() => accessor.HttpContext?.User.UserId() is null ? Error.Unauthorized("auth.required") : Error.Forbidden("forbidden");

    private static Result<MpMailChoiceResponse> Choice(Result<MpMailChoice> result) => result.IsSuccess ? Map(result.Value) : result.Error!;
}

/// <summary>
/// Server-side <see cref="IMpMailApi"/>: the token pages (server-rendered, design 8.19.4) and the linked account's island's
/// first read, through <see cref="MpMailReads"/>. The token pages' forms write here with the endpoints' checks: the same
/// validators (<see cref="ServerWrites.RefusalAsync{T}"/>) and the same limits, which the pages carry themselves
/// (<c>RateLimitPolicies.MpMail</c> per address, <c>MpMailTokens</c> per token). The linked account's writes are sent by the
/// browser over HTTP.
/// </summary>
internal sealed class ServerMpMailApi(MpMailReads reads, IHttpContextAccessor accessor, ErrorMapper errors) : IMpMailApi
{
    public async Task<ApiResult<MpMailChoiceResponse>> GetAsync(string token, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.GetAsync(token, cancellationToken));

    public async Task<ApiResult<MpMailChoiceResponse>> SetFrequencyAsync(string token, MpMailFrequencyRequest request, CancellationToken cancellationToken = default) =>
        await RefusalAsync(request, cancellationToken) is { } refused
            ? ApiResult<MpMailChoiceResponse>.Fail(refused)
            : errors.ToApiResult(await reads.SetFrequencyAsync(token, request.Frequency, cancellationToken));

    public async Task<ApiResult> RenewAsync(string token, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.RenewAsync(token, cancellationToken));

    public async Task<ApiResult<MpMailChoiceResponse>> AskExtraAsync(string token, MpMailExtraRequest request, CancellationToken cancellationToken = default) =>
        await RefusalAsync(request, cancellationToken) is { } refused
            ? ApiResult<MpMailChoiceResponse>.Fail(refused)
            : errors.ToApiResult(await reads.AskExtraAsync(token, request.Address, cancellationToken));

    public async Task<ApiResult<MpMailChoiceResponse>> RemoveExtraAsync(string token, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.RemoveExtraAsync(token, cancellationToken));

    public async Task<ApiResult<MpMailChoiceResponse>> ConfirmExtraAsync(MpMailTokenRequest request, CancellationToken cancellationToken = default) =>
        await RefusalAsync(request, cancellationToken) is { } refused
            ? ApiResult<MpMailChoiceResponse>.Fail(refused)
            : errors.ToApiResult(await reads.ConfirmExtraAsync(request.Token, cancellationToken));

    public async Task<ApiResult> StopCopiesAsync(MpMailTokenRequest request, CancellationToken cancellationToken = default) =>
        await RefusalAsync(request, cancellationToken) is { } refused
            ? ApiResult.Fail(refused)
            : errors.ToApiResult(await reads.StopCopiesAsync(request.Token, cancellationToken));

    /// <summary>The endpoints' validator for the request; the token routes are anonymous, so no policy.</summary>
    private Task<ApiProblem?> RefusalAsync<T>(T? request, CancellationToken ct) => ServerWrites.RefusalAsync(accessor.HttpContext, policy: null, request, errors, ct);

    public async Task<ApiResult<MpMailChoiceResponse>> GetMineAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MineAsync(cancellationToken));

    public Task<ApiResult<MpMailChoiceResponse>> SetMineAsync(MpMailFrequencyRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpMailApi>();

    public async Task<ApiResult<MpOfficeCopiesResponse>> GetOfficeCopiesAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.OfficeCopiesAsync(cancellationToken));

    public Task<ApiResult<MpOfficeCopiesResponse>> SetOfficeCopiesAsync(MpMailFrequencyRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpMailApi>();
}

/// <summary>
/// The handler of the administrators' MP mail reads (design 8.19.5, 8.19.6): <c>MpSendingAdminEndpoints</c> and
/// <see cref="ServerMpSendingAdminApi"/> call it. It applies the administrators' policy to the current request itself
/// (<c>forbidden</c>); over HTTP the endpoint's <c>RequireAuthorization</c> answers first.
/// </summary>
internal sealed class MpSendingAdminReads(IMpMailAdministration admin, IHttpContextAccessor accessor)
{
    public async Task<Result<IntroductionResponse>> IntroductionAsync(CancellationToken ct) =>
        await IsAdministratorAsync() ? MpSendingMapping.Map(await admin.IntroductionAsync(ct)) : Error.Forbidden("forbidden");

    public async Task<Result<SuppressionResponse>> SuppressionAsync(CancellationToken ct) =>
        await IsAdministratorAsync() ? MpSendingMapping.Map(await admin.SuppressionAsync(ct)) : Error.Forbidden("forbidden");

    private Task<bool> IsAdministratorAsync() => ServerStaff.IsAllowedAsync(accessor, Policies.Administrator);
}

/// <summary>Server-side <see cref="IMpSendingAdminApi"/> for the administrators' screens' first render: reads only, through <see cref="MpSendingAdminReads"/>.</summary>
internal sealed class ServerMpSendingAdminApi(MpSendingAdminReads reads, ErrorMapper errors) : IMpSendingAdminApi
{
    public async Task<ApiResult<IntroductionResponse>> GetIntroductionAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.IntroductionAsync(cancellationToken));

    public Task<ApiResult<IntroductionVersionResponse>> SaveIntroductionAsync(IntroductionRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpSendingAdminApi>();

    public Task<ApiResult> SendIntroductionTestAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpSendingAdminApi>();

    public Task<ApiResult<IntroductionSentResponse>> SendIntroductionAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpSendingAdminApi>();

    public async Task<ApiResult<SuppressionResponse>> GetSuppressionAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.SuppressionAsync(cancellationToken));

    public Task<ApiResult> SuppressAsync(SuppressRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpSendingAdminApi>();

    public Task<ApiResult> UnsuppressAsync(UnsuppressRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpSendingAdminApi>();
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
