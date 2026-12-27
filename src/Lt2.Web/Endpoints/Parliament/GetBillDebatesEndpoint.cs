using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Parliament;

/// <summary><c>GET /api/v1/bills/{number}/debates</c>: what was said about a bill in the Seimas, the latest first (design 8.29.5). Public, cached with an ETag (design 7.4).</summary>
internal static class GetBillDebatesEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.BillDebates), HandleAsync)
            .WithName("GetBillDebates")
            .WithTags("Parliament")
            .AllowAnonymous()
            .Produces<BillDebatesResponse>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(HttpContext http, ParliamentReads reads, ErrorMapper errors, string number, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.BillDebatesAsync(number, ct));
}
