using Lt2.Api.Contracts.Me;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Lt2.Web.Client.Components;

/// <summary>
/// The page confirming one's identity was started from (design 6.2): the page a person who confirmed goes back to. A link to confirming
/// carries it after the <c>#</c> (<see cref="IdentityRoutes.ConfirmLink"/>), and there it stays while the person is on "Saugumas ir duomenys",
/// so it is that visit's alone: a visit without it has none, whatever an earlier one had. The tab keeps it
/// (<see cref="BrowserKeys.Landing"/>) only from the press that leads to the provider until the provider sends the person back, under a mark
/// that signing in does not take for its own page to come back to.
/// </summary>
public static class IdentityOrigin
{
    /// <summary>What the kept value begins with, so that <see cref="LandingPath.Accept"/> takes it for no page.</summary>
    public const string Mark = "identity:";

    /// <summary>Keeps the page this visit's address names for the attempt that starts now; without one, whatever an attempt given up left is forgotten.</summary>
    public static async Task KeepAsync(IJSRuntime js, NavigationManager navigation)
    {
        ArgumentNullException.ThrowIfNull(js);
        var from = LandingPath.Accept(InvitationLink.FromFragment(await PageAddress.CurrentAsync(js, navigation), LandingPath.Parameter));
        try
        {
            if (from is null)
            {
                await js.InvokeVoidAsync("sessionStorage.removeItem", BrowserKeys.Landing);
            }
            else
            {
                await js.InvokeVoidAsync("sessionStorage.setItem", BrowserKeys.Landing, Mark + from);
            }
        }
        catch (JSException)
        {
            // Not kept: who confirms then comes back to "Saugumas ir duomenys".
        }
    }

    /// <summary>The page kept for the attempt the provider sent the person back from, taken out once read; null when there is none, or storage is refused.</summary>
    public static async Task<string?> TakeAsync(IJSRuntime js)
    {
        ArgumentNullException.ThrowIfNull(js);
        try
        {
            var kept = await js.InvokeAsync<string?>("sessionStorage.getItem", BrowserKeys.Landing);
            if (kept?.StartsWith(Mark, StringComparison.Ordinal) != true)
            {
                return null;
            }

            await js.InvokeVoidAsync("sessionStorage.removeItem", BrowserKeys.Landing);
            return LandingPath.Accept(kept[Mark.Length..]);
        }
        catch (JSException)
        {
            return null;
        }
    }
}
