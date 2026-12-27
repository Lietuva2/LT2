using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Notifications;
using Lt2.SharedKernel;

namespace Lt2.Web.Services;

/// <summary>
/// The handler of following (design 8.11.2, 8.14.14, 8.24), the one place each read is written: <c>Endpoints/Me</c>
/// (<c>FollowEndpoints</c>, <c>NoticeFrequencyEndpoint</c>, <c>NoticeStopEndpoint</c>), the bill's followers' count in
/// <c>Endpoints/Members</c>, and the server clients (<see cref="ServerFollowsApi"/>, <see cref="ServerNoticeFrequencyApi"/>,
/// <see cref="ServerNoticeStopApi"/>) call it. Only ever the caller's own follows: those reads apply the members' policy to the
/// current request themselves (<c>auth.required</c> without a session, <c>forbidden</c> without the policy); over HTTP the
/// endpoint's <c>RequireAuthorization</c> answers first. The follows themselves are the endpoints' writes.
/// </summary>
internal sealed class FollowReads(IFollows follows, IBillNews news, Lt2.Appeals.IAppealsModule appeals, IFollowerCounts followers, IHttpContextAccessor accessor)
{
    public async Task<Result<MyFollowsResponse>> MineAsync(CancellationToken ct)
    {
        if (await MemberAsync() is not { } userId)
        {
            return Refused();
        }

        var mine = await follows.MineAsync(userId, ct);

        // Design 8.13.1: the readable titles of the followed bills, composed here (Notifications knows only the official title).
        var plain = mine.Bills.Count == 0
            ? new Dictionary<string, Lt2.Appeals.PlainTitleInfo>()
            : (await appeals.PlainTitlesAsync(mine.Bills.Select(b => b.Bill.Number).ToList(), ct)).ToDictionary(t => t.Key, t => t.Value);

        // Design 8.11.8: what is new on each followed bill since the person last opened it, in one read for the whole list.
        var since = mine.Bills.ToDictionary(b => b.Bill.Number, b => b.LastSeenAt, StringComparer.Ordinal);
        var counts = since.Count == 0 ? new Dictionary<string, BillNewsCounts>() : await news.CountsAsync(userId, since, ct);

        // Design 8.11.2, "Seimas baigė svarstyti": how the Seimas finished each followed bill, by the rule taking part closes on.
        var ends = since.Count == 0 ? new Dictionary<string, Lt2.Appeals.BillEnd>() : await appeals.BillEndsAsync(since.Keys, ct);
        return new MyFollowsResponse(
            mine.Bills.Select(b => new FollowedBillResponse(
                b.Bill.Number,
                b.Bill.Title,
                AppealMapping.Map(b.Planned),
                b.LastStageResult is { } v ? new FollowedVoteResponse(v.VoteId, v.Stage, v.HeldAt, v.IsConsensus, v.For, v.Against, v.Abstain) : null,
                MyBillsReads.Map(counts.GetValueOrDefault(b.Bill.Number)),
                plain.TryGetValue(b.Bill.Number, out var title) ? title.Title : null,
                ends.TryGetValue(b.Bill.Number, out var end) ? new FollowedBillEndResponse(end.Reason, end.Day) : null)).ToList(),
            mine.Mps.Select(m => new FollowedMpResponse(m.Slug, m.FirstName, m.LastName)).ToList(),
            mine.Organisations.Select(o => new FollowedOrganisationResponse(
                o.Slug, o.Name, new Lt2.Api.Contracts.Organisations.OrganisationLabelResponse(o.ConfirmedBy, o.ConfirmedDomain), o.Status)).ToList(),
            (mine.Members ?? []).Select(m => new FollowedMemberResponse(m.ProfileId, m.DisplayName)).ToList());
    }

    /// <summary>Whether the caller follows one thing (the follow button, design 8.11.2): one read of their own follow, not the whole list.</summary>
    public async Task<Result<FollowingResponse>> FollowingAsync(string kind, string key, CancellationToken ct)
    {
        if (await MemberAsync() is not { } userId)
        {
            return Refused();
        }

        var result = await follows.IsFollowingAsync(userId, kind, key, ct);
        return result.IsSuccess ? new FollowingResponse(result.Value) : result.Error!;
    }

