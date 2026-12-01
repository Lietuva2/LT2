using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;

namespace Lt2.Web.Client.Api;

/// <summary>The browser's <see cref="IDebateModerationApi"/> (design 8.29.4): "Kalbų santraukos" on a vote's page and "Kalbos be santraukų".</summary>
internal sealed class HttpDebateModerationApi(ApiHttp http) : IDebateModerationApi
{
    public Task<ApiResult<DebateModerationResponse>> GetDebateAsync(long voteId, CancellationToken cancellationToken = default) =>
        http.SendAsync<DebateModerationResponse>(HttpMethod.Get, ParliamentRoutes.VoteDebateOf(voteId), null, cancellationToken);

    public Task<ApiResult> SaveDebateAsync(long voteId, DebateSaveRequest request, CancellationToken cancellationToken = default) =>
        http.SendAsync(HttpMethod.Put, ParliamentRoutes.VoteDebateOf(voteId), request, cancellationToken);

    public Task<ApiResult> RemoveDebateAsync(long voteId, CancellationToken cancellationToken = default) =>
        http.SendAsync(HttpMethod.Delete, ParliamentRoutes.VoteDebateOf(voteId), null, cancellationToken);

    public Task<ApiResult<DebateQueueResponse>> QueueAsync(CancellationToken cancellationToken = default) =>
        http.SendAsync<DebateQueueResponse>(HttpMethod.Get, ParliamentRoutes.Debates, null, cancellationToken);
}
