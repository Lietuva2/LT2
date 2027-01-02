using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Lt2.SharedKernel;

namespace Lt2.Parliament.Import.BillTexts;

/// <summary>A bill's portal page's form as e-seimas left it: where its partial requests go, and its view state.</summary>
internal sealed record PortalForm(string Action, string ViewState);

/// <summary>
/// One document of a bill's related-documents tab: what kind it is ("Aiškinamasis raštas"), its id, category and date, and the heading it
/// stands under ("Projektą lydintis dokumentas (3)"; empty when there is none).
/// </summary>
internal sealed record RelatedDocument(string Kind, string Id, string Category, DateOnly? Day, string Group = "");

/// <summary>
/// Design 8.13, "Reading the official texts": what the e-seimas pages a bill's official texts come from hold, read as the
/// browser skill <c>seimas-project-description</c> reads them. The bill's e-seimas address
/// (<c>portal/legalAct/lt/TAP/{id}</c>) names its text; <c>rs/legalact/{TAP|TAK}/{id}/</c> gives a document as HTML (exported
/// from Word); the portal page does not hold its related documents, which its accordion's tab
/// <c>mainForm:accordionRight:tabRelatedDocuments</c> loads by a partial request; the tab lists each document as
/// "Aiškinamasis raštas XVP-1375 2026-04-03" with a link <c>/portal/legalAct/lt?documentId={id}&amp;category=TAK</c>. Pure.
/// </summary>
internal static partial class BillTextPages
{
    public const string RelatedTab = "mainForm:accordionRight:tabRelatedDocuments";
    private const string Accordion = "mainForm:accordionRight";

    /// <summary>The kind of an explanatory note in the related-documents tab.</summary>
    public const string ExplanatoryNoteKind = "Aiškinamasis raštas";

    /// <summary>The kind of a comparison version in the related-documents tab.</summary>
    public const string ComparisonKind = "Lyginamasis variantas";

    /// <summary>The heading of the version before the page's own in the related-documents tab ("Kitas projekto variantas" is somebody else's bill on the same matter).</summary>
    public const string EarlierVersionGroup = "Ankstesnis projekto variantas";

