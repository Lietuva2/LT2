using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Pledges;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>
/// The handler of pledges (design 8.30), the one place each operation the server runs is written: <c>PledgeEndpoints</c> and
/// <see cref="ServerPledgeApi"/> call it. A member (the members' role) pledges and withdraws at once with the account's address;
/// anyone else is a visitor, whose pledge or withdrawal waits for the emailed code. The administrators' list applies the
/// administrators' policy to the current request itself (<c>forbidden</c>); over HTTP the endpoint answers first.
/// </summary>
internal sealed class PledgeReads(IPledges pledges, IHttpContextAccessor accessor, IConfiguration configuration)
{
    /// <summary>
    /// Starts a payment through Paysera (design 8.30.5), for anyone: Paysera's page to send the payer to. The addresses Paysera
    /// returns to and calls are this site's own (<c>Site:Address</c>, else the request's host).
    /// </summary>
    public async Task<Result<PledgePayResponse>> PayAsync(PledgePayRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var http = accessor.HttpContext;
        var site = SiteLinks.IsValid(configuration["Site:Address"]) && !string.IsNullOrWhiteSpace(configuration["Site:Address"])
            ? configuration["Site:Address"]
            : http is null ? null : "https://" + http.Request.Host.Value;
        var addresses = new PaymentAddresses(
            SiteLinks.Absolute(site, PledgeRoutes.Paid), SiteLinks.Absolute(site, PledgeRoutes.PayFailed), SiteLinks.Absolute(site, PledgeRoutes.PayseraWebhook));
        var user = http?.User;
        var member = IsMember(user) ? user!.UserId() : null;
        var started = await pledges.StartPaymentAsync(request.Reference, request.Euros, member, addresses, ct);
        return started.IsSuccess ? new PledgePayResponse(started.Value!) : started.Error!;
    }

    public async Task<Result<PledgeCampaignResponse>> CampaignAsync(ClaimsPrincipal? user, CancellationToken ct) => await CampaignAsync(user, null, ct);

    /// <summary>The campaign; with a payment's reference, also whether that payment came in (design 8.30.5, back from Paysera).</summary>
    public async Task<Result<PledgeCampaignResponse>> CampaignAsync(ClaimsPrincipal? user, string? paymentReference, CancellationToken ct)
    {
        var campaign = await pledges.CurrentAsync(ct);
        if (campaign is null)
        {
            return Error.NotFound("pledge.no-campaign");
        }

        // Design 8.30.2 (owner, 2026-12-14): a member's own pledge also while the campaign awaits its outcome and after it closed
        // reached, so it can be withdrawn there.
        var withdrawable = campaign.State != CampaignStates.Closed || campaign.Outcome == CampaignOutcomes.Reached;
        var member = withdrawable && IsMember(user) ? user!.UserId() : null;
        var mine = member is { } userId ? await pledges.MineAsync(userId, ct) : null;
        var gave = campaign.State == CampaignStates.Open && member is { } giver && mine is null && await pledges.GaveAsync(giver, ct);
        var received = string.IsNullOrWhiteSpace(paymentReference) ? null : await pledges.PaymentReceivedAsync(paymentReference.Trim(), ct);
        // Back from a counted payment, a member who may show "Rėmėjas" and does not yet is offered it (owner, 2026-12-06).
        var shown = received == true && IsMember(user) && user!.UserId() is { } supporter ? await pledges.SupporterShownAsync(supporter, ct) : null;
        return Map(campaign, mine) with { Gave = gave, PaymentReceived = received, OfferSupporter = shown is not null, SupporterShown = shown == true };
    }

    /// <summary>The campaigns before the current one whose pledges can still be withdrawn (design 8.30.2): a member's own, or a visitor's choice.</summary>
    public async Task<Result<IReadOnlyList<EarlierPledgeResponse>>> EarlierAsync(ClaimsPrincipal? user, CancellationToken ct) =>
        Result<IReadOnlyList<EarlierPledgeResponse>>.Success((await pledges.EarlierAsync(IsMember(user) ? user!.UserId() : null, ct))
            .Select(e => new EarlierPledgeResponse(e.CampaignId, e.Title, e.ClosedOn, Mine(e.Mine)))
            .ToList());

