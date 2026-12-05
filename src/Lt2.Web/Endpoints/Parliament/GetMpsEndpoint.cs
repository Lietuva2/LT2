using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Parliament;

/// <summary>
/// <c>GET /api/v1/mps?faction=&amp;committee=&amp;q=&amp;mine=&amp;cursor=: MPs of the current term, alphabetical</c>. Public, cached
/// with an ETag (design 7.4), except with <c>mine=true</c> ("Tik mano"): only the MPs the signed-in member follows, their own
/// answer, never cached (401 for a visitor).
/// </summary>
internal static class GetMpsEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.Mps), HandleAsync)
            .WithName("GetMps")
            .WithTags("Parliament")
            .AllowAnonymous()
            .Produces<MpListResponse>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        HttpContext http, ParliamentReads reads, ErrorMapper errors, string? faction, string? committee, string? q, string? cursor, bool? mine, CancellationToken ct)
    {
        var result = await reads.MpsAsync(faction, committee, q, cursor, mine == true, ct);
        return mine == true ? errors.ToResult(result) : PublicJson.From(http, errors, result);
    }
}
