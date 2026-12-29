using System.Text.RegularExpressions;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>Design 8.16.5: a list's sticky row, the first child of its sheet, and a list page's sticky head.</summary>
public static partial class ListHeadSteps
{
    /// <summary>
    /// The sticky row (<c>.list-head</c>) that holds <paramref name="needle"/> (a heading's or a line's <c>id="…"</c>, or a
    /// heading's text), from its opening tag to its closing one; fails unless that row is the first child of the nearest
    /// sheet before it.
    /// </summary>
    public static string StickyRow(string html, string needle)
    {
        var at = html.IndexOf(needle, StringComparison.Ordinal);
        at.ShouldBeGreaterThan(0, $"the page has {needle}");
        var sheet = html.LastIndexOf("class=\"sheet", at, StringComparison.Ordinal);
        sheet.ShouldBeGreaterThan(0, $"{needle} is on a sheet");
        var first = FirstTag().Match(html, html.IndexOf('>', sheet) + 1);
        first.Success.ShouldBeTrue($"the first child of {needle}'s sheet is an element with a class");
        first.Groups["class"].Value.Split(' ').ShouldContain("list-head", $"the first child of {needle}'s sheet is its sticky row");
        var start = first.Groups["open"].Index;
        var close = "</" + first.Groups["tag"].Value + ">";
        var end = html.IndexOf(close, start, StringComparison.Ordinal);
        at.ShouldBeLessThan(end, $"{needle} stands in the sticky row");
        return html[start..(end + close.Length)];
    }

    /// <summary>
    /// A list page's sticky head (design 8.16.5: <c>main &gt; .page-head</c>, where the list's sheet has no heading of its
    /// own), from its opening tag to its closing one: the title and the tab row under it, never the lead or the filters.
    /// </summary>
    public static string PageHead(string html)
    {
        var id = html.IndexOf("id=\"page-head\"", StringComparison.Ordinal);
        id.ShouldBeGreaterThan(0, "the page has its sticky head");
        var start = html.LastIndexOf('<', id);
        var end = html.IndexOf("</div>", id, StringComparison.Ordinal) + "</div>".Length;
        var head = html[start..end];
        head.ShouldStartWith("<div class=\"");
        head[..head.IndexOf('>')].ShouldContain("page-head");
        head.ShouldContain("<h1");
        head.ShouldNotContain("class=\"lead\"");
        head.ShouldNotContain("<form");
        return head;
    }

    /// <summary>
    /// A list's head (design 8.21): the one heading, the page's own name, with the "i" beside it that says what the page is; no
    /// lead on the ground. Returns the head from the heading to the end of the "i".
    /// </summary>
    public static string Heading(string html, string name)
    {
        Regex.Count(html, "<h1[ >]").ShouldBe(1, "one heading");
        var start = html.IndexOf($"<div class=\"page-title\"><h1>{name}</h1>", StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0, $"the page is headed \"{name}\"");
        // The views and the switch of a list's head (.list-tabs), the search on the ground, or the list's sheet: the first of them.
        var end = NextPart().Match(html, start) is { Success: true } next ? next.Index : -1;
        end.ShouldBeGreaterThan(start, "the views, the search or the list follow");
        html.ShouldNotContain("project-tabs");
        return html[start..end];
    }

    [GeneratedRegex("class=\"(?:stack list-top|views|part-box|sheet)[\" ]")]
    private static partial Regex NextPart();

    /// <summary>The first tag after a sheet's opening tag, with only white space before it.</summary>
    [GeneratedRegex("\\G\\s*(?<open><(?<tag>[a-z0-9]+)[^>]*?\\bclass=\"(?<class>[^\"]*)\"[^>]*>)")]
    private static partial Regex FirstTag();
}
