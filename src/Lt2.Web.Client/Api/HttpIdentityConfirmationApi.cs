using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;

namespace Lt2.Web.Client.Api;

/// <summary>Confirming one's identity (design 6.2) over HTTP, from the browser.</summary>
internal sealed class HttpIdentityConfirmationApi(ApiHttp http) : IIdentityConfirmationApi
{
    public Task<ApiResult<IdentityConfirmationResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        http.SendAsync<IdentityConfirmationResponse>(HttpMethod.Get, IdentityRoutes.Mine, null, cancellationToken);

    public Task<ApiResult<IdentityStartResponse>> StartAsync(CancellationToken cancellationToken = default) =>
        http.SendAsync<IdentityStartResponse>(HttpMethod.Post, IdentityRoutes.Start, null, cancellationToken);

    public Task<ApiResult> CompleteAsync(IdentityCompleteRequest request, CancellationToken cancellationToken = default) =>
        http.SendAsync(HttpMethod.Post, IdentityRoutes.Complete, request, cancellationToken);

    public Task<ApiResult> RemoveAsync(CancellationToken cancellationToken = default) =>
        http.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine, null, cancellationToken);
}
