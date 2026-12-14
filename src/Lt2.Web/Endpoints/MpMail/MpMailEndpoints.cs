using System.Security.Claims;
using Lt2.Api.Contracts.Digests;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.MpMail;

/// <summary>
/// The MP's choices without an account (design 8.19.4, 8.19.7): <c>GET|PUT /api/v1/mp-mail/{token}</c>, <c>POST …/renew</c>,
/// <c>PUT|DELETE …/extra</c>, <c>POST /api/v1/mp-mail/extra/confirm</c> and <c>…/extra/stop</c> (tokens in the body), and the
/// linked account's <c>GET|PUT /api/v1/me/mp/mail</c>. Every one of these writes goes through the API group's same-origin and
/// antiforgery filter; only the one-click stop (<see cref="OneClickStopEndpoint"/>) is mapped outside it. Token routes are
/// limited per client address and per token, answer the same for an unknown and a wrong token, and are never cached.
/// </summary>
internal static class MpMailEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(MpMailRoutes.Token), GetAsync)
            .WithName("GetMpMail").WithTags("MpMail").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.MpMail)
            .Produces<MpMailChoiceResponse>().ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut(ApiEndpoints.Relative(MpMailRoutes.Token), SetAsync)
            .WithName("SetMpMail").WithTags("MpMail").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.MpMail)
            .WithValidation<MpMailFrequencyRequest>()
            .Produces<MpMailChoiceResponse>().ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost(ApiEndpoints.Relative(MpMailRoutes.Renew), RenewAsync)
            .WithName("RenewMpMail").WithTags("MpMail").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.MpMail)
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut(ApiEndpoints.Relative(MpMailRoutes.Extra), AskExtraAsync)
            .WithName("AskMpMailExtra").WithTags("MpMail").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.MpMail)
            .WithValidation<MpMailExtraRequest>()
            .Produces<MpMailChoiceResponse>().ProducesProblem(StatusCodes.Status404NotFound);

        api.MapDelete(ApiEndpoints.Relative(MpMailRoutes.Extra), RemoveExtraAsync)
            .WithName("RemoveMpMailExtra").WithTags("MpMail").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.MpMail)
            .Produces<MpMailChoiceResponse>().ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost(ApiEndpoints.Relative(MpMailRoutes.ConfirmExtra), ConfirmExtraAsync)
            .WithName("ConfirmMpMailExtra").WithTags("MpMail").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.MpMail)
            .WithValidation<MpMailTokenRequest>()
            .Produces<MpMailChoiceResponse>().ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost(ApiEndpoints.Relative(MpMailRoutes.StopCopies), StopCopiesAsync)
            .WithName("StopMpMailCopies").WithTags("MpMail").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.MpMail)
            .WithValidation<MpMailTokenRequest>()
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet(ApiEndpoints.Relative(MpMailRoutes.Mine), MineAsync)
            .WithName("GetMyMpMail").WithTags("MpMail").RequireAuthorization(Policies.Member)
            .Produces<MpMailChoiceResponse>().ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut(ApiEndpoints.Relative(MpMailRoutes.Mine), SetMineAsync)
            .WithName("SetMyMpMail").WithTags("MpMail").RequireAuthorization(Policies.Member)
            .WithValidation<MpMailFrequencyRequest>()
            .Produces<MpMailChoiceResponse>().ProducesProblem(StatusCodes.Status404NotFound);

        // Design 8.19.3 (owner, 2026-11-17): an office member's own copies of the MP's summaries.
        api.MapGet(ApiEndpoints.Relative(MpMailRoutes.OfficeCopies), OfficeCopiesAsync)
            .WithName("GetMyOfficeCopies").WithTags("MpMail").RequireAuthorization(Policies.Member)
            .Produces<MpOfficeCopiesResponse>().ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut(ApiEndpoints.Relative(MpMailRoutes.OfficeCopies), SetOfficeCopiesAsync)
            .WithName("SetMyOfficeCopies").WithTags("MpMail").RequireAuthorization(Policies.Member)
            .WithValidation<MpMailFrequencyRequest>()
            .Produces<MpOfficeCopiesResponse>().ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> OfficeCopiesAsync(MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.OfficeCopiesAsync(ct));

    private static async Task<IResult> SetOfficeCopiesAsync(ClaimsPrincipal user, MpMailFrequencyRequest request, MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.SetOfficeCopiesAsync(user, request.Frequency, ct));

    private static async Task<IResult> GetAsync(string token, MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.GetAsync(token, ct));

    private static async Task<IResult> SetAsync(string token, MpMailFrequencyRequest request, MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.SetFrequencyAsync(token, request.Frequency, ct));

    private static async Task<IResult> RenewAsync(string token, MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        Done(await reads.RenewAsync(token, ct), errors);

    private static async Task<IResult> AskExtraAsync(string token, MpMailExtraRequest request, MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.AskExtraAsync(token, request.Address, ct));

    private static async Task<IResult> RemoveExtraAsync(string token, MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.RemoveExtraAsync(token, ct));

    private static async Task<IResult> ConfirmExtraAsync(MpMailTokenRequest request, MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.ConfirmExtraAsync(request.Token, ct));

    private static async Task<IResult> StopCopiesAsync(MpMailTokenRequest request, MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        Done(await reads.StopCopiesAsync(request.Token, ct), errors);

    private static async Task<IResult> MineAsync(MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.MineAsync(ct));

    private static async Task<IResult> SetMineAsync(ClaimsPrincipal user, MpMailFrequencyRequest request, MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.SetMineAsync(user, request.Frequency, ct));

    internal static IResult Done(Result<Unit> result, ErrorMapper errors) =>
        result.IsSuccess ? TypedResults.NoContent() : errors.ToResult(result.Error!);
}

/// <summary>
/// <c>POST /api/v1/mp-mail/{token}/stop</c>: the one-click stop of RFC 8058, which mail programs send for
/// <c>List-Unsubscribe-Post: List-Unsubscribe=One-Click</c> (design 8.19.4). It is the one write mapped outside the API group's
/// same-origin and antiforgery filter, because a mail program has neither; it reads no body and can do nothing but set
/// "Nesiųsti" for the token's MP. Limited per token only (<see cref="RateLimitPolicies.OneClickStop"/>), since a mail provider
/// posts it from few addresses; the other token routes are limited per address as well.
/// </summary>
internal static class OneClickStopEndpoint
{
    public static void Map(IEndpointRouteBuilder app) =>
        app.MapPost(MpMailRoutes.Stop, HandleAsync)
            .WithName("OneClickStopMpMail").WithTags("MpMail").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.OneClickStop)
            .DisableAntiforgery()
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(string token, MpMailReads reads, ErrorMapper errors, CancellationToken ct) =>
        MpMailEndpoints.Done(await reads.StopAsync(token, ct), errors);
}
