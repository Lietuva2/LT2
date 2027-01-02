using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Me;

/// <summary>
/// <c>PUT</c> and <c>DELETE /api/v1/me/similar-bills/{number}/hidden</c> (design 8.35.5): "Man neaktualu" on a bill suggested in "Veikla", and taking it
/// back. The caller's alone: nothing anyone else sees changes.
/// </summary>
internal static class SimilarHiddenEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapPut(ApiEndpoints.Relative(ApiRoutes.Me.SimilarHidden), async (string number, ClaimsPrincipal user, INewsFeed news, ErrorMapper errors, CancellationToken ct) =>
                Answer(await news.HideSimilarAsync(user.UserId()!.Value, number, ct), errors))
            .WithName("HideSimilarBill")
            .WithMetadata(ChangesNoPage.Instance)
            .WithTags("Me")
            .RequireAuthorization(Policies.Member)
            .RequireRateLimiting(RateLimitPolicies.Participation)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapDelete(ApiEndpoints.Relative(ApiRoutes.Me.SimilarHidden), async (string number, ClaimsPrincipal user, INewsFeed news, ErrorMapper errors, CancellationToken ct) =>
                Answer(await news.ShowSimilarAsync(user.UserId()!.Value, number, ct), errors))
            .WithName("ShowSimilarBill")
            .WithMetadata(ChangesNoPage.Instance)
            .WithTags("Me")
            .RequireAuthorization(Policies.Member)
            .RequireRateLimiting(RateLimitPolicies.Participation)
            .Produces(StatusCodes.Status204NoContent);
    }

    private static IResult Answer(Result<Unit> result, ErrorMapper errors) => result.IsSuccess ? TypedResults.NoContent() : errors.ToResult(result.Error!);
}
