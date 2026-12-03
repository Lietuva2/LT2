using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Meta;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Parliament;

/// <summary>
/// <c>GET /api/v1/meta/imports/log?day=yyyy-MM-dd</c>: the Seimas import's runs of a Vilnius day (today without one) and what each
/// brought (design 7.2). Public, cached with an ETag (design 7.4).
/// </summary>
internal static class GetImportLogEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.ImportLog), HandleAsync)
            .WithName("GetImportLog")
            .WithTags("Meta")
            .AllowAnonymous()
            .Produces<ImportLogResponse>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status400BadRequest);

    private static async Task<IResult> HandleAsync(HttpContext http, ParliamentReads reads, ErrorMapper errors, DateOnly? day, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.ImportLogAsync(day, ct));
}
