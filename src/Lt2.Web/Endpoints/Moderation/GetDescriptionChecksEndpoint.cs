using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Appeals;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Moderation;

/// <summary>
/// <c>GET /api/v1/moderation/description-checks</c>: "Tikrintini aprašymai", bills whose description was made or last checked
/// before their Svarstymas or before their adopted law was published, the longest waiting first, then the AI texts nobody has read (design 8.13.3).
/// </summary>
internal static class GetDescriptionChecksEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(AppealRoutes.DescriptionChecks), HandleAsync)
            .WithName("GetDescriptionChecks")
            .WithTags("Moderation")
            .RequireAuthorization(Policies.Moderator)
            .Produces<DescriptionChecksResponse>();

    private static async Task<IResult> HandleAsync(ModerationReads reads, ErrorMapper errors, CancellationToken cancellationToken) =>
        errors.ToResult(await reads.DescriptionChecksAsync(cancellationToken));
}
