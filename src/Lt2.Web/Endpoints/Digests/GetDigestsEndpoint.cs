using Lt2.Api.Contracts.Digests;
using Lt2.Notifications;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Digests;

/// <summary><c>GET /api/v1/digests</c>: every summary made, newest first, as its public copy (design 8.7, 8.8). In M2a all are dry runs.</summary>
internal static class GetDigestsEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(DigestRoutes.Digests), HandleAsync)
            .WithName("GetDigests")
            .WithTags("Digests")
            .AllowAnonymous()
            .Produces<IReadOnlyList<DigestRunResponse>>();

    private static async Task<IResult> HandleAsync(HttpContext http, DigestReads reads, ErrorMapper errors, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.DigestsAsync(ct), maxAgeSeconds: 0);
}