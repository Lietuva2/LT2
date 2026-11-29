using System.Globalization;
using Lt2.Api.Contracts.Digests;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Digests;

/// <summary><c>GET /api/v1/digests/{date}</c>: the summaries made that day (yyyy-MM-dd), frozen, without MP-specific figures (design 8.7).</summary>
internal static class GetDigestEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(DigestRoutes.Digest), HandleAsync)
            .WithName("GetDigest")
            .WithTags("Digests")
            .AllowAnonymous()
            .Produces<IReadOnlyList<DigestRunResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(HttpContext http, string date, DigestReads reads, ErrorMapper errors, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.OnDateAsync(DigestReads.Day(date), ct), maxAgeSeconds: 0);
}