    /// <summary>A member's pledge or withdrawal (applied), or a visitor's request for the code (the same answer whatever the address).</summary>
    public async Task<Result<bool>> PledgeAsync(ClaimsPrincipal? user, PledgeRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pledge = request.Withdraw ? null : new NewPledge(request.Amount, request.Kind, request.Months);
        if (IsMember(user) && user!.UserId() is { } userId)
        {
            var done = pledge is null ? await pledges.WithdrawAsMemberAsync(userId, request.CampaignId, ct) : await pledges.PledgeAsMemberAsync(userId, pledge, request.CampaignId, ct);
            return done.IsSuccess ? true : done.Error!;
        }

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return Error.Validation("email.invalid", "email");
        }

        var asked = await pledges.RequestAsync(request.Email, pledge, request.CampaignId, request.BotCheck, ct);
        return asked.IsSuccess ? false : asked.Error!;
    }

    public async Task<Result<PledgeConfirmedResponse>> ConfirmAsync(PledgeConfirmRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var done = await pledges.ConfirmAsync(request.Email, request.Code, ct);
        return done.IsSuccess ? new PledgeConfirmedResponse(done.Value) : done.Error!;
    }

    public async Task<Result<Unit>> WithdrawAsync(ClaimsPrincipal? user, PledgeWithdrawRequest request, CancellationToken ct) =>
        IsMember(user) && user!.UserId() is { } userId ? await pledges.WithdrawAsMemberAsync(userId, request.CampaignId, ct) : Error.Forbidden("member.required");

    /// <summary>"Rėmėjas" switched on or off from the page (design 8.25.10, owner 2026-12-06): a member only.</summary>
    public async Task<Result<Unit>> SetSupporterAsync(ClaimsPrincipal? user, PledgeSupporterRequest request, CancellationToken ct) =>
        IsMember(user) && user!.UserId() is { } userId
            ? await pledges.SetSupporterAsync(userId, request.Shown, accessor.HttpContext is { } http ? http.RequestServices.GetRequiredService<IpHasher>().Hash(http) : null, ct)
            : Error.Forbidden("member.required");

    public async Task<Result<IReadOnlyList<PledgeCampaignResponse>>> CampaignsAsync(CancellationToken ct) =>
        await ServerStaff.IsAllowedAsync(accessor, Policies.Administrator)
            ? Result<IReadOnlyList<PledgeCampaignResponse>>.Success((await pledges.CampaignsAsync(ct)).Select(c => Map(c, null)).ToList())
            : Error.Forbidden("forbidden");

    public static PledgeCampaignResponse Map(PledgeCampaignInfo c, PledgeInfo? mine)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new(
            c.Id, c.Title, c.Text, c.Goal, c.LastDay, c.State, c.Outcome, c.Sum, c.Count,
            c.ReceivedPercent, c.PledgedPercent, c.ClosedOn, c.Received, c.ReceivedOn,
            Mine(mine),
            c.GoalPercent, c.Milestones.Select(m => new PledgeMilestoneResponse(m.Amount, m.Text, m.Percent)).ToList(), c.ReceivedTotal, c.Outstanding,
            c.PaysOnline, c.PayLinkSentOn, c.GoalReached)
        {
            EstimateTitle = c.EstimateTitle,
            EstimateNote = c.EstimateNote,
            Costs = c.Costs.Select(x => new PledgeCostResponse(x.Name, x.Note, x.Amount, x.Kind, x.Months, x.Total, x.Milestone)).ToList(),
            ReceivedEntries = c.ReceivedEntries.Select(r => new PledgeReceivedEntryResponse(r.Day, r.Euros, r.Source, r.Note)).ToList(),
        };
    }

    private static MyPledgeResponse? Mine(PledgeInfo? mine) =>
        mine is null ? null : new MyPledgeResponse(mine.Amount, mine.Kind, mine.Months, mine.Reference, mine.Paid, mine.PayNow);

    private static bool IsMember(ClaimsPrincipal? user) => user?.Identity?.IsAuthenticated == true && user.IsInRole(Roles.Member);
}

