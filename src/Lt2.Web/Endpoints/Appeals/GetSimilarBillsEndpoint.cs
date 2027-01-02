using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Appeals;

/// <summary>
/// <c>GET /api/v1/bills/{number}/similar</c>: up to five open bills like this one by their tags (design 8.13.5). Public and the same for
/// everyone; empty for a bill without tags, or one not known.
/// </summary>
internal static class GetSimilarBillsEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(AppealRoutes.Similar), HandleAsync)
            .WithName("GetSimilarBills")
            .WithTags("Appeals")
            .AllowAnonymous()
            .Produces<IReadOnlyList<SimilarBillResponse>>()
            .Produces(StatusCodes.Status304NotModified);

    private static async Task<IResult> HandleAsync(HttpContext http, string number, AppealsReads reads, ErrorMapper errors, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.SimilarAsync(number, ct), maxAgeSeconds: 0);
}
