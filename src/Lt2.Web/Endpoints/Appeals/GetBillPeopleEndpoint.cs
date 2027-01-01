using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Appeals;

/// <summary>
/// <c>GET /api/v1/bills/{number}/people?words=</c> (design 8.36): the members with a public profile whom the caller's text about the bill
/// may mention: those who wrote on it or, with words, those found by name. Members only; never cached.
/// </summary>
internal static class GetBillPeopleEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(AppealRoutes.People), HandleAsync)
            .WithName("GetBillPeople")
            .WithTags("Appeals")
            .RequireAuthorization(Policies.Member)
            .RequireRateLimiting(RateLimitPolicies.OwnRead)
            .Produces<BillPeopleResponse>()
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

    private static async Task<IResult> HandleAsync(string number, string? words, AppealsReads reads, ErrorMapper errors, CancellationToken cancellationToken) =>
        errors.ToResult(await reads.PeopleAsync(number, words, cancellationToken));
}
