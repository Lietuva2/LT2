using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Lt2.Web.Client.Components;

/// <summary>
/// The page's address as the browser has it. What an island opened or grew in place is kept there, so that Back and a page read again find it as it was. Several
/// islands of a page do so, and an address one of them put is not known to <see cref="NavigationManager"/>: the browser's own is
/// read first, so none takes out another's part.
/// </summary>
public static class PageAddress
{
    /// <summary>The path and query of <paramref name="address"/> with the parameter set, every other one kept; no fragment.</summary>
    public static string With(string address, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(address);
        var uri = new Uri(address);
        var others = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !string.Equals(Uri.UnescapeDataString(p.Split('=')[0]), name, StringComparison.OrdinalIgnoreCase));
        return uri.AbsolutePath + "?" + string.Join('&', others.Append(Uri.EscapeDataString(name) + "=" + Uri.EscapeDataString(value)));
    }

    /// <summary>
    /// The address the browser shows, with its "#" part, which no request carries (design 6.8). The browser itself is asked: after
    /// a link followed inside the site a page can render before the navigation manager has heard of the new address. The
    /// navigation manager's when the browser cannot be asked.
    /// </summary>
    public static async Task<string> CurrentAsync(IJSRuntime js, NavigationManager navigation)
    {
        ArgumentNullException.ThrowIfNull(js);
        ArgumentNullException.ThrowIfNull(navigation);
        try
        {
            return await js.InvokeAsync<string?>("location.toString") ?? navigation.Uri;
        }
        catch (JSException)
        {
            return navigation.Uri;
        }
    }

    /// <summary>Replaces the address in the bar, without a navigation or an entry of its own in the history.</summary>
    public static async Task PutAsync(IJSRuntime js, NavigationManager navigation, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(js);
        ArgumentNullException.ThrowIfNull(navigation);
        try
        {
            var now = await js.InvokeAsync<string?>("location.toString");
            await js.InvokeVoidAsync("history.replaceState", null, "", With(string.IsNullOrEmpty(now) ? navigation.Uri : now, name, value));
        }
        catch (JSException)
        {
            // The address then says less than the page shows; nothing else is lost.
        }
    }
}
