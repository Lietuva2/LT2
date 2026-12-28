using System.Net;
using Lt2.Web.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>
/// A bill's row in the lists as a visitor reads it: the agenda's page (the front page's rows are the same component over the
/// same cached answer) and <c>/projektai</c>.
/// </summary>
public static class ListRowSteps
{
    /// <summary>The bill's row on <c>/darbotvarke</c> under <paramref name="day"/>, its whole day shown, read afresh (not the minute's copy).</summary>
    public static async Task<string> AgendaRowAsync(this Lt2Factory factory, TestBrowser browser, string number, DateOnly day)
    {
        factory.Services.GetRequiredService<IMemoryCache>().Remove(FrontPageAgenda.CacheKey);
        var html = WebUtility.HtmlDecode(await browser.Client.GetStringAsync($"/darbotvarke?diena={day:yyyy-MM-dd}:9999"));
        return Item(html, $"<li class=\"tl-item\" id=\"agenda-{day:yyyy-MM-dd}-{number}\"");
    }

    /// <summary>The bill's row on <c>/projektai</c>, found by its number.</summary>
    public static async Task<string> ProjectsRowAsync(this TestBrowser browser, string number)
    {
        var html = WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/projektai?q=" + Uri.EscapeDataString(number)));
        return Item(html, $"<li class=\"tl-item\" id=\"bill-{number}\"");
    }

    private static string Item(string html, string start)
    {
        var at = html.IndexOf(start, StringComparison.Ordinal);
        at.ShouldBeGreaterThanOrEqualTo(0, $"the page has the row {start}");
        var end = html.IndexOf("</li>", at, StringComparison.Ordinal);
        return System.Text.RegularExpressions.Regex.Replace(html[at..end], @"\s+", " ");
    }
}
