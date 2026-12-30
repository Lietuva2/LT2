using System.Text.RegularExpressions;

namespace Lt2.Parliament.Import.BillTexts;

/// <summary>
/// Design 8.13, 8.33.3: an e-seimas document (exported from Word) that shows a change by its formatting, as the AI is given it:
/// a bill's comparison version (lyginamasis variantas) and an MP's proposal, which is a table. Both repeat the article with the
/// deleted wording struck out (<c>&lt;s&gt;</c>) and the added mostly in bold, side by side
/// ("<c>&lt;s&gt;50 000&lt;/s&gt; &lt;b&gt;70 000&lt;/b&gt; eurų</c>"); as plain text the two could not be told apart, so they
/// are marked <c>[-…-]</c> and <c>[+…+]</c>, and a superscript <c>^</c> ("1¹ dalis" is not "11 dalis"). Pure.
/// </summary>
internal static partial class MarkedText
{
    [GeneratedRegex(@"(?i)<(?:s|strike|del)(?:\s[^>]*)?>", RegexOptions.CultureInvariant)]
    private static partial Regex DeletedStart();

    [GeneratedRegex(@"(?i)</(?:s|strike|del)\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex DeletedEnd();

    [GeneratedRegex(@"(?i)<(?:b|strong|ins|u)(?:\s[^>]*)?>", RegexOptions.CultureInvariant)]
    private static partial Regex BoldStart();

    [GeneratedRegex(@"(?i)</(?:b|strong|ins|u)\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex BoldEnd();

    [GeneratedRegex(@"(?i)<sup(?:\s[^>]*)?>", RegexOptions.CultureInvariant)]
    private static partial Regex Superscript();

    /// <summary>Marks around nothing, and one mark ending where the same starts again.</summary>
    [GeneratedRegex(@"\[\+\s*\+\]|\[-\s*-\]|\+\][ ]*\[\+|-\][ ]*\[-", RegexOptions.CultureInvariant)]
    private static partial Regex Pointless();

    /// <summary>The text as <see cref="BillTextPages.PlainText"/> gives it, with the marks; an empty string when nothing is shown.</summary>
    public static string Of(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var marked = Superscript().Replace(BoldEnd().Replace(BoldStart().Replace(DeletedEnd().Replace(DeletedStart().Replace(html, "[-"), "-]"), "[+"), "+]"), "^");
        var text = BillTextPages.PlainText(marked);
        for (var next = Pointless().Replace(text, " "); next != text; next = Pointless().Replace(text, " "))
        {
            text = next;
        }

        return BillTextPages.PlainText(System.Net.WebUtility.HtmlEncode(text).Replace("\n", "<br>", StringComparison.Ordinal));
    }
}
