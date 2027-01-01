using System.Globalization;

namespace Lt2.Web.Components.Activity;

/// <summary>The moment in an address of "Naujienos" (design 8.35.4): Unix milliseconds; null for none, and for what is no moment.</summary>
internal static class NewsVisit
{
    private static readonly long Last = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

    public static DateTimeOffset? Of(string? milliseconds) =>
        long.TryParse(milliseconds, NumberStyles.None, CultureInfo.InvariantCulture, out var at) && at <= Last ? DateTimeOffset.FromUnixTimeMilliseconds(at) : null;
}