    /// <summary>How many follow the bill (design 8.11.2): a number only, public.</summary>
    public async Task<Result<FollowersResponse>> BillFollowersAsync(string number, CancellationToken ct) =>
        new FollowersResponse(await followers.BillAsync(number, ct));

    public async Task<Result<NoticeSettingsResponse>> NoticesAsync(CancellationToken ct)
    {
        if (await MemberAsync() is not { } userId)
        {
            return Refused();
        }

        var n = await follows.NoticesAsync(userId, ct);
        return new NoticeSettingsResponse(n.Planned, n.Voted, n.Statements, n.Responses, n.Members, n.Comments, n.Proposals, await follows.FrequencyAsync(userId, ct));
    }

    public async Task<Result<NoticeFrequencyResponse>> FrequencyAsync(CancellationToken ct) =>
        await MemberAsync() is { } userId ? new NoticeFrequencyResponse(await follows.FrequencyAsync(userId, ct)) : Refused();

    /// <summary>A member's stop link (design 8.24.1): the token's account's email switches off; the same answer for any token.</summary>
    public Task StopByLinkAsync(string token, string? ipHash, CancellationToken ct) => follows.StopByLinkAsync(token, ipHash, ct);

    private Guid? UserId => accessor.HttpContext?.User.UserId();

    private async Task<Guid?> MemberAsync() =>
        UserId is { } id && await ServerStaff.IsAllowedAsync(accessor, Lt2.Web.Security.Policies.Member) ? id : null;

    private Error Refused() => UserId is null ? Error.Unauthorized("auth.required") : Error.Forbidden("forbidden");
}

/// <summary>
/// Server-side <see cref="IFollowsApi"/> for prerendered islands, as the signed-in person of the request: the reads through
/// <see cref="FollowReads"/>; following
/// and the switches are sent by the browser over HTTP (<see cref="ServerWrites"/>).
/// </summary>
internal sealed class ServerFollowsApi(FollowReads reads, ErrorMapper errors) : IFollowsApi
{
    public async Task<ApiResult<MyFollowsResponse>> GetMineAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MineAsync(cancellationToken));

    public async Task<ApiResult<FollowingResponse>> GetFollowingAsync(string kind, string key, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.FollowingAsync(kind, key, cancellationToken));

    public Task<ApiResult> FollowBillAsync(string number, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    public Task<ApiResult> UnfollowBillAsync(string number, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();

    public Task<ApiResult> UnfollowFinishedBillsAsync(CancellationToken cancellationToken = default) =>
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

    public async Task<ApiResult<FollowersResponse>> GetBillFollowersAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BillFollowersAsync(number, cancellationToken));

    public async Task<ApiResult<NoticeSettingsResponse>> GetNoticesAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.NoticesAsync(cancellationToken));

    public Task<ApiResult> SetNoticesAsync(NoticeSettingsRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFollowsApi>();
}

/// <summary>
/// Server-side <see cref="INoticeStopApi"/> (design 8.24.1) for the server-rendered page "Nebegauti laiškų": the endpoint's
/// handler (<see cref="FollowReads.StopByLinkAsync"/>, no validator); the page carries the endpoint's limits itself.
/// </summary>
internal sealed class ServerNoticeStopApi(FollowReads reads, IHttpContextAccessor accessor, Lt2.Web.Security.IpHasher ipHasher) : INoticeStopApi
{
    public async Task<ApiResult> StopAsync(string token, CancellationToken cancellationToken = default)
    {
        await reads.StopByLinkAsync(token, accessor.HttpContext is { } context ? ipHasher.Hash(context) : null, cancellationToken);
        return ApiResult.Ok();
    }
}

/// <summary>Server-side <see cref="INoticeFrequencyApi"/> (design 8.24) for prerendered islands, as the signed-in person of the request.</summary>
internal sealed class ServerNoticeFrequencyApi(FollowReads reads, ErrorMapper errors) : INoticeFrequencyApi
{
    public async Task<ApiResult<NoticeFrequencyResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.FrequencyAsync(cancellationToken));

    public Task<ApiResult> SetAsync(NoticeFrequencyRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<INoticeFrequencyApi>();
}
