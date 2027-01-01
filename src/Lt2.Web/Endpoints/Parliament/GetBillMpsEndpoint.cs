using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Parliament;

/// <summary><c>GET /api/v1/bills/{number}/mps</c>: the MPs a text about the bill may mention, its initiators first (design 8.36). Public, cached with an ETag (design 7.4).</summary>
internal static class GetBillMpsEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.BillMps), HandleAsync)
            .WithName("GetBillMps")
            .WithTags("Parliament")
            .AllowAnonymous()
            .Produces<BillMpsResponse>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(HttpContext http, ParliamentReads reads, ErrorMapper errors, string number, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.BillMpsAsync(number, ct));
}