    [GeneratedRegex(@"^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexId();

    [GeneratedRegex(@"(?i)<div\b[^>]*\bui-datalist-header\b[^>]*>(?<group>[^<]*)</div>", RegexOptions.CultureInvariant)]
    private static partial Regex GroupHeading();

    [GeneratedRegex(@"(?i)<form\b[^>]*\bid=""mainForm""[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex FormStart();

    [GeneratedRegex(@"(?i)\baction=""(?<action>[^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex FormAction();

    [GeneratedRegex(@"(?i)<input\b[^>]*\bname=""jakarta\.faces\.ViewState""[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex ViewStateInput();

    [GeneratedRegex(@"(?i)\bvalue=""(?<value>[^""]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex ValueAttribute();

    [GeneratedRegex(@"(?is)<span\b[^>]*>\s*\d+\.\s*</span>(?<kind>[^<]*)<a\b[^>]*\bhref=""[^""]*documentId=(?<id>[0-9A-Za-z.]+)(?:&amp;|&)category=(?<category>[A-Z]+)[^""]*""", RegexOptions.CultureInvariant)]
    private static partial Regex RelatedRow();

    [GeneratedRegex(@"(?s)<update id=""mainForm:accordionRight""><!\[CDATA\[(?<html>.*?)\]\]></update>.*</partial-response>\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex WholeTab();

    [GeneratedRegex(@"(?<date>\d{4}-\d{2}-\d{2})\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingDate();

    [GeneratedRegex(@"(?i)<td\b[^>]*>\s*Reg\. Nr\.:\s*</td>\s*<td\b[^>]*>(?<number>[^<]*)", RegexOptions.CultureInvariant)]
    private static partial Regex RegistrationNumber();

    [GeneratedRegex(@"(?i)<td\b[^>]*>\s*Reg\. data:\s*</td>\s*<td\b[^>]*>\s*(?<day>\d{4}-\d{2}-\d{2})", RegexOptions.CultureInvariant)]
    private static partial Regex RegistrationDay();

    [GeneratedRegex(@"(?is)<(script|style|head)\b.*?</\1\s*>|<!--.*?-->", RegexOptions.CultureInvariant)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"(?i)<br\b[^>]*>|</(p|div|h[1-6]|li|tr|table|blockquote)\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex LineEnd();

    [GeneratedRegex(@"(?i)</t[dh]\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex CellEnd();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t\f\v\u00a0\u2002\u2003\u2009]+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    /// <summary>The id of the bill's text in its e-seimas address (<c>…/portal/legalAct/lt/TAP/{id}</c>), or null.</summary>
    public static string? BillDocumentId(string? address) => BillTextAddresses.BillDocumentId(address);

    /// <summary>The registration number as a bill's portal page gives it, with its revision ("XVP-2135(2)"), and its day; null for what the page does not say.</summary>
    public static (string? Number, DateOnly? Day) Registration(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var number = RegistrationNumber().Match(page) is { Success: true } n ? WebUtility.HtmlDecode(n.Groups["number"].Value).Trim() : "";
        DateOnly? day = RegistrationDay().Match(page) is { Success: true } d
            && DateOnly.TryParseExact(d.Groups["day"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                ? parsed
                : null;
        return (number.Length == 0 ? null : number, day);
    }

    /// <summary>
    /// A document's text as plain paragraphs, one a line: what is shown, without scripts, styles or comments, table cells
    /// apart. An empty string when nothing is shown.
    /// </summary>
    public static string PlainText(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        // A line break in the source is only a space (Word wraps a paragraph's lines); paragraphs end at their tags.
        var flat = Hidden().Replace(html, " ").Replace('\r', ' ').Replace('\n', ' ');
        var marked = CellEnd().Replace(LineEnd().Replace(flat, "\n"), " \t ");
        var text = WebUtility.HtmlDecode(Tag().Replace(marked, " "));
        var lines = new StringBuilder();
        foreach (var raw in text.Split('\n'))
        {
            var line = Spaces().Replace(raw, " ").Trim();
            if (line.Length > 0)
            {
                lines.Append(line).Append('\n');
            }
        }

        return lines.ToString().TrimEnd();
    }

    /// <summary>The portal page's form (its action, with entities decoded, and its view state), or null when it has none.</summary>
    public static PortalForm? Form(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (FormStart().Match(page) is not { Success: true } form
            || FormAction().Match(form.Value) is not { Success: true } action
            || ViewStateInput().Match(page, form.Index) is not { Success: true } input
            || ValueAttribute().Match(input.Value) is not { Success: true } value
            || value.Groups["value"].Value.Length == 0)
        {
            return null;
        }

        return new PortalForm(WebUtility.HtmlDecode(action.Groups["action"].Value), WebUtility.HtmlDecode(value.Groups["value"].Value));
    }

    /// <summary>The fields of the partial request that opens the related-documents tab, as a browser sends them.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> RelatedRequest(PortalForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        return
        [
            new("jakarta.faces.partial.ajax", "true"),
            new("jakarta.faces.source", Accordion),
            new("jakarta.faces.partial.execute", Accordion),
            new("jakarta.faces.partial.render", Accordion),
            new(Accordion, Accordion),
            new(Accordion + "_contentLoad", "true"),
            new(Accordion + "_newTab", RelatedTab),
            new(Accordion + "_tabindex", "0"),
            new("mainForm", "mainForm"),
            new("jakarta.faces.ViewState", form.ViewState),
        ];
    }

    /// <summary>
    /// The documents the related-documents tab lists, in its order; null when the answer is not that tab or was cut before its end, as the
    /// document it lacks may be the latest (an empty list when the tab lists none).
    /// </summary>
    public static IReadOnlyList<RelatedDocument>? Related(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (WholeTab().Match(answer) is not { Success: true } tab)
        {
            return null;
        }

        var html = tab.Groups["html"].Value;
        var headings = GroupHeading().Matches(html);
        var documents = new List<RelatedDocument>();
        foreach (Match row in RelatedRow().Matches(html))
        {
            var heading = headings.LastOrDefault(h => h.Index < row.Index)?.Groups["group"].Value ?? "";
            var kind = Spaces().Replace(WebUtility.HtmlDecode(row.Groups["kind"].Value), " ").Trim();
            DateOnly? day = TrailingDate().Match(kind) is { Success: true } d
                && DateOnly.TryParseExact(d.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                    ? parsed
                    : null;
            documents.Add(new RelatedDocument(kind, row.Groups["id"].Value, row.Groups["category"].Value, day, WebUtility.HtmlDecode(heading).Trim()));
        }

        return documents;
    }

    /// <summary>
    /// The bill's explanatory note among its related documents: a TAK document (with an e-seimas id, which its text is read
    /// by) of the kind "Aiškinamasis raštas", the latest
    /// dated when there are several; null when there is none.
    /// </summary>
    public static RelatedDocument? ExplanatoryNote(IEnumerable<RelatedDocument> related) => Latest(related, ExplanatoryNoteKind);

    /// <summary>
    /// The id of the bill's version before this one among its related documents, null for a first version. A new version often comes
    /// without an explanatory note: the bill's note then stays on the version it was registered with.
    /// </summary>
    public static string? EarlierVersion(IEnumerable<RelatedDocument> related) =>
        related.FirstOrDefault(d => d.Category == "TAP" && d.Group.StartsWith(EarlierVersionGroup, StringComparison.OrdinalIgnoreCase) && HexId().IsMatch(d.Id))?.Id;

    /// <summary>The bill's comparison version among its related documents, chosen as its explanatory note is; null when there is none.</summary>
    public static RelatedDocument? Comparison(IEnumerable<RelatedDocument> related) => Latest(related, ComparisonKind);

    private static RelatedDocument? Latest(IEnumerable<RelatedDocument> related, string kind) =>
        related
            .Where(d => d.Category == "TAK" && d.Kind.StartsWith(kind, StringComparison.OrdinalIgnoreCase) && HexId().IsMatch(d.Id))
            .Select((d, i) => (Document: d, Order: i))
            .OrderByDescending(x => x.Document.Day ?? DateOnly.MinValue)
            .ThenByDescending(x => x.Order)
            .Select(x => x.Document)
            .FirstOrDefault();
}
