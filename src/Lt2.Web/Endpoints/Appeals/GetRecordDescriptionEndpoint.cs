using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Appeals;

/// <summary>
/// <c>GET /api/v1/bills/{number}/record/description</c>: only the record's description, its source and readable title, its
/// status and whether a report about it is open (design 8.13.1, the link previews), without the counts or the arguments.
/// Public and the same for everyone; found and not found as the record.
/// </summary>
internal static class GetRecordDescriptionEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(AppealRoutes.Description), HandleAsync)
            .WithName("GetRecordDescription")
            .WithTags("Appeals")
            .AllowAnonymous()
            .Produces<RecordDescriptionResponse>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(HttpContext http, string number, AppealsReads reads, ErrorMapper errors, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.RecordDescriptionAsync(number, ct), maxAgeSeconds: 0);
}
