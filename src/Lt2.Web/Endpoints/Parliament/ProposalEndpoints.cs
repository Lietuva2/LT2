using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Parliament;
using Lt2.Appeals;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Lt2.Web.Endpoints.Moderation;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Parliament;

/// <summary>
/// Proposals to bills (design 8.33.6). Public, the same for everyone, answered with an ETag and revalidated each time, as their
/// counts change by the minute: <c>GET /api/v1/bills/{number}/proposals?limit=&amp;proposal=</c> (<see cref="ProposalLimits"/>; <c>proposal</c>: one
/// to hold wherever it stands) and
/// <c>GET /api/v1/proposals?q=&amp;committee=</c>, which with <c>mine=true</c> ("Mano") is the member's own answer, never cached (401 for a visitor). A member's own: <c>GET /api/v1/me/proposals</c>, and <c>PUT</c> and <c>DELETE</c> of
/// <c>/bills/{number}/proposals/{id}/support</c>, which answer the counts as they are now. A moderator's: <c>PUT</c> and
/// <c>DELETE</c> of <c>/moderation/proposals/{id}/description</c>, and <c>POST</c> of its <c>/ai</c>, which has the server's AI
/// write it now; audited without the text; and <c>POST /moderation/bills/{number}/conclusions</c>, which has the main committee's
/// conclusions on the bill looked up and read now.
/// </summary>
internal static class ProposalEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.BillProposals), OfBillAsync)
            .WithName("GetBillProposals").WithTags("Parliament").AllowAnonymous()
            .Produces<BillProposalsResponse>().Produces(StatusCodes.Status304NotModified).ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.Proposals), ListAsync)
            .WithName("GetProposals").WithTags("Parliament").AllowAnonymous()
            .Produces<ProposalBillsResponse>().Produces(StatusCodes.Status304NotModified);

        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.MyProposals), MineAsync)
            .WithName("GetMyProposals").WithTags("Appeals").RequireAuthorization(Policies.Member)
            .Produces<MyProposalsResponse>();
        api.MapPut(ApiEndpoints.Relative(ParliamentRoutes.ProposalSupport), SupportAsync)
            .WithName("SupportProposal").WithTags("Appeals").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation)
            .Produces<ProposalSupportResponse>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        api.MapDelete(ApiEndpoints.Relative(ParliamentRoutes.ProposalSupport), WithdrawAsync)
            .WithName("WithdrawProposalSupport").WithTags("Appeals").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation)
            .Produces<ProposalSupportResponse>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPut(ApiEndpoints.Relative(ParliamentRoutes.ProposalDescription), DescribeAsync)
            .WithName("DescribeProposal").WithTags("Moderation").RequireAuthorization(Policies.Moderator)
            .WithValidation<ProposalDescriptionRequest>()
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        api.MapDelete(ApiEndpoints.Relative(ParliamentRoutes.ProposalDescription), RemoveDescriptionAsync)
            .WithName("RemoveProposalDescription").WithTags("Moderation").RequireAuthorization(Policies.Moderator)
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        api.MapPost(ApiEndpoints.Relative(ParliamentRoutes.ProposalAiDescription), DescribeByAiAsync)
            .WithName("DescribeProposalByAi").WithTags("Moderation").RequireAuthorization(Policies.Moderator)
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        api.MapPost(ApiEndpoints.Relative(ParliamentRoutes.BillConclusions), LookUpConclusionsAsync)
            .WithName("LookUpBillConclusions").WithTags("Moderation").RequireAuthorization(Policies.Moderator)
            .Produces<BillConclusionsResponse>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> OfBillAsync(HttpContext http, ProposalReads reads, ErrorMapper errors, string number, string? limit, string? proposal, CancellationToken ct) =>
        PublicJson.From(http, errors, await reads.OfBillAsync(number, VoteListQuery.Number(limit), BillTextLinks.Parse(proposal), ct), maxAgeSeconds: 0);

    private static async Task<IResult> ListAsync(
        HttpContext http, ProposalReads reads, ErrorMapper errors, string? q, string? sort, bool? broadInterest, string? limit, string? cursor, string? committee, bool? mine,
        CancellationToken ct)
    {
        var result = await reads.BillsAsync(q, sort, broadInterest == true, BillListLimits.Of(limit), cursor, committee, mine == true, ct);

        // The member's own list carries no ETag and no public caching: the /api default, no-store, holds.
        return mine == true ? errors.ToResult(result) : PublicJson.From(http, errors, result, maxAgeSeconds: 0);
    }

    private static async Task<IResult> MineAsync(ProposalReads reads, ErrorMapper errors, CancellationToken ct) => errors.ToResult(await reads.MineAsync(ct));

    private static async Task<IResult> SupportAsync(string number, Guid id, ClaimsPrincipal user, IProposalSupports supports, ErrorMapper errors, CancellationToken ct) =>
        Counts(errors, await supports.SupportAsync(number, id, user.UserId()!.Value, ct));

    private static async Task<IResult> WithdrawAsync(string number, Guid id, ClaimsPrincipal user, IProposalSupports supports, ErrorMapper errors, CancellationToken ct) =>
        Counts(errors, await supports.WithdrawAsync(number, id, user.UserId()!.Value, ct));

    private static Task<IResult> DescribeAsync(Guid id, ProposalDescriptionRequest request, HttpContext context, IProposalDescriptions descriptions, CancellationToken ct) =>
        ModeratorEndpoint.ActAsync(context, m => descriptions.WriteAsync(id, request.Title, request.Text, m, ct));

    private static Task<IResult> RemoveDescriptionAsync(Guid id, HttpContext context, IProposalDescriptions descriptions, CancellationToken ct) =>
        ModeratorEndpoint.ActAsync(context, m => descriptions.RemoveAsync(id, m, ct));

    private static Task<IResult> DescribeByAiAsync(Guid id, HttpContext context, IProposalAiDescriptions descriptions, CancellationToken ct) =>
        ModeratorEndpoint.ActAsync(context, m => descriptions.DescribeAsync(id, m, ct));

    private static async Task<IResult> LookUpConclusionsAsync(
        string number, HttpContext context, IBillConclusions conclusions, ErrorMapper errors, CancellationToken ct)
    {
        var result = await conclusions.LookUpAsync(number, await ModeratorEndpoint.ModeratorAsync(context), ct);
        return result.IsSuccess ? TypedResults.Ok(new BillConclusionsResponse(result.Value.Found, result.Value.Read)) : errors.ToResult(result.Error!);
    }

    private static IResult Counts(ErrorMapper errors, Result<ProposalSupportCount> result) =>
        result.IsSuccess ? TypedResults.Ok(new ProposalSupportResponse(result.Value.Supporters, result.Value.Against, result.Value.Confirmed)) : errors.ToResult(result.Error!);
}
