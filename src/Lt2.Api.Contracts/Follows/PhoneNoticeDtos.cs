namespace Lt2.Api.Contracts.Follows;

// Design 8.34: notifications on a phone (or a computer) about the bills a member follows. A browser subscribes at its own push
// service with the site's public key, and gives the site what the subscription is; the site sends to it from then on.

/// <summary>Whether the site offers phone notifications, and the browsers the caller turned them on in.</summary>
/// <param name="PublicKey">The key a browser subscribes with (base64url); null where the site does not offer them.</param>
public sealed record PhoneNoticesResponse(string? PublicKey, IReadOnlyList<PhoneDeviceResponse> Devices);

/// <summary>A browser notifications are turned on in. Its address at the push service is a secret and never answered.</summary>
/// <param name="Id">The SHA-256 (hex) of that address: the browser itself works out the same, which is how the page says "this device".</param>
/// <param name="Service">Whose push service it is: <c>apple</c>, <c>google</c> or <c>mozilla</c>.</param>
public sealed record PhoneDeviceResponse(string Id, string Service, DateTimeOffset AddedAt);

/// <summary>A browser's subscription, as its <c>PushSubscription</c> gives it: the address and the two keys (base64url).</summary>
public sealed record PhoneDeviceRequest
{
    public string Endpoint { get; init; } = "";

    public string P256dh { get; init; } = "";

    public string Auth { get; init; } = "";

    /// <summary>
    /// The <see cref="PhoneDeviceResponse.Id"/> this browser had before its push service gave it another address: that device is
    /// replaced and no first notification is sent. When it is not one of the caller's any more (they removed it), nothing changes:
    /// a browser cannot turn itself on again. Null when the person turns notifications on.
    /// </summary>
    public string? Replaces { get; init; }
}

public static class PhoneNoticeRoutes
{
    public const string Mine = ApiRoutes.Prefix + "/me/phone-notices";
    public const string Devices = Mine + "/devices";
    public const string Device = Devices + "/{id}";

    public static string DeviceOf(string id) => Devices + "/" + Uri.EscapeDataString(id);
}

/// <summary>Design 8.34: the caller's own phone notifications. Needs a signed-in member.</summary>
public interface IPhoneNoticesApi
{
    Task<ApiResult<PhoneNoticesResponse>> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Turns them on in the browser that made the subscription; the same one again changes nothing.
    /// <c>push.not-offered</c>, <c>push.browser-unsupported</c>, <c>push.subscription-invalid</c>.
    /// </summary>
    Task<ApiResult> AddDeviceAsync(PhoneDeviceRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IPhoneNoticesApi>();

    /// <summary>Turns them off in one of the caller's browsers; one that is not theirs changes nothing.</summary>
    Task<ApiResult> RemoveDeviceAsync(string id, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IPhoneNoticesApi>();
}
