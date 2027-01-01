using Lt2.Vocabulary;
using Lt2.Web.Services;
using Microsoft.AspNetCore.Components;

namespace Lt2.Web.Components.Activity;

/// <summary>
/// What the views of "Veikla" share (design 8.35): the person's own pages, so an account whose registration is not finished goes to the
/// sign-in page (a visitor is sent there before the page), and how much of a list the address asks for.
/// </summary>
public abstract class ActivityPageBase : ComponentBase
{
    /// <summary>How many bills a list shows at first.</summary>
    protected const int First = 10;

    /// <summary>The most bills one page shows.</summary>
    private const int Most = 200;

    [Inject]
    internal ActivityReads Reads { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    /// <summary>How many bills the address asks for (<c>?rodyti=</c>).</summary>
    [SupplyParameterFromQuery(Name = "rodyti")]
    public int? Shown { get; set; }

    protected int Take => Math.Clamp(Shown ?? First, First, Most);

    /// <summary>The page with the next step shown; null when there is no more, or the page is as long as one gets.</summary>
    /// <param name="rest">The rest of the address, from its "&amp;".</param>
    protected string? More(string path, bool more, string rest = "") =>
        more && Take < Most ? FormattableString.Invariant($"{path}?rodyti={ListPaging.Next(Take, ListPaging.TextStep, Most)}{rest}") : null;

    protected void ToSignIn() => Navigation.NavigateTo("/prisijungti");
}
