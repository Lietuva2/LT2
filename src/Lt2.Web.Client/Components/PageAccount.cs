using Lt2.Api.Contracts.Me;
using Microsoft.JSInterop;

namespace Lt2.Web.Client.Components;

/// <summary>
/// The caller's own <c>GET /me</c> as the page's script already asked for it (<c>js/lt2-account.js</c>, the notices under the
/// header): <see cref="MyAccountState"/> takes that answer, so a page asks for the account once and not once more for its
/// islands.
/// </summary>
public interface IPageAccount
{
    /// <summary>The script's answer, given once a page load; null when it has none to give or was asked already.</summary>
    Task<MeResponse?> TakeAsync();

    /// <summary>Puts the name the person just saved in the header's account item (design 8.21).</summary>
    Task ShowNameAsync(string name);
}

/// <summary>Where no script runs: while the server prerenders, and in tests.</summary>
public sealed class NoPageAccount : IPageAccount
{
    public Task<MeResponse?> TakeAsync() => Task.FromResult<MeResponse?>(null);

    public Task ShowNameAsync(string name) => Task.CompletedTask;
}

/// <summary>In the browser: <c>lt2Account.take</c> and <c>lt2Account.named</c>.</summary>
public sealed class BrowserPageAccount(IJSRuntime js) : IPageAccount
{
    public async Task<MeResponse?> TakeAsync()
    {
        try
        {
            return await js.InvokeAsync<MeResponse?>("lt2Account.take");
        }
        catch (JSException)
        {
            // The script did not load or its request failed: the account is asked for as if there were no script.
            return null;
        }
    }

    public async Task ShowNameAsync(string name)
    {
        try
        {
            await js.InvokeVoidAsync("lt2Account.named", name);
        }
        catch (JSException)
        {
            // The script did not load: the next page has the name.
        }
    }
}
