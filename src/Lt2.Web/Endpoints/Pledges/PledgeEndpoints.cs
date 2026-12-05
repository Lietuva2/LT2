using System.Security.Claims;
using Lt2.Api.Contracts.Pledges;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Pledges;

/// <summary>
/// Design 8.30: <c>GET /api/v1/pledges/campaign</c> (anyone), <c>POST /api/v1/pledges</c> (a member: 204, applied; a visitor:
/// 202, a code is on its way or would be, with the bot check), <c>POST …/confirm</c> (the code), <c>POST …/withdraw</c> (a
/// member); for administrators in a staff-passkey session <c>GET|POST /api/v1/admin/pledges/campaigns</c>, <c>PUT …/{id}</c>,
/// <c>POST …/{id}/close</c> and <c>PUT …/{id}/received</c>. No address is ever answered or logged.
/// </summary>
internal static class PledgeEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(PledgeRoutes.Campaign), async (ClaimsPrincipal user, PledgeReads reads, ErrorMapper errors, CancellationToken ct) =>
                errors.ToResult(await reads.CampaignAsync(user, ct)))
            .WithName("GetPledgeCampaign")
            .WithTags("Pledges")
            .AllowAnonymous()
            .Produces<PledgeCampaignResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost(ApiEndpoints.Relative(PledgeRoutes.Pledge), async (PledgeRequest request, ClaimsPrincipal user, PledgeReads reads, ErrorMapper errors, CancellationToken ct) =>
            {
                var result = await reads.PledgeAsync(user, request, ct);
                return !result.IsSuccess ? errors.ToResult(result.Error!)
                    : result.Value ? TypedResults.NoContent() : TypedResults.StatusCode(StatusCodes.Status202Accepted);
            })
            .WithName("Pledge")
            .WithTags("Pledges")
            .AllowAnonymous()
            .WithValidation<PledgeRequest>()
            .RequireRateLimiting(RateLimitPolicies.CodeRequest)
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost(ApiEndpoints.Relative(PledgeRoutes.Confirm), async (PledgeConfirmRequest request, PledgeReads reads, ErrorMapper errors, CancellationToken ct) =>
                errors.ToResult(await reads.ConfirmAsync(request, ct)))
            .WithName("ConfirmPledge")
            .WithTags("Pledges")
            .AllowAnonymous()
            .WithValidation<PledgeConfirmRequest>()
            .RequireRateLimiting(RateLimitPolicies.SignIn)
            .Produces<PledgeConfirmedResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost(ApiEndpoints.Relative(PledgeRoutes.Withdraw), async (ClaimsPrincipal user, PledgeReads reads, ErrorMapper errors, CancellationToken ct) =>
                AccountAnswers.NoContent(errors, await reads.WithdrawAsync(user, ct)))
            .WithName("WithdrawPledge")
            .WithTags("Pledges")
            .RequireAuthorization(Policies.Member)
            .RequireRateLimiting(RateLimitPolicies.Participation)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGet(ApiEndpoints.Relative(PledgeRoutes.AdminCampaigns), async (PledgeReads reads, ErrorMapper errors, CancellationToken ct) =>
                errors.ToResult(await reads.CampaignsAsync(ct)))
            .WithName("ListPledgeCampaigns")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .Produces<IReadOnlyList<PledgeCampaignResponse>>();

        api.MapPost(ApiEndpoints.Relative(PledgeRoutes.AdminCampaigns), async (PledgeCampaignRequest request, ClaimsPrincipal user, HttpContext context, IpHasher ipHasher, IPledges pledges, ErrorMapper errors, CancellationToken ct) =>
            {
                var result = await pledges.OpenAsync(Draft(request), Actor(user, context, ipHasher), ct);
                return result.IsSuccess
                    ? TypedResults.Created(PledgeRoutes.AdminCampaignOf(result.Value), new PledgeCampaignCreatedResponse(result.Value))
                    : errors.ToResult(result.Error!);
            })
            .WithName("OpenPledgeCampaign")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .WithValidation<PledgeCampaignRequest>()
            .Produces<PledgeCampaignCreatedResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPut(ApiEndpoints.Relative(PledgeRoutes.AdminCampaign), async (Guid id, PledgeCampaignRequest request, ClaimsPrincipal user, HttpContext context, IpHasher ipHasher, IPledges pledges, ErrorMapper errors, CancellationToken ct) =>
                AccountAnswers.NoContent(errors, await pledges.EditAsync(id, Draft(request), Actor(user, context, ipHasher), ct)))
            .WithName("EditPledgeCampaign")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .WithValidation<PledgeCampaignRequest>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost(ApiEndpoints.Relative(PledgeRoutes.AdminClose), async (Guid id, PledgeCloseRequest request, ClaimsPrincipal user, HttpContext context, IpHasher ipHasher, IPledges pledges, ErrorMapper errors, CancellationToken ct) =>
                AccountAnswers.NoContent(errors, await pledges.CloseAsync(id, request.Outcome, request.PaymentDetails, Actor(user, context, ipHasher), ct)))
            .WithName("ClosePledgeCampaign")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .WithValidation<PledgeCloseRequest>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPut(ApiEndpoints.Relative(PledgeRoutes.AdminReceived), async (Guid id, PledgeReceivedRequest request, ClaimsPrincipal user, HttpContext context, IpHasher ipHasher, IPledges pledges, ErrorMapper errors, CancellationToken ct) =>
                AccountAnswers.NoContent(errors, await pledges.SetReceivedAsync(id, request.Received, Actor(user, context, ipHasher), ct)))
            .WithName("SetPledgeCampaignReceived")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Design 8.30.5: anyone may start a payment through Paysera; nothing counts until Paysera's webhook says so.
        api.MapPost(ApiEndpoints.Relative(PledgeRoutes.Pay), async (PledgePayRequest request, PledgeReads reads, ErrorMapper errors, CancellationToken ct) =>
                errors.ToResult(await reads.PayAsync(request, ct)))
            .WithName("PayPledge")
            .WithTags("Pledges")
            .AllowAnonymous()
            .WithValidation<PledgePayRequest>()
            .RequireRateLimiting(RateLimitPolicies.PledgeForm)
            .Produces<PledgePayResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        MapPayments(api);
    }

    private static void MapPayments(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(PledgeRoutes.AdminPayments), async (Guid id, string? code, IPledges pledges, ErrorMapper errors, CancellationToken ct) =>
            {
                var found = await pledges.PaymentAsync(id, code ?? "", ct);
                return found.IsSuccess ? Results.Ok(PledgeReads.Map(found.Value)) : errors.ToResult(found.Error!);
            })
            .WithName("GetPledgePayment")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .Produces<PledgePaymentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost(ApiEndpoints.Relative(PledgeRoutes.AdminPayments), async (Guid id, PledgePaymentRequest request, ClaimsPrincipal user, HttpContext context, IpHasher ipHasher, IPledges pledges, ErrorMapper errors, CancellationToken ct) =>
            {
                var done = await pledges.AddPaymentAsync(id, request.Reference, request.Add, Actor(user, context, ipHasher), ct);
                return done.IsSuccess ? Results.Ok(PledgeReads.Map(done.Value)) : errors.ToResult(done.Error!);
            })
            .WithName("AddPledgePayment")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .WithValidation<PledgePaymentRequest>()
            .Produces<PledgePaymentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost(ApiEndpoints.Relative(PledgeRoutes.AdminImport), async (Guid id, PledgeImportRequest request, ClaimsPrincipal user, HttpContext context, IpHasher ipHasher, IPledges pledges, ErrorMapper errors, CancellationToken ct) =>
            {
                var lines = request.Lines.Select(l => new PledgeImportItem(l.Key, l.Reference, l.Euros)).ToList();
                var done = await pledges.ImportPaymentsAsync(id, lines, request.Apply, Actor(user, context, ipHasher), ct);
                return done.IsSuccess ? Results.Ok(new PledgeImportResponse(done.Value!.Statuses, done.Value.Added, done.Value.Euros)) : errors.ToResult(done.Error!);
            })
            .WithName("ImportPledgePayments")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .WithValidation<PledgeImportRequest>()
            .Produces<PledgeImportResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost(ApiEndpoints.Relative(PledgeRoutes.AdminRemind), async (Guid id, ClaimsPrincipal user, HttpContext context, IpHasher ipHasher, IPledges pledges, ErrorMapper errors, CancellationToken ct) =>
            {
                var done = await pledges.RemindAsync(id, Actor(user, context, ipHasher), ct);
                return done.IsSuccess ? Results.Ok(new PledgeRemindedResponse(done.Value)) : errors.ToResult(done.Error!);
            })
            .WithName("RemindPledgers")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .Produces<PledgeRemindedResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static PledgeCampaignDraft Draft(PledgeCampaignRequest request) => new(request.Title, request.Text, request.Goal, request.LastDay, request.TransferDetails,
        (request.Milestones ?? []).Select(m => new PledgeStep(m.Amount, m.Text ?? "")).ToList());

    private static StaffActor Actor(ClaimsPrincipal user, HttpContext context, IpHasher ipHasher) =>
        new(user.UserId()!.Value, Roles.Administrator, ipHasher.Hash(context));
}