/// <summary>
/// Server-side <see cref="IPledgeApi"/>: the pledge page's server-rendered forms write here (design 8.30.3), with the endpoint's
/// checks in the endpoint's order (the terms of use for a signed-in session, the shared validator), and the page and the
/// prerendered administrators' page read here, all through <see cref="PledgeReads"/>. The administrators' writes are sent by the
/// browser over HTTP.
/// </summary>
internal sealed class ServerPledgeApi(PledgeReads reads, IHttpContextAccessor accessor, ErrorMapper errors) : IPledgeApi
{
    public async Task<ApiResult<PledgeCampaignResponse>> CampaignAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.CampaignAsync(accessor.HttpContext?.User, cancellationToken));

    public async Task<ApiResult<PledgeCampaignResponse>> CampaignAsync(string? paymentReference, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.CampaignAsync(accessor.HttpContext?.User, paymentReference, cancellationToken));

    public async Task<ApiResult> PledgeAsync(PledgeRequest request, CancellationToken cancellationToken = default)
    {
        if (await RefusalAsync(request, cancellationToken) is { } refused)
        {
            return ApiResult.Fail(refused);
        }

        var result = await reads.PledgeAsync(accessor.HttpContext!.User, request, cancellationToken);
        return result.IsSuccess ? ApiResult.Ok() : ApiResult.Fail(errors.ToProblem(result.Error!));
    }

    public async Task<ApiResult<PledgeConfirmedResponse>> ConfirmAsync(PledgeConfirmRequest request, CancellationToken cancellationToken = default)
    {
        if (await RefusalAsync(request, cancellationToken) is { } refused)
        {
            return ApiResult<PledgeConfirmedResponse>.Fail(refused);
        }

        return errors.ToApiResult(await reads.ConfirmAsync(request, cancellationToken));
    }

    public async Task<ApiResult<IReadOnlyList<EarlierPledgeResponse>>> EarlierAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.EarlierAsync(accessor.HttpContext?.User, cancellationToken));

    public async Task<ApiResult> WithdrawAsync(PledgeWithdrawRequest request, CancellationToken cancellationToken = default)
    {
        if (await RefusalAsync(request, cancellationToken) is { } refused)
        {
            return ApiResult.Fail(refused);
        }

        return errors.ToApiResult(await reads.WithdrawAsync(accessor.HttpContext!.User, request, cancellationToken));
    }

    /// <summary>The page's "Rodyti ženklą „Rėmėjas“" box after a counted payment, ticked or unticked: a server-rendered form's write, with the endpoint's checks.</summary>
    public async Task<ApiResult> SetSupporterAsync(PledgeSupporterRequest request, CancellationToken cancellationToken = default)
    {
        if (await RefusalAsync<object?>(null, cancellationToken, validate: false) is { } refused)
        {
            return ApiResult.Fail(refused);
        }

        return errors.ToApiResult(await reads.SetSupporterAsync(accessor.HttpContext!.User, request, cancellationToken));
    }

    public async Task<ApiResult<IReadOnlyList<PledgeCampaignResponse>>> CampaignsAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.CampaignsAsync(cancellationToken));

    public Task<ApiResult<PledgeCampaignCreatedResponse>> OpenAsync(PledgeCampaignRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IPledgeApi>();

    public Task<ApiResult> EditAsync(Guid id, PledgeCampaignRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IPledgeApi>();

    public Task<ApiResult> CloseAsync(Guid id, PledgeCloseRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IPledgeApi>();

    public Task<ApiResult> AddReceivedAsync(Guid id, PledgeReceivedRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IPledgeApi>();

    public Task<ApiResult<PledgePayLinkResponse>> SendPayLinkAsync(Guid id, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IPledgeApi>();

    /// <summary>The page's "Mokėti per Paysera" forms (design 8.30.5): a server-rendered form's write, with the endpoint's checks.</summary>
    public async Task<ApiResult<PledgePayResponse>> PayAsync(PledgePayRequest request, CancellationToken cancellationToken = default)
    {
        if (await RefusalAsync(request, cancellationToken) is { } refused)
        {
            return ApiResult<PledgePayResponse>.Fail(refused);
        }

        return errors.ToApiResult(await reads.PayAsync(request, cancellationToken));
    }

    /// <summary>
    /// The endpoint's checks for a form's write: the terms of use when signed in (design 8.22.2: the forms do not pass through
    /// the API's <see cref="TermsGate"/>), then the shared validator. No policy: a visitor may write.
    /// </summary>
    private async Task<ApiProblem?> RefusalAsync<T>(T? request, CancellationToken ct, bool validate = true)
    {
        var http = accessor.HttpContext;
        if (http?.User is { Identity.IsAuthenticated: true } user
            && await http.RequestServices.GetRequiredService<IIdentityModule>().TermsRequiredAsync(user, ct))
        {
            return errors.ToProblem(Error.Forbidden(TermsOfUse.RequiredCode));
        }

        return validate ? await ServerWrites.RefusalAsync(http, null, request, errors, ct) : http is null ? errors.ToProblem(Error.Unauthorized("auth.required")) : null;
    }
}
