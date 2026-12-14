using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Parliament;

/// <summary>
/// <c>GET /api/v1/bills/{number}/proposals?limit=</c>: a bill's proposals from data.gov.lt, newest first, <c>limit</c> of them
/// (<see cref="ProposalLimits"/>: 5 by default, at most 2 000), with how many it has in all (design 7.2, 8.12.1). The limit is
/// taken as text, so one the API would not make is the default. Public, cached with an ETag (design 7.4).
/// </summary>
internal static class GetBillProposalsEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.BillProposals), HandleAsync)
            .WithName("GetBillProposals")
            .WithTags("Parliament")
            .AllowAnonymous()
            .Produces<BillProposalsResponse>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(HttpContext http, ParliamentReads reads, ErrorMapper errors, string number, string? limit, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.BillProposalsAsync(number, VoteListQuery.Number(limit), ct));
}
