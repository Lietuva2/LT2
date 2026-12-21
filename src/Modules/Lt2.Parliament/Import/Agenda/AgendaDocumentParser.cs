using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Lt2.Parliament.Import.Agenda;

/// <summary>
/// What a draft agenda document gave: its sitting day (null when the heading names none), the day's lines as the entry
/// form takes them (<c>number | stage | title</c>, one a bill), how many, and why the document could not be read.
/// </summary>
internal sealed record AgendaDocumentParse(DateOnly? Day, string Lines, int Count, string? Failure)
{
    public bool Succeeded => Failure is null;
}

/// <summary>
/// Design 8.4, "Reading the draft agenda": a sitting day's draft agenda as e-seimas gives its text
/// (<c>rs/legalact/TAK/{id}/</c>, the HTML the portal page shows in its frame), read row by row as the browser skill
/// <c>seimas-agenda</c> reads it: a row names a bill when one of its non-empty cells is a registration number alone; the
/// next cell is the title (up to "teikėjas –"), the one after holds the stage. A number listed twice keeps its first row.
/// The day is the date in the heading "… Seimo 2026 m. gruodžio 22 d. (antradienio) posėdžių darbotvarkė".
/// </summary>
internal static partial class AgendaDocumentParser
{
    [GeneratedRegex(@"^[XVI]+P-\d+[A-Z]*(\(\d+\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex BillCell();

    [GeneratedRegex(@"(?i)((antrasis|pakartotinis)\s+)?(pateikimas|svarstymas|priėmimas)(\s*,\s*(pateikimas|svarstymas|priėmimas))*", RegexOptions.CultureInvariant)]
    private static partial Regex Stage();

    [GeneratedRegex(@"\s+teikėj(as|a|ai)\s*[-–]", RegexOptions.CultureInvariant)]
    private static partial Regex Presenter();

    [GeneratedRegex(@"(?i)(?<date>\d{4}\s*m\.\s*\p{L}+\s+\d{1,2}\s*d\.)[^<>]{0,40}?posėdžių\s+darbotvarkė", RegexOptions.CultureInvariant)]
    private static partial Regex Heading();

    [GeneratedRegex(@"(?is)<(script|style)\b.*?</\1>", RegexOptions.CultureInvariant)]
    private static partial Regex ScriptOrStyle();

    [GeneratedRegex(@"(?i)<tr\b", RegexOptions.CultureInvariant)]
    private static partial Regex RowStart();

    [GeneratedRegex(@"(?i)<t[dh]\b", RegexOptions.CultureInvariant)]
    private static partial Regex CellStart();

    [GeneratedRegex(@"(?i)</table\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex TableEnd();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Space();

    public static AgendaDocumentParse Parse(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var cleaned = ScriptOrStyle().Replace(html, " ");
        var heading = Heading().Match(Text(cleaned));
        var day = heading.Success ? AgendaParser.DateOf(heading.Groups["date"].Value) : null;
        if (day is null)
        {
            return new AgendaDocumentParse(null, "", 0, "no heading with the sitting day: not a sitting agenda, or the layout changed");
        }

        var rows = RowStart().Matches(cleaned).Select(m => m.Index).ToList();
        if (rows.Count == 0)
        {
            return new AgendaDocumentParse(day, "", 0, "no table rows: the text has not loaded, or the layout changed");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lines = new StringBuilder();
        var count = 0;
        for (var r = 0; r < rows.Count; r++)
        {
            var end = r + 1 < rows.Count ? rows[r + 1] : cleaned.Length;
            var row = cleaned[rows[r]..end];
            if (TableEnd().Match(row) is { Success: true } close)
            {
                row = row[..close.Index];
            }

            var cells = Cells(row);
            var i = cells.FindIndex(c => BillCell().IsMatch(c));
            if (i < 0 || !seen.Add(cells[i]))
            {
                continue;
            }

            var title = Presenter().Split(i + 1 < cells.Count ? cells[i + 1] : "")[0].Trim();
            var stage = i + 2 < cells.Count && Stage().Match(cells[i + 2]) is { Success: true } m ? m.Value.ToLowerInvariant() : "";
            if (count > 0)
            {
                lines.Append('\n');
            }

            lines.Append(cells[i]).Append(" | ").Append(stage).Append(" | ").Append(title);
            count++;
        }

        return new AgendaDocumentParse(day, lines.ToString(), count, null);
    }

    /// <summary>The row's cells as text, empty ones left out (as the skill's script leaves them out before it looks).</summary>
    private static List<string> Cells(string row)
    {
        var starts = CellStart().Matches(row).Select(m => m.Index).ToList();
        var cells = new List<string>();
        for (var c = 0; c < starts.Count; c++)
        {
            var text = Clean(row[starts[c]..(c + 1 < starts.Count ? starts[c + 1] : row.Length)]);
            if (text.Length > 0)
            {
                cells.Add(text);
            }
        }

        return cells;
    }

    /// <summary>A cell's text: tags dropped, entities decoded, white space collapsed, "|" (the line's separator) made "/".</summary>
    private static string Clean(string html) => Text(html).Replace('|', '/');

    private static string Text(string html) => Space().Replace(WebUtility.HtmlDecode(Tag().Replace(html, " ")), " ").Trim();
}
