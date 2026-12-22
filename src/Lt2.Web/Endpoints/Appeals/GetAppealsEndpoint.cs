using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Appeals;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Appeals;

/// <summary>
/// <c>GET /api/v1/appeals?q=&amp;planned=&amp;committee=&amp;inCommittee=&amp;mine=&amp;broadInterest=&amp;tab=&amp;sort=&amp;cursor=&amp;limit=</c>: active bills with both
/// sides' counts and their arguments, by activity (the default), participants, arguments or planned date; a search by number or
/// title, those planned soon, those a committee leads or with a committee day within 14 days (design 8.32.4), those marked "Aktualus daugeliui" (8.13.4), or the closed
/// tab (design 8.12.5); <c>limit</c> of them (20 by default, at most 200: <see cref="BillListLimits"/>).
/// Public and the same for everyone, except with <c>mine=true</c> ("Tik mano"): only the bills the signed-in member follows,
/// the caller's own answer, never cached (401 for a visitor). A row whose threshold is reached carries the summary it names (design 8.12.2,
/// <see cref="RowSummaries"/>), and every row the organisations with a public statement on its bill, as the agenda's rows
/// (<see cref="BillListReads"/>).
/// </summary>
internal static class GetAppealsEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(AppealRoutes.Appeals), HandleAsync)
            .WithName("GetAppeals")
            .WithTags("Appeals")
            .AllowAnonymous()
            .Produces<BillListResponse>()
            .Produces(StatusCodes.Status304NotModified);

    private static async Task<IResult> HandleAsync(
        HttpContext http, AppealsReads reads, ErrorMapper errors, string? q, bool? planned, string? tab, string? sort, string? cursor, string? limit, string? committee,
        bool? inCommittee, bool? mine, bool? broadInterest, CancellationToken cancellationToken)
    {
        var result = await reads.AppealsAsync(
            q, planned == true, tab == "closed", cursor, sort, BillListLimits.Of(limit), committee, inCommittee == true, mine == true, broadInterest == true, cancellationToken);

        // The member's own list carries no ETag and no public caching: the /api default, no-store, holds.
        return mine == true ? errors.ToResult(result) : PublicJson.From(http, errors, result, maxAgeSeconds: 0);
    }
}
