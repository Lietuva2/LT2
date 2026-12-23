using System.Net;
using System.Text.RegularExpressions;

namespace Lt2.Parliament.Import.Conclusions;

/// <summary>
/// A conclusion's HTML as the words a reader sees. A tag that begins a line or a cell parts two words; any other does not, since
/// the documents, written in Word, may split a word or a date in its middle ("202" "6" "-11-11", XVP-2007, 2026-12-23).
/// </summary>
internal static partial class ConclusionText
{
    [GeneratedRegex(@"(?is)<!--.*?-->|<(script|style)\b.*?</\1\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex NotText();

    [GeneratedRegex(@"(?i)</?(?:p|div|br|hr|table|tbody|thead|tr|td|th|ul|ol|li|h[1-6]|title|head|body|html)\b[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex Block();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Space();

    /// <summary>The document without its comments, scripts and styles.</summary>
    public static string WithoutScripts(string html) => NotText().Replace(html, " ");

    /// <summary>The text of a part of it, white space as one space.</summary>
    public static string Of(string html) => Space().Replace(WebUtility.HtmlDecode(Tag().Replace(Block().Replace(html, " "), "")), " ").Trim();
}
