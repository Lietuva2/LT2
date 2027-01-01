using Microsoft.JSInterop;

namespace Lt2.Web.Client.Components;

/// <summary>
/// The offer to install the site on a phone (design 8.34.3), asked for by the presses it follows: "Sekti" on a bill and taking a
/// side. <c>js/lt2-install.js</c> decides whether it is shown.
/// </summary>
internal static class InstallOffers
{
    /// <summary>Offered on the page where the person pressed (<paramref name="pressedOn"/>, <see cref="PageScope.Number"/>); not once they have left it.</summary>
    public static Task OfferInstallAsync(this IJSRuntime js, PageScope page, int pressedOn) =>
        page.Number == pressedOn ? CallAsync(js, "lt2Install.offer") : Task.CompletedTask;

    /// <summary>What an island has just put in the page is shown where the site can be installed.</summary>
    public static Task ShowInstallAsync(this IJSRuntime js) => CallAsync(js, "lt2Install.show");

    private static async Task CallAsync(IJSRuntime js, string function)
    {
        try
        {
            await js.InvokeVoidAsync(function);
        }
        catch (JSException)
        {
            // The script did not load: nothing is offered, and what the person did stands.
        }
    }
}
