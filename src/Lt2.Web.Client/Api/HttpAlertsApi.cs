using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Alerts;

namespace Lt2.Web.Client.Api;

/// <summary>The browser's <see cref="IAlertsApi"/> (design 9.4).</summary>
internal sealed class HttpAlertsApi(ApiHttp http) : IAlertsApi
{
    public Task<ApiResult<AlertsResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        http.SendAsync<AlertsResponse>(HttpMethod.Get, AlertRoutes.Alerts, null, cancellationToken);

    public Task<ApiResult> ChooseAsync(ChooseAlertsRequest request, CancellationToken cancellationToken = default) =>
        http.SendAsync(HttpMethod.Put, AlertRoutes.Alerts, request, cancellationToken);

    public Task<ApiResult> TestAsync(CancellationToken cancellationToken = default) =>
        http.SendAsync(HttpMethod.Post, AlertRoutes.Test, new { }, cancellationToken);
}
