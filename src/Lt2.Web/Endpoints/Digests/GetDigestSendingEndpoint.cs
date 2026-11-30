using Lt2.Api.Contracts.Digests;
using Lt2.SharedKernel;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Digests;

/// <summary><c>GET /api/v1/digests/sending</c>: only sending as it is now (design 8.19.1: <c>off</c> or <c>automatic</c>). Public.</summary>
internal static class GetDigestSendingEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(DigestRoutes.Sending), HandleAsync)
            .WithName("GetDigestSending")
            .WithTags("Digests")
            .AllowAnonymous()
            .Produces<DigestSendingResponse>();

    private static async Task<IResult> HandleAsync(HttpContext http, DigestReads reads, ErrorMapper errors, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.SendingAsync(ct), maxAgeSeconds: 0);
}
