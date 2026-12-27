using Microsoft.JSInterop;

namespace Lt2.Web.Client;

/// <summary>What this browser can do about phone notifications (design 8.34).</summary>
/// <param name="Support">One of <see cref="PhoneSupport"/>.</param>
/// <param name="DeviceId">The device's id as the site knows it, while the browser is subscribed.</param>
public sealed record PhoneState(string Support, string? DeviceId);

/// <summary>What came of turning them on: one of <see cref="PhoneOutcomes"/>, and with <c>on</c> the browser's subscription.</summary>
public sealed record PhoneEnabled(string Outcome, string? DeviceId = null, string? Endpoint = null, string? P256dh = null, string? Auth = null);

/// <summary>The answers of <c>state()</c> in <c>js/lt2-push.js</c>.</summary>
internal static class PhoneSupport
{
    public const string Ready = "ready";

    /// <summary>The person refused before: only the browser's own settings change that.</summary>
    public const string Blocked = "blocked";

    /// <summary>An iPhone or iPad with the site in a tab: it tells a site's notifications only from the home screen.</summary>
    public const string HomeScreen = "home-screen";

    public const string Unsupported = "unsupported";
}

/// <summary>The outcomes of <c>enable()</c> in <c>js/lt2-push.js</c>.</summary>
internal static class PhoneOutcomes
{
    public const string On = "on";
    public const string Blocked = "blocked";
    public const string Dismissed = "dismissed";
    public const string Failed = "failed";
}

/// <summary>
/// The site's own script <c>js/lt2-push.js</c> (design 8.34): whether this browser can show the site's notifications, turning them
/// on and off in it. A browser where the script fails counts as one that cannot.
/// </summary>
internal sealed class PhoneBrowser(IJSRuntime js) : IAsyncDisposable
{
    private IJSObjectReference? _module;

    public async Task<PhoneState> StateAsync(string publicKey)
    {
        try
        {
            return await (await ModuleAsync()).InvokeAsync<PhoneState>("state", publicKey) ?? new PhoneState(PhoneSupport.Unsupported, null);
        }
        catch (JSException)
        {
            return new PhoneState(PhoneSupport.Unsupported, null);
        }
    }

    /// <summary>Asks the person through the browser and subscribes it; called from a press.</summary>
    public async Task<PhoneEnabled> EnableAsync(string publicKey)
    {
        try
        {
            return await (await ModuleAsync()).InvokeAsync<PhoneEnabled>("enable", publicKey) ?? new PhoneEnabled(PhoneOutcomes.Failed);
        }
        catch (JSException)
        {
            return new PhoneEnabled(PhoneOutcomes.Failed);
        }
    }

    /// <summary>Ends this browser's subscription, if it has one; also when the person signs out in it.</summary>
    public async Task DisableAsync()
    {
        try
        {
            await (await ModuleAsync()).InvokeVoidAsync("disable");
        }
        catch (JSException)
        {
            // Nothing to end, or the browser would not: the site forgets the device when its push service says so.
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await _module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }
    }

    private async Task<IJSObjectReference> ModuleAsync() =>
        _module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/lt2-push.js");
}
