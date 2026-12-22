using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Appeals;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Moderation;

/// <summary>
/// <c>GET /api/v1/moderation/undescribed</c>: "Projektai be aprašymo", bills without a description that members asked one for or
/// people pay attention to, the most asks first (design 8.3). Only the counts the bills' pages show; nobody's position.
/// </summary>
internal static class GetUndescribedEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(AppealRoutes.Undescribed), HandleAsync)
            .WithName("GetUndescribed")
            .WithTags("Moderation")
            .RequireAuthorization(Policies.Moderator)
            .Produces<UndescribedBillsResponse>();

    private static async Task<IResult> HandleAsync(ModerationReads reads, ErrorMapper errors, CancellationToken cancellationToken) =>
        errors.ToResult(await reads.UndescribedAsync(cancellationToken));
}
