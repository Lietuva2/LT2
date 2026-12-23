using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.Vocabulary;

namespace Lt2.Parliament.Import.Conclusions;

/// <summary>
/// Design 8.33.2: what a main committee's conclusion says of each proposal the MPs made. Its tables of proposals have a heading
/// of two rows: "Pasiūlymo teikėjas, data", "Siūloma keisti" over "str.", "str. d." and "p.", at times "Pastabos", then "Pasiūlymo turinys",
/// "Komiteto nuomonė" ("Komiteto sprendimas" in an additional conclusion) and the arguments. The columns are found by those
/// words, never by their number. Only the rows that name MPs are read; the text, the arguments and the committee's own votes are not.
/// </summary>
internal static partial class ConclusionOpinionParser
{
    /// <summary>Raised when the reading changes: a stored conclusion read by an older one is read again.</summary>
    public const int Version = 1;

    public const int MakersMaxLength = 2000;

    public const int PartMaxLength = 40;

    [GeneratedRegex(@"(?is)<!--.*?-->|<(script|style)\b.*?</\1\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex NotText();

    [GeneratedRegex(@"(?i)<(?<end>/)?(?<tag>table|tr|td|th)\b(?<attributes>[^>]*)>", RegexOptions.CultureInvariant)]
    private static partial Regex TableTag();

    [GeneratedRegex(@"(?i)\b(?<name>rowspan|colspan)\s*=\s*[""']?\s*(?<n>\d{1,3})", RegexOptions.CultureInvariant)]
    private static partial Regex Span();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Space();

    /// <summary>"2026 m. gruodžio 18 d." or "2026-12-18".</summary>
    [GeneratedRegex(@"(?<y>\d{4})\s*(?:m\.\s*(?<month>\p{L}+)\s+(?<d>\d{1,2})\s*d\.?|-(?<m>\d{2})-(?<d>\d{2}))", RegexOptions.CultureInvariant)]
    private static partial Regex Day();

    [GeneratedRegex(@"(?i)\bSeimo\s+nar", RegexOptions.CultureInvariant)]
    private static partial Regex OfMps();

    [GeneratedRegex(@"^(?<number>\d+(?:[-–]\d+)?)\s*(?<added>\(?N\)?)?\.?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Article();

    /// <summary>The lines on MPs' proposals, in the document's order; none when it has no such table.</summary>
    public static IReadOnlyList<ConclusionOpinion> Read(string documentId, string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var lines = new List<ConclusionOpinion>();
        foreach (var rows in Tables(NotText().Replace(html, " ")))
        {
            (int Makers, int Article, int Opinion)? columns = null;
            foreach (var row in rows)
            {
                if (Column(row, "Pasiūlymo teikėjas") is { } makers && (Column(row, "Komiteto nuomonė") ?? Column(row, "Komiteto sprendimas")) is { } opinion)
                {
                    // The heading's second row repeats these two and has "str." in place of "Siūloma keisti".
                    columns = (makers, Column(row, "Siūloma keisti") ?? columns?.Article ?? -1, opinion);
                    continue;
                }

                if (columns is not { } at || row.Count <= Math.Max(at.Makers, at.Opinion) || !OfMps().IsMatch(row[at.Makers]) || Day().Matches(row[at.Makers]).LastOrDefault() is not { } day
                    || DayOf(day) is not { } proposedOn)
                {
                    continue;
                }

                lines.Add(new ConclusionOpinion
                {
                    DocumentId = documentId,
                    Position = lines.Count + 1,
                    Makers = Cut(row[at.Makers].Remove(day.Index, day.Length).Trim(' ', ',', ';'), MakersMaxLength),
                    ProposedOn = proposedOn,
                    Part = at.Article < 0 ? null : PartOf(row[at.Article]),
                    Opinion = OpinionOf(row[at.Opinion]),
                });
            }
        }

        return lines;
    }

    /// <summary>"Pritarti.", "Nepritarti." or "Pritarti iš dalies …"; one that says both of parts of it is in part; any other is not known.</summary>
    internal static string? OpinionOf(string cell)
    {
        var text = cell.TrimStart().ToLower(CultureInfo.GetCultureInfo("lt-LT"));
        return text.StartsWith("nepritarti", StringComparison.Ordinal)
                ? text.IndexOf(" pritarti", StringComparison.Ordinal) > 0 ? ProposalOutcomes.Partly : ProposalOutcomes.Rejected
            : !text.StartsWith("pritarti", StringComparison.Ordinal) ? null
            : text.Contains("iš dalies", StringComparison.Ordinal) || text.Contains("nepritarti", StringComparison.Ordinal) ? ProposalOutcomes.Partly
            : ProposalOutcomes.Accepted;
    }

    private static string? PartOf(string cell) =>
        Article().Match(cell) is { Success: true } a ? (a.Groups["added"].Success ? "naujas " : "") + a.Groups["number"].Value + " straipsnis" : null;

    private static DateOnly? DayOf(Match day)
    {
        var month = day.Groups["month"].Success ? AgendaParser.Month(day.Groups["month"].Value) : int.Parse(day.Groups["m"].Value, CultureInfo.InvariantCulture);
        return month is { } m && DateOnly.TryParseExact(
            $"{day.Groups["y"].Value}-{m:00}-{int.Parse(day.Groups["d"].Value, CultureInfo.InvariantCulture):00}", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : null;
    }

    private static int? Column(List<string> row, string heading) =>
        row.FindIndex(c => c.StartsWith(heading, StringComparison.OrdinalIgnoreCase)) is >= 0 and var i ? i : null;

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];

    /// <summary>
    /// Every table's rows as their cells' texts, a cell that spans rows or columns repeated in each, as the page shows it. A table
    /// inside a cell is that cell's text and a table of its own.
    /// </summary>
    private static List<List<List<string>>> Tables(string html)
    {
        var tables = new List<List<List<string>>>();
        var open = new Stack<Grid>();
        foreach (Match tag in TableTag().Matches(html))
        {
            var end = tag.Groups["end"].Success;
            switch (tag.Groups["tag"].Value.ToLowerInvariant())
            {
                case "table" when !end:
                    open.Push(new Grid());
                    break;
                case "table" when open.Count > 0:
                    var closed = open.Pop();
                    closed.EndCell(html, tag.Index);
                    tables.Add(closed.Rows);
                    break;
                case "tr" when open.Count > 0:
                    open.Peek().EndCell(html, tag.Index);
                    if (!end)
                    {
                        open.Peek().NewRow();
                    }

                    break;
                case "td" or "th" when open.Count > 0:
                    open.Peek().EndCell(html, tag.Index);
                    if (!end)
                    {
                        open.Peek().BeginCell(tag.Index + tag.Length, tag.Groups["attributes"].Value);
                    }

                    break;
            }
        }

        return tables;
    }

    private sealed class Grid
    {
        /// <summary>The cells above that go on into the row being read, by column: their text and in how many rows more.</summary>
        private readonly Dictionary<int, (string Text, int Left)> _down = [];

        private int? _start;
        private int _rows;
        private int _columns;

        public List<List<string>> Rows { get; } = [];

        public void NewRow()
        {
            Rows.Add([]);
            FromAbove();
        }

        public void BeginCell(int start, string attributes)
        {
            if (Rows.Count == 0)
            {
                NewRow();
            }

            (_start, _rows, _columns) = (start, 1, 1);
            foreach (Match span in Span().Matches(attributes))
            {
                var n = Math.Max(1, int.Parse(span.Groups["n"].Value, CultureInfo.InvariantCulture));
                if (span.Groups["name"].Value.StartsWith("r", StringComparison.OrdinalIgnoreCase))
                {
                    _rows = n;
                }
                else
                {
                    _columns = n;
                }
            }
        }

        public void EndCell(string html, int end)
        {
            if (_start is not { } start)
            {
                return;
            }

            _start = null;
            var text = Space().Replace(WebUtility.HtmlDecode(Tag().Replace(html[start..end], " ")), " ").Trim();
            for (var i = 0; i < _columns; i++)
            {
                if (_rows > 1)
                {
                    _down[Rows[^1].Count] = (text, _rows - 1);
                }

                Rows[^1].Add(text);
            }

            FromAbove();
        }

        private void FromAbove()
        {
            while (_down.Remove(Rows[^1].Count, out var above))
            {
                if (above.Left > 1)
                {
                    _down[Rows[^1].Count] = (above.Text, above.Left - 1);
                }

                Rows[^1].Add(above.Text);
            }
        }
    }
}