/// <summary>
/// <c>POST /api/v1/pledges/paysera</c> (design 8.30.5): Paysera's webhook. Paysera's server sends neither an Origin header nor an
/// antiforgery token, so like the one-click stops it is mapped on the application, outside the API group's filter; it is
/// signed instead (HMAC-SHA256 of the raw body with the client secret), and counts only what Paysera answers when the order is
/// read back. Answers 401 for a bad signature, 503 when Paysera cannot be read (Paysera tries again), 200 otherwise. The body
/// is never logged.
/// </summary>
internal static class PayseraWebhookEndpoint
{
    /// <summary>The largest body read; Paysera's events are a few kilobytes.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapPost(PledgeRoutes.PayseraWebhook, HandleAsync)
            .WithName("PayseraWebhook").WithTags("Pledges").AllowAnonymous()
            .DisableAntiforgery()
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status503ServiceUnavailable);

    private static async Task<IResult> HandleAsync(HttpContext context, IPledges pledges, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.Request.ContentLength is > MaxBodyBytes)
        {
            return TypedResults.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await context.Request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
            {
                return TypedResults.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            buffer.Write(chunk, 0, read);
        }

        var done = await pledges.PaymentCallbackAsync(
            context.Request.Headers["X-Paysera-Callback-Id"].ToString(), buffer.ToArray(), context.Request.Headers["X-Paysera-Signature"].ToString(), ct);
        if (done.IsSuccess)
        {
            return TypedResults.Ok();
        }

        return done.Error!.Kind == ErrorKind.Unauthorized
            ? TypedResults.StatusCode(StatusCodes.Status401Unauthorized)
            : TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
}
