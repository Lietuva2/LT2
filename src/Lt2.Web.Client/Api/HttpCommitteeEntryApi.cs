using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;

namespace Lt2.Web.Client.Api;

/// <summary>The browser's <see cref="ICommitteeEntryApi"/> (design 8.32.2): the moderation tab "Komitetai".</summary>
internal sealed class HttpCommitteeEntryApi(ApiHttp http) : ICommitteeEntryApi
{
    public Task<ApiResult<CommitteeWorkResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        http.SendAsync<CommitteeWorkResponse>(HttpMethod.Get, ParliamentRoutes.CommitteeWork, null, cancellationToken);

    public Task<ApiResult<CommitteeEntryResponse>> PreviewAsync(CommitteeEntryPreviewRequest request, CancellationToken cancellationToken = default) =>
        http.SendAsync<CommitteeEntryResponse>(HttpMethod.Post, ParliamentRoutes.CommitteeEntryPreview, request, cancellationToken);

    public Task<ApiResult<CommitteeEntryResponse>> SaveAsync(string committee, DateOnly day, CommitteeEntryRequest request, CancellationToken cancellationToken = default) =>
        http.SendAsync<CommitteeEntryResponse>(HttpMethod.Put, ParliamentRoutes.CommitteeEntryDayOf(committee, day), request, cancellationToken);

    public Task<ApiResult<CommitteeConclusionResponse>> SaveConclusionAsync(CommitteeConclusionRequest request, CancellationToken cancellationToken = default) =>
        http.SendAsync<CommitteeConclusionResponse>(HttpMethod.Put, ParliamentRoutes.CommitteeConclusion, request, cancellationToken);
}
