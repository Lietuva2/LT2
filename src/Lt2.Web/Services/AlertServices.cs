using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Alerts;
using Lt2.Identity;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>
/// The handler of the alerts read (design 9.4): <c>AlertEndpoints</c> and <see cref="ServerAlertsApi"/> call it. It applies the
/// moderators' policy to the current request itself (<c>forbidden</c>); over HTTP the endpoint's <c>RequireAuthorization</c>
/// answers first.
/// </summary>
internal sealed class AlertReads(IAlertChoices alerts, IHttpContextAccessor accessor)
{
    public async Task<Result<AlertsResponse>> GetAsync(CancellationToken ct)
    {
        if (!await ServerStaff.IsAllowedAsync(accessor, Policies.Moderator) || accessor.HttpContext?.User.UserId() is not { } userId)
        {
            return Error.Forbidden("forbidden");
        }

        var info = await alerts.GetAsync(userId, ct);
        return new AlertsResponse([.. info.Alerts.Select(a => new AlertResponse(a.Kind, a.State, a.Since, a.CheckedAt, a.Detail, a.Received))], info.Mine);
    }
}

/// <summary>Server-side <see cref="IAlertsApi"/> for the screen's first render: reads only, through <see cref="AlertReads"/>.</summary>
internal sealed class ServerAlertsApi(AlertReads reads, ErrorMapper errors) : IAlertsApi
{
    public async Task<ApiResult<AlertsResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.GetAsync(cancellationToken));

    public Task<ApiResult> ChooseAsync(ChooseAlertsRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAlertsApi>();

    public Task<ApiResult> TestAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAlertsApi>();
}
