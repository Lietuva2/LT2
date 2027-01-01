using Lt2.Api.Contracts.Me;
using Microsoft.JSInterop;

namespace Lt2.Web.Client.Activity;

/// <summary>
/// What of the news stood on the screen (design 8.35.4): js/lt2-seen.js watches the page's rows and tells their codes, which go to the server in
/// parts. It says nothing when it fails: the news stay unseen and are told again.
/// </summary>
public sealed class SeenWatch(IMyNewsApi news, IJSRuntime js) : IAsyncDisposable
{
    private DotNetObjectReference<SeenWatch>? _self;
    private IJSObjectReference? _module;
    private IJSObjectReference? _watch;

    /// <summary>"Naujienos": the rows with <c>data-news</c> in the element.</summary>
    public Task RowsAsync(string elementId) => StartAsync("watchRows", elementId);

    /// <summary>A bill's page: the texts, wherever they stand on it or come later.</summary>
    public Task TextsAsync(IReadOnlyList<WatchedTextResponse> texts) => texts.Count == 0 ? Task.CompletedTask : StartAsync("watchTexts", texts);

    private async Task StartAsync(string function, object what)
    {
        try
        {
            _self = DotNetObjectReference.Create(this);
            _module = await js.InvokeAsync<IJSObjectReference>("import", "./js/lt2-seen.js");
            _watch = await _module.InvokeAsync<IJSObjectReference>(function, what, _self, NewsSeenRequest.MaxCodes);
        }
        catch (JSException)
        {
            // The script did not load: nothing counts as seen.
        }
    }

    /// <summary>Called by js/lt2-seen.js; whether the server has them, so the script tells the rest again with the next ones.</summary>
    [JSInvokable]
    public async Task<bool> Seen(Guid[] codes)
    {
        try
        {
            return (await news.SeenAsync(new NewsSeenRequest { Codes = codes })).IsSuccess;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_watch is not null)
            {
                await _watch.InvokeVoidAsync("stop");
                await _watch.DisposeAsync();
            }

            if (_module is not null)
            {
                await _module.DisposeAsync();
            }
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException)
        {
            // The page is gone.
        }

        _self?.Dispose();
    }
}
