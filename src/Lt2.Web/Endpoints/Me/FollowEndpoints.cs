using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Me;

/// <summary>
/// Following (design 8.11.2), a member's own: <c>GET /me/follows</c> (followed bills, MPs and organisations; never cached, as every <c>/api</c> answer that does not say otherwise),
/// <c>GET /me/follows/{kind}/{key}</c> (whether they follow one thing: the follow button),
/// <c>PUT/DELETE /bills/{number}/follow</c>, <c>DELETE /me/follows/finished-bills</c> (every followed bill the Seimas has finished), <c>PUT/DELETE /mps/{slug}/follow</c>, <c>PUT/DELETE /organisations/{slug}/follow</c>,
/// <c>GET /me/tags</c> and <c>PUT/DELETE /tags/{tag}/follow</c> (design 8.11.9),
/// <c>GET/PUT /me/notices</c>. No endpoint answers who follows anything. There is no limit on how much a person follows; following and
/// unfollowing share the per-account request limit <see cref="RateLimitPolicies.Participation"/> with taking sides and "Man svarbu".
/// </summary>
internal static class FollowEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(FollowRoutes.Mine), MineAsync)
            .WithName("GetMyFollows").WithTags("Me").RequireAuthorization(Policies.Member).Produces<MyFollowsResponse>();
        api.MapGet(ApiEndpoints.Relative(FollowRoutes.MineOne), GetFollowingAsync)
            .WithName("GetMyFollow").WithTags("Me").RequireAuthorization(Policies.Member).Produces<FollowingResponse>().ProducesProblem(StatusCodes.Status404NotFound);
        api.MapPut(ApiEndpoints.Relative(FollowRoutes.Bill), (string number, ClaimsPrincipal user, IFollows f, ErrorMapper e, CancellationToken ct) =>
                RunAsync(user, e, id => f.FollowBillAsync(id, number, ct)))
            .WithName("FollowBill").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation)
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        api.MapDelete(ApiEndpoints.Relative(FollowRoutes.Bill), (string number, ClaimsPrincipal user, IFollows f, ErrorMapper e, CancellationToken ct) =>
                RunAsync(user, e, id => f.UnfollowBillAsync(id, number, ct)))
            .WithName("UnfollowBill").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation).Produces(StatusCodes.Status204NoContent);
        api.MapDelete(ApiEndpoints.Relative(FollowRoutes.FinishedBills), UnfollowFinishedBillsAsync)
            .WithName("UnfollowFinishedBills").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation).Produces(StatusCodes.Status204NoContent);
        api.MapPut(ApiEndpoints.Relative(FollowRoutes.Mp), (string slug, ClaimsPrincipal user, IFollows f, ErrorMapper e, CancellationToken ct) =>
                RunAsync(user, e, id => f.FollowMpAsync(id, slug, ct)))
            .WithName("FollowMp").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation)
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        api.MapDelete(ApiEndpoints.Relative(FollowRoutes.Mp), (string slug, ClaimsPrincipal user, IFollows f, ErrorMapper e, CancellationToken ct) =>
                RunAsync(user, e, id => f.UnfollowMpAsync(id, slug, ct)))
            .WithName("UnfollowMp").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation).Produces(StatusCodes.Status204NoContent);
        api.MapPut(ApiEndpoints.Relative(FollowRoutes.Organisation), (string slug, ClaimsPrincipal user, IFollows f, ErrorMapper e, CancellationToken ct) =>
                RunAsync(user, e, id => f.FollowOrganisationAsync(id, slug, ct)))
            .WithName("FollowOrganisation").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation)
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        api.MapDelete(ApiEndpoints.Relative(FollowRoutes.Organisation), (string slug, ClaimsPrincipal user, IFollows f, ErrorMapper e, CancellationToken ct) =>
                RunAsync(user, e, id => f.UnfollowOrganisationAsync(id, slug, ct)))
            .WithName("UnfollowOrganisation").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation).Produces(StatusCodes.Status204NoContent);
        api.MapGet(ApiEndpoints.Relative(FollowRoutes.MyTags), TagsAsync)
            .WithName("GetMyTags").WithTags("Me").RequireAuthorization(Policies.Member).Produces<MyTagsResponse>();
        api.MapPut(ApiEndpoints.Relative(FollowRoutes.Tag), (string tag, ClaimsPrincipal user, IFollows f, ErrorMapper e, CancellationToken ct) =>
                RunAsync(user, e, id => f.FollowTagAsync(id, tag, ct)))
            .WithName("FollowTag").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation)
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        api.MapDelete(ApiEndpoints.Relative(FollowRoutes.Tag), (string tag, ClaimsPrincipal user, IFollows f, ErrorMapper e, CancellationToken ct) =>
                RunAsync(user, e, id => f.UnfollowTagAsync(id, tag, ct)))
            .WithName("UnfollowTag").WithTags("Me").RequireAuthorization(Policies.Member).RequireRateLimiting(RateLimitPolicies.Participation).Produces(StatusCodes.Status204NoContent);
        api.MapGet(ApiEndpoints.Relative(FollowRoutes.Notices), NoticesAsync)
            .WithName("GetNotices").WithTags("Me").RequireAuthorization(Policies.Member).Produces<NoticeSettingsResponse>();
        api.MapPut(ApiEndpoints.Relative(FollowRoutes.Notices), (NoticeSettingsRequest request, ClaimsPrincipal user, IFollows f, ErrorMapper e, CancellationToken ct) =>
                RunAsync(user, e, id => f.ChangeNoticesAsync(id, new NoticeChange(request.Planned, request.Voted, request.Statements, request.Responses, request.Members, request.Comments, request.Proposals, request.NewProposals,
                    request.Phone is { } p ? new PhoneChange(p.Planned, p.Voted, p.NewProposals, p.Responses, p.Statements, p.Members, p.Comments, p.Proposals, p.TagNew, p.TagSeimas) : null,
                    request.TagNew, request.TagSeimas), ct)))
            .WithName("SetNotices").WithTags("Me").RequireAuthorization(Policies.Member).Produces(StatusCodes.Status204NoContent);
    }

    private static async Task<IResult> MineAsync(FollowReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.MineAsync(ct));

    private static async Task<IResult> GetFollowingAsync(string kind, string key, FollowReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.FollowingAsync(kind, key, ct));

    /// <summary>
    /// "Nebesekti visų baigtų" (design 8.11.2): the caller's followed bills that the Seimas has finished, by the Appeals module's
    /// rule (<see cref="Lt2.Appeals.IAppealsModule.BillEndsAsync"/>), read when the request comes, stop being followed; the
    /// others stay. Their own follows only.
    /// </summary>
    private static async Task<IResult> UnfollowFinishedBillsAsync(ClaimsPrincipal user, IFollows follows, Lt2.Appeals.IAppealsModule appeals, CancellationToken ct)
    {
        var userId = user.UserId()!.Value;
        var followed = await follows.FollowedBillsAsync(userId, ct);
        if (followed.Count > 0)
        {
            var finished = await appeals.BillEndsAsync(followed.Keys.ToList(), ct);
            await follows.UnfollowBillsAsync(userId, finished.Keys.ToList(), ct);
        }

        return TypedResults.NoContent();
    }

    private static async Task<IResult> TagsAsync(FollowReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.TagsAsync(ct));

    private static async Task<IResult> NoticesAsync(FollowReads reads, ErrorMapper errors, CancellationToken ct) =>
        errors.ToResult(await reads.NoticesAsync(ct));

    private static async Task<IResult> RunAsync(ClaimsPrincipal user, ErrorMapper errors, Func<Guid, Task<Result<Unit>>> action)
    {
        var result = await action(user.UserId()!.Value);
        return result.IsSuccess ? TypedResults.NoContent() : errors.ToResult(result.Error!);
    }
}
