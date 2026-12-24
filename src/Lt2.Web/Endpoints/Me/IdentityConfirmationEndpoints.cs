using System.Security.Claims;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Me;

/// <summary>
/// Confirming one's identity (design 6.2), the member's own:
/// <list type="bullet">
/// <item><c>GET /api/v1/me/identity</c>: whether it is offered, and when the caller confirmed;</item>
/// <item><c>POST /api/v1/me/identity/start</c>: the provider's page to go to, to confirm oneself or to replace a lost passkey, limited per account and in all by settings;</item>
/// <item><c>POST /api/v1/me/identity/complete</c>: what the provider returned with, from the session that started; answers what it was for;</item>
/// <item><c>POST /api/v1/me/identity/passkey-code</c>: an administrator's one-time code for replacing a lost passkey (204);</item>
/// <item><c>DELETE /api/v1/me/identity</c>: the confirmation removed (204), on <c>TermsExemptions.Routes</c> as every withdrawal.</item>
/// </list>
/// Nothing about the person is in any answer.
/// </summary>
internal static class IdentityConfirmationEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(IdentityRoutes.Mine), GetAsync)
            .WithName("GetMyIdentityConfirmation").WithTags("Me").RequireAuthorization(Policies.Member)
            .Produces<IdentityConfirmationResponse>();

        api.MapPost(ApiEndpoints.Relative(IdentityRoutes.Start), StartAsync)
            .WithName("StartIdentityConfirmation").WithTags("Me").RequireAuthorization(Policies.Member)
            .WithValidation<IdentityStartRequest>()
            .RequireRateLimiting(RateLimitPolicies.SignIn)
            .Produces<IdentityStartResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost(ApiEndpoints.Relative(IdentityRoutes.Complete), CompleteAsync)
            .WithName("CompleteIdentityConfirmation").WithTags("Me").RequireAuthorization(Policies.Member)
            .WithValidation<IdentityCompleteRequest>()
            .RequireRateLimiting(RateLimitPolicies.OneTimeCode)
            .Produces<IdentityCompleteResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost(ApiEndpoints.Relative(IdentityRoutes.PasskeyCode), UsePasskeyCodeAsync)
            .WithName("UsePasskeyCode").WithTags("Me").RequireAuthorization(Policies.Member)
            .WithValidation<IdentityPasskeyCodeRequest>()
            .RequireRateLimiting(RateLimitPolicies.OneTimeCode)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapDelete(ApiEndpoints.Relative(IdentityRoutes.Mine), RemoveAsync)
            .WithName("RemoveIdentityConfirmation").WithTags("Me").RequireAuthorization(Policies.Member)
            .Produces(StatusCodes.Status204NoContent);
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, IdentityConfirmations identity, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await identity.MineAsync(user, ct));

    private static async Task<IResult> StartAsync(
        IdentityStartRequest request, ClaimsPrincipal user, IdentityConfirmations identity, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await identity.StartAsync(request, user, ct));

    private static async Task<IResult> CompleteAsync(
        IdentityCompleteRequest request, ClaimsPrincipal user, HttpContext context, IpHasher ipHasher, IdentityConfirmations identity, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await identity.CompleteAsync(request, user, ipHasher.Hash(context), ct));

    private static async Task<IResult> UsePasskeyCodeAsync(
        IdentityPasskeyCodeRequest request, ClaimsPrincipal user, IdentityConfirmations identity, ErrorMapper errors, CancellationToken ct) =>
        AccountAnswers.NoContent(errors, await identity.UsePasskeyCodeAsync(request, user, ct));

    private static async Task<IResult> RemoveAsync(
        ClaimsPrincipal user, HttpContext context, IpHasher ipHasher, IdentityConfirmations identity, ErrorMapper errors, CancellationToken ct) =>
        AccountAnswers.NoContent(errors, await identity.RemoveAsync(user, ipHasher.Hash(context), ct));
}
