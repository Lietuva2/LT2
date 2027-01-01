using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Me;

/// <summary>
/// <c>POST /api/v1/me/news/seen</c> (design 8.35.4): news of the caller's own page that stood on their screen. Kept for 30 days, answered with nothing,
/// and limited per account like the other requests a page makes by itself.
/// </summary>
internal static class NewsSeenEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapPost(ApiEndpoints.Relative(ApiRoutes.Me.NewsSeen), async (NewsSeenRequest request, ClaimsPrincipal user, INewsFeed news, CancellationToken ct) =>
            {
                await news.SeenAsync(user.UserId()!.Value, request.Codes, ct);
                return TypedResults.NoContent();
            })
            .WithName("SeenNews")
            .WithMetadata(ChangesNoPage.Instance)
            .WithTags("Me")
            .WithValidation<NewsSeenRequest>()
            .RequireAuthorization(Policies.Member)
            .RequireRateLimiting(RateLimitPolicies.OwnRead)
            .Produces(StatusCodes.Status204NoContent);
}
