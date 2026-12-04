using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Parliament;

/// <summary>
/// <c>GET /api/v1/mps/{slug}/votes?q=&amp;kind=&amp;choice=&amp;until=&amp;limit=&amp;cursor=</c>: the MP's votes, newest first,
/// <c>limit</c> of them (50 by default, at most 300: <see cref="MpVoteLimits"/>), found by the bills' search, the kind of vote
/// (every vote by default), the day and the MP's ballot, with how many each ballot finds (design 7.3, 8.18). The values are
/// taken as text, so one the API would not make falls back to its default instead of an error. Public, cached with an ETag (design 7.4).
/// </summary>
internal static class GetMpVotesEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.MpVotes), HandleAsync)
            .WithName("GetMpVotes")
            .WithTags("Parliament")
            .AllowAnonymous()
            .Produces<MpVotesResponse>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        HttpContext http, ParliamentReads reads, ErrorMapper errors, string slug, string? q, string? kind, string? choice, string? until, string? limit, string? cursor,
        CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.MpVotesAsync(slug, q, kind, choice, VoteListQuery.Until(until), VoteListQuery.Number(limit), cursor, ct));
}
