using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Lt2.SharedKernel;

namespace Lt2.Notifications.Push;

/// <summary>What a push service's answer means for the message (design 8.34).</summary>
internal enum PushOutcome
{
    /// <summary>The service took the message.</summary>
    Sent,

    /// <summary>The browser's subscription ended: the device is forgotten.</summary>
    DeviceGone,

    /// <summary>The service refuses this message; trying again would not help.</summary>
    Refused,

    /// <summary>The service is busy or unreachable: tried again later.</summary>
    Retry,
}

/// <summary>Design 8.34 as pure functions: where a notification may go, when, and what a push service's answer means.</summary>
internal static class PushRules
{
    /// <summary>At most this many devices an account; turning on one more forgets the one added longest ago.</summary>
    public const int MaxDevices = 10;

    /// <summary>The longest address a browser may give.</summary>
    public const int MaxEndpointLength = 1000;

    /// <summary>
    /// How long a notification is worth delivering: the push service keeps it for a phone that is off, and the worker tries
    /// again, no longer than this.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

    /// <summary>An event first seen longer ago than this is not told on a phone any more (a worker that stood still, a planned date that waited).</summary>
    public static readonly TimeSpan Freshness = TimeSpan.FromDays(2);

    /// <summary>Notifications go between these Vilnius hours; what is seen later waits for the morning.</summary>
    public static readonly TimeOnly From = new(8, 0);

    public static readonly TimeOnly Until = new(22, 0);

    /// <summary>The push services a message may be sent to, by exact host (design 6.4); a browser with another is refused.</summary>
    public static readonly IReadOnlyDictionary<string, string> Hosts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["web.push.apple.com"] = PushServices.Apple,
        ["fcm.googleapis.com"] = PushServices.Google,
        ["updates.push.services.mozilla.com"] = PushServices.Mozilla,
    };

    /// <summary>The push service of a browser's address; null when it is not an https address of one of <see cref="Hosts"/>.</summary>
    public static string? ServiceOf(string? endpoint) =>
        endpoint is { Length: > 0 and <= MaxEndpointLength }
        && Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
            ? Hosts.GetValueOrDefault(uri.IdnHost)
            : null;

    /// <summary>The device's id: the SHA-256 of its address, hex, as <c>js/lt2-push.js</c> works it out.</summary>
    public static string DeviceId(string endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));
    }

    /// <summary>The bytes of a key as browsers give it (base64url); null when it is not that.</summary>
    public static byte[]? Key(string? text) =>
        text is { Length: > 0 and <= 200 } && Base64Url.IsValid(text) ? Base64Url.DecodeFromChars(text) : null;

    /// <summary>Whether a run of the follow job at <paramref name="now"/> sends notifications: between <see cref="From"/> and <see cref="Until"/>, Vilnius time.</summary>
    public static bool InHours(DateTimeOffset now)
    {
        var time = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, VilniusTime.Zone).DateTime);
        return time >= From && time < Until;
    }

    /// <summary>A device is told only what the job first saw after notifications were turned on there.</summary>
    public static bool Tells(DateTimeOffset addedAt, DateTimeOffset firstSeen) => addedAt <= firstSeen;

    public static PushOutcome OutcomeOf(int status) => status switch
    {
        >= 200 and < 300 => PushOutcome.Sent,
        404 or 410 => PushOutcome.DeviceGone,
        408 or 429 or >= 500 => PushOutcome.Retry,
        _ => PushOutcome.Refused,
    };

    /// <summary>How long to wait after the <paramref name="attempts"/>-th failed try.</summary>
    public static TimeSpan RetryAfter(int attempts) => attempts switch
    {
        <= 1 => TimeSpan.FromMinutes(1),
        2 => TimeSpan.FromMinutes(5),
        3 => TimeSpan.FromMinutes(30),
        _ => TimeSpan.FromHours(2),
    };
}
