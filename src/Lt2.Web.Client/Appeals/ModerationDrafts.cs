using Microsoft.JSInterop;

namespace Lt2.Web.Client.Appeals;

/// <summary>What a moderator typed in the form of one action on a bill.</summary>
public sealed record ModerationDraft(
    string Description, string PlainTitle, string? DescriptionUrl, string Source, bool FromDraft, bool WrittenByAi, string Statement,
    int? Threshold, string? Planned, string Stage, string? CloseReason, string? DecidedOn, string? SourceUrl);

/// <summary>
/// The forms of a bill's and a vote's actions closed before they were sent (design 8.12.3, 7.2), so an Escape or a phone's "back" loses no typed text:
/// kept in the memory of the open tab, by the bill's number or the vote (<c>VoteDialogBase.DraftsOf</c>) and the action, across the site's pages (a scoped service of the
/// browser lives as long as the tab), until sent, discarded or the tab is closed or reloaded. Nothing is stored in the browser
/// (design 8.22.1), and on the server nothing is ever kept. While one is kept, or an open form holds something typed, the browser
/// asks before the tab is closed or reloaded, on every page of the site (<c>js/lt2-unsaved.js</c>).
/// </summary>
public sealed class ModerationDrafts(IJSRuntime js)
{
    private readonly Dictionary<string, object> _kept = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<object> _typed = [];
    private bool _told;

    public T? Of<T>(string item, string action)
        where T : class => _kept.GetValueOrDefault(Key(item, action)) as T;

    public bool Has(string item, string action) => _kept.ContainsKey(Key(item, action));

    public void Keep(string item, string action, object draft)
    {
        _kept[Key(item, action)] = draft;
        Tell();
    }

    public void Drop(string item, string action)
    {
        _kept.Remove(Key(item, action));
        Tell();
    }

    /// <summary>Whether the open <paramref name="form"/> holds something typed: said after each render, before a page that replaces it arrives.</summary>
    public void Editing(object form, bool typed)
    {
        _ = typed ? _typed.Add(form) : _typed.Remove(form);
        Tell();
    }

    private static string Key(string item, string action) => item + "/" + action;

    private void Tell()
    {
        var pending = _kept.Count + _typed.Count > 0;
        if (pending != _told)
        {
            _told = pending;
            _ = TellAsync(pending);
        }
    }

    private async Task TellAsync(bool pending)
    {
        try
        {
            await js.InvokeVoidAsync("lt2Unsaved.keep", pending);
        }
        catch (Exception ex) when (ex is JSException or OperationCanceledException)
        {
            // Without the browser's question the text is still kept in the tab.
        }
    }
}
