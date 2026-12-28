using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Me;

/// <summary>
/// <c>GET /api/v1/me/phone-notices</c>, <c>PUT …/devices</c> and <c>DELETE …/devices/{id}</c> (design 8.34): the browsers the
/// member turned phone notifications on in. The Notifications module checks the subscription (<c>push.*</c>); the shared
/// per-account limit (<see cref="RateLimitPolicies.Participation"/>) only guards against a runaway script. No other member's page
/// changes with them.
/// </summary>
internal static class PhoneNoticesEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(PhoneNoticeRoutes.Mine), GetAsync)
            .WithName("GetPhoneNotices").WithTags("Me").RequireAuthorization(Policies.Member).Produces<PhoneNoticesResponse>();
        api.MapPut(ApiEndpoints.Relative(PhoneNoticeRoutes.Devices), AddAsync)
            .WithName("AddPhoneNoticeDevice").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation)
            .WithMetadata(ChangesNoPage.Instance).Produces(StatusCodes.Status204NoContent).ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        api.MapDelete(ApiEndpoints.Relative(PhoneNoticeRoutes.Device), RemoveAsync)
            .WithName("RemovePhoneNoticeDevice").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation)
            .WithMetadata(ChangesNoPage.Instance).Produces(StatusCodes.Status204NoContent);
    }

    private static async Task<IResult> GetAsync(PhoneNoticeReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.MineAsync(ct));

    private static async Task<IResult> AddAsync(PhoneDeviceRequest request, ClaimsPrincipal user, IPushNotices push, ErrorMapper errors, CancellationToken ct)
    {
        var result = await push.AddAsync(user.UserId()!.Value, request.Endpoint, request.P256dh, request.Auth, request.Replaces, ct);
        return result.IsSuccess ? TypedResults.NoContent() : errors.ToResult(result.Error!);
    }

    private static async Task<IResult> RemoveAsync(string id, ClaimsPrincipal user, IPushNotices push, CancellationToken ct)
    {
        await push.RemoveAsync(user.UserId()!.Value, id, ct);
        return TypedResults.NoContent();
    }
}
