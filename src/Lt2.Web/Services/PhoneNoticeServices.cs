using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Notifications;
using Lt2.SharedKernel;

namespace Lt2.Web.Services;

/// <summary>
/// The handler of phone notifications' one read (design 8.34): <c>Endpoints/Me/PhoneNoticesEndpoints</c> and
/// <see cref="ServerPhoneNoticesApi"/> call it. The caller's own devices only, under the members' policy; the writes are the
/// endpoints'.
/// </summary>
internal sealed class PhoneNoticeReads(IPushNotices push, IHttpContextAccessor accessor)
{
    public async Task<Result<PhoneNoticesResponse>> MineAsync(CancellationToken ct)
    {
        if (accessor.HttpContext?.User.UserId() is not { } userId)
        {
            return Error.Unauthorized("auth.required");
        }

        if (!await ServerStaff.IsAllowedAsync(accessor, Lt2.Web.Security.Policies.Member))
        {
            return Error.Forbidden("forbidden");
        }

        var devices = await push.DevicesAsync(userId, ct);
        return new PhoneNoticesResponse(push.PublicKey, devices.Select(d => new PhoneDeviceResponse(d.Id, d.Service, d.AddedAt)).ToList());
    }
}

/// <summary>Server-side <see cref="IPhoneNoticesApi"/> (design 8.34) for the prerendered island, as the signed-in person of the request.</summary>
internal sealed class ServerPhoneNoticesApi(PhoneNoticeReads reads, ErrorMapper errors) : IPhoneNoticesApi
{
    public async Task<ApiResult<PhoneNoticesResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MineAsync(cancellationToken));

    public Task<ApiResult> AddDeviceAsync(PhoneDeviceRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IPhoneNoticesApi>();

    public Task<ApiResult> RemoveDeviceAsync(string id, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IPhoneNoticesApi>();
}
