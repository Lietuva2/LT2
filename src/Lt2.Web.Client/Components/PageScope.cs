using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;

namespace Lt2.Web.Client.Components;

/// <summary>
/// Lets the shared states of a page's islands (<see cref="Appeals.MyBillState"/>, <see cref="Agenda.MyAgendaState"/>,
/// <see cref="Comments.CommentState"/>, <see cref="MyAccountState"/>) know that another page has arrived, so they forget the
/// person's own answers they keep (each compares <see cref="Number"/> with the one it read for). In the browser a scoped
/// service lives as long as the tab, not the page: enhanced navigation (a link, Back and Forward) patches the next page in and keeps the same WebAssembly app, so without this the
/// islands of the next page would show the answers read on an earlier one (owner, 2026-11-28: after a side taken on the
/// bill's page, Back to the list showed the list's buttons as they were, and a press there sent the old side). Another
/// page is another path or query; a fragment, or the same address read again (<c>Navigation.Refresh()</c>), is the same
/// page, and an island's own change of the address (a tab, "Rodyti daugiau") only makes the next read ask again.
/// </summary>
public sealed class PageScope : IDisposable
{
    private readonly NavigationManager _navigation;
    private string? _page;

    public PageScope(NavigationManager navigation)
    {
        _navigation = navigation;
        _page = TryPage(navigation);
        navigation.LocationChanged += OnLocationChanged;
    }

    /// <summary>The page the tab shows, counted from 0: one more each time another page arrives.</summary>
    public int Number { get; private set; }

    /// <summary>The page an address shows: its path and query, without the fragment (a pure rule).</summary>
    public static string PageOf(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var hash = uri.IndexOf('#', StringComparison.Ordinal);
        return hash < 0 ? uri : uri[..hash];
    }

    public void Dispose() => _navigation.LocationChanged -= OnLocationChanged;

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        var page = PageOf(e.Location);
        if (string.Equals(page, _page, StringComparison.Ordinal))
        {
            return;
        }

        _page = page;
        Number++;
    }

    private static string? TryPage(NavigationManager navigation)
    {
        try
        {
            return PageOf(navigation.Uri);
        }
        catch (InvalidOperationException)
        {
            // Not initialised yet: the first change of address counts as another page.
            return null;
        }
    }
}
