using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Notifications;
using Lt2.SharedKernel;

namespace Lt2.Web.Services;

/// <summary>The caller's follows (design 8.11.2, 8.14.14) from the Notifications module. Only ever the caller's own.</summary>
internal static class FollowMapping
{
    public static async Task<MyFollowsResponse> MineAsync(IFollows follows, IBillNews news, Lt2.Appeals.IAppealsModule appeals, Guid userId, CancellationToken ct)
    {
        var mine = await follows.MineAsync(userId, ct);

        // Design 8.13.1: the readable titles of the followed bills, composed here (Notifications knows only the official title).
        var plain = mine.Bills.Count == 0
            ? new Dictionary<string, Lt2.Appeals.PlainTitleInfo>()
            : (await appeals.PlainTitlesAsync(mine.Bills.Select(b => b.Bill.Number).ToList(), ct)).ToDictionary(t => t.Key, t => t.Value);

        // Design 8.11.8: what is new on each followed bill since the person last opened it, in one read for the whole list.
        var since = mine.Bills.ToDictionary(b => b.Bill.Number, b => b.LastSeenAt, StringComparer.Ordinal);
        var counts = since.Count == 0 ? new Dictionary<string, BillNewsCounts>() : await news.CountsAsync(userId, since, ct);
        return new MyFollowsResponse(
            mine.Bills.Select(b => new FollowedBillResponse(
                b.Bill.Number,
                b.Bill.Title,
                AppealMapping.Map(b.Planned),
                b.LastStageResult is { } v ? new FollowedVoteResponse(v.VoteId, v.Stage, v.HeldAt, v.IsConsensus, v.For, v.Against, v.Abstain) : null,
                MyBillsReads.Map(counts.GetValueOrDefault(b.Bill.Number)),
                plain.TryGetValue(b.Bill.Number, out var title) ? title.Title : null)).ToList(),
            mine.Mps.Select(m => new FollowedMpResponse(m.Slug, m.FirstName, m.LastName)).ToList(),
            mine.Organisations.Select(o => new FollowedOrganisationResponse(
                o.Slug, o.Name, new Lt2.Api.Contracts.Organisations.OrganisationLabelResponse(o.ConfirmedBy, o.ConfirmedDomain), o.Status)).ToList(),
            (mine.Members ?? []).Select(m => new FollowedMemberResponse(m.ProfileId, m.DisplayName)).ToList());
    }
}

/// <summary>
/// Server-side <see cref="IFollowsApi"/> for prerendered islands, as the signed-in person of the request: reads only; following
/// and the switches are sent by the browser over HTTP (<see cref="ServerWrites"/>).
/// </summary>
internal sealed class ServerFollowsApi(IFollows follows, IBillNews news, Lt2.Appeals.IAppealsModule appeals, IFollowerCounts followers, IHttpContextAccessor accessor, ErrorMapper errors) : IFollowsApi
{
    private static readonly Error SignInRequired = Error.Unauthorized("auth.required");

    public async Task<ApiResult<MyFollowsResponse>> GetMineAsync(CancellationToken cancellationToken = default) =>
        UserId is { } id
            ? ApiResult<MyFollowsResponse>.Ok(await FollowMapping.MineAsync(follows, news, appeals, id, cancellationToken))
            : ApiResult<MyFollowsResponse>.Fail(errors.ToProblem(SignInRequired));

    public async Task<ApiResult<FollowingResponse>> GetFollowingAsync(string kind, string key, CancellationToken cancellationToken = default)
    {
        if (UserId is not { } id)
        {
            return ApiResult<FollowingResponse>.Fail(errors.ToProblem(SignInRequired));
        }

        var result = await Endpoints.Me.FollowEndpoints.FollowingAsync(follows, id, kind, key, cancellationToken);
        return result.IsSuccess ? ApiResult<FollowingResponse>.Ok(result.Value) : ApiResult<FollowingResponse>.Fail(errors.ToProblem(result.Error!));
    }

    public Task<ApiResult> FollowBillAsync(string number, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    public Task<ApiResult> UnfollowBillAsync(string number, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    public Task<ApiResult> FollowMpAsync(string slug, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    public Task<ApiResult> UnfollowMpAsync(string slug, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    public Task<ApiResult> FollowOrganisationAsync(string slug, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    public Task<ApiResult> UnfollowOrganisationAsync(string slug, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    public Task<ApiResult> FollowMemberAsync(string profileId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    public Task<ApiResult> UnfollowMemberAsync(string profileId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    public async Task<ApiResult<Lt2.Api.Contracts.Me.FollowersResponse>> GetBillFollowersAsync(string number, CancellationToken cancellationToken = default) =>
        ApiResult<Lt2.Api.Contracts.Me.FollowersResponse>.Ok(new(await followers.BillAsync(number, cancellationToken)));

    public async Task<ApiResult<NoticeSettingsResponse>> GetNoticesAsync(CancellationToken cancellationToken = default)
    {
        if (UserId is not { } id)
        {
            return ApiResult<NoticeSettingsResponse>.Fail(errors.ToProblem(SignInRequired));
        }

        var n = await follows.NoticesAsync(id, cancellationToken);
        return ApiResult<NoticeSettingsResponse>.Ok(new NoticeSettingsResponse(n.Planned, n.Voted, n.Statements, n.Responses, n.Members, n.Comments, await follows.FrequencyAsync(id, cancellationToken)));
    }

    public Task<ApiResult> SetNoticesAsync(NoticeSettingsRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    private Guid? UserId => accessor.HttpContext?.User.UserId();
}

/// <summary>
/// Server-side <see cref="INoticeStopApi"/> (design 8.24.1) for the server-rendered page "Nebegauti laiškų": the endpoint's
/// handler (<see cref="Endpoints.Me.NoticeStopEndpoint"/>, no validator); the page carries the endpoint's limits itself.
/// </summary>
internal sealed class ServerNoticeStopApi(IFollows follows, IHttpContextAccessor accessor, Lt2.Web.Security.IpHasher ipHasher) : INoticeStopApi
{
    public async Task<ApiResult> StopAsync(string token, CancellationToken cancellationToken = default)
    {
        await Endpoints.Me.NoticeStopEndpoint.StopAsync(follows, token, accessor.HttpContext is { } context ? ipHasher.Hash(context) : null, cancellationToken);
        return ApiResult.Ok();
    }
}

/// <summary>Server-side <see cref="INoticeFrequencyApi"/> (design 8.24) for prerendered islands, as the signed-in person of the request.</summary>
internal sealed class ServerNoticeFrequencyApi(IFollows follows, IHttpContextAccessor accessor, ErrorMapper errors) : INoticeFrequencyApi
{
    public async Task<ApiResult<NoticeFrequencyResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        accessor.HttpContext?.User.UserId() is { } id
            ? ApiResult<NoticeFrequencyResponse>.Ok(new NoticeFrequencyResponse(await follows.FrequencyAsync(id, cancellationToken)))
            : ApiResult<NoticeFrequencyResponse>.Fail(errors.ToProblem(Error.Unauthorized("auth.required")));

    public Task<ApiResult> SetAsync(NoticeFrequencyRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<INoticeFrequencyApi>();
}
