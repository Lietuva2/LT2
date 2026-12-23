using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Lt2.Parliament.Import.Conclusions;

/// <summary>A table of a conclusion: where it stands in the document, and its rows as their cells' texts.</summary>
internal sealed record ConclusionTable(int Start, int End, List<List<string>> Rows);

/// <summary>The tables of a main committee's conclusion, most of them of proposals (design 8.32.3, 8.33.2).</summary>
internal static partial class ConclusionTables
{
    [GeneratedRegex(@"(?i)<(?<end>/)?(?<tag>table|tr|td|th)\b(?<attributes>[^>]*)>", RegexOptions.CultureInvariant)]
    private static partial Regex TableTag();

    [GeneratedRegex(@"(?i)\b(?<name>rowspan|colspan)\s*=\s*[""']?\s*(?<n>\d{1,3})", RegexOptions.CultureInvariant)]
    private static partial Regex Span();

    /// <summary>
    /// Every table's rows as their cells' texts, a cell that spans rows or columns repeated in each, as the page shows it. A table
    /// inside a cell is that cell's text and a table of its own, before the one around it.
    /// </summary>
    public static IReadOnlyList<ConclusionTable> Of(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var tables = new List<ConclusionTable>();
        var open = new Stack<Grid>();
        foreach (Match tag in TableTag().Matches(html))
        {
            var end = tag.Groups["end"].Success;
            switch (tag.Groups["tag"].Value.ToLowerInvariant())
            {
                case "table" when !end:
                    open.Push(new Grid(tag.Index));
                    break;
                case "table" when open.Count > 0:
                    var closed = open.Pop();
                    closed.EndCell(html, tag.Index);
                    tables.Add(new ConclusionTable(closed.Start, tag.Index + tag.Length, closed.Rows));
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

    /// <summary>
    /// The document without its tables of proposals, for what it says of the bill: each proposal has its own "Komiteto sprendimas",
    /// "Pritarti" and vote there. Such a table has a heading for who proposes or for the committee's opinion or decision; one after it
    /// without a heading and with as many columns is its continuation.
    /// </summary>
    public static string WithoutProposals(string html)
    {
        var text = new StringBuilder();
        var (width, at) = ((int?)null, 0);
        var proposals = new List<ConclusionTable>();
        foreach (var table in Of(html))
        {
            if (table.Rows.Find(r => r.Exists(IsHeading)) is { } heading)
            {
                width = heading.Count;
            }
            else if (width is not null && table.Rows.Exists(r => r.Count != width))
            {
                width = null;
            }

            if (width is not null)
            {
                proposals.Add(table);
            }
        }

        foreach (var table in proposals.OrderBy(t => t.Start).Where(t => t.Start >= at))
        {
            text.Append(html, at, table.Start - at).Append(' ');
            at = table.End;
        }

        return text.Append(html, at, html.Length - at).ToString();
    }

    private static bool IsHeading(string cell) =>
        cell.StartsWith("Pasiūlymo teikėjas", StringComparison.OrdinalIgnoreCase)
        || cell.TrimEnd(':', ' ') is var words && (words.Equals("Komiteto nuomonė", StringComparison.OrdinalIgnoreCase) || words.Equals("Komiteto sprendimas", StringComparison.OrdinalIgnoreCase));

    private sealed class Grid(int start)
    {
        public int Start => start;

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

        public void BeginCell(int from, string attributes)
        {
            if (Rows.Count == 0)
            {
                NewRow();
            }

            (_start, _rows, _columns) = (from, 1, 1);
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
            if (_start is not { } from)
            {
                return;
            }

            _start = null;
            var text = ConclusionText.Of(html[from..end]);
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
