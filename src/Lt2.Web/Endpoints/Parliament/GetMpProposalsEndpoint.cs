using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Parliament;

/// <summary>
/// <c>GET /api/v1/mps/{slug}/proposals?limit=</c>: the bills an MP made proposals to (data.gov.lt), latest first, <c>limit</c> of
/// them (<see cref="ProposalLimits"/>: 5 by default, at most 2 000), with how many bills in all (design 7.3, 7.4). The limit is
/// taken as text, so one the API would not make is the default. Public, cached with an ETag.
/// </summary>
internal static class GetMpProposalsEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.MpProposals), HandleAsync)
            .WithName("GetMpProposals")
            .WithTags("Parliament")
            .AllowAnonymous()
            .Produces<MpProposalsResponse>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(HttpContext http, ParliamentReads reads, ErrorMapper errors, string slug, string? limit, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.MpProposalsAsync(slug, VoteListQuery.Number(limit), ct));
}
