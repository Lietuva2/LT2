using System.Globalization;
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
    public const int Version = 4;

    public const int MakersMaxLength = 2000;

    public const int PartMaxLength = 40;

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
        (int Makers, int Article, int Opinion)? columns = null;
        var width = 0;
        foreach (var (_, _, rows) in ConclusionTables.Of(ConclusionText.WithoutScripts(html)))
        {
            // A table may go on in another without a heading of its own (XVP-2151, 2026-12-21): the same columns, when as many.
            if (columns is not null && rows.Any(r => r.Count != width))
            {
                columns = null;
            }

            foreach (var row in rows)
            {
                if (Column(row, "Pasiūlymo teikėjas") is { } makers && (Column(row, "Komiteto nuomonė") ?? Column(row, "Komiteto sprendimas")) is { } opinion)
                {
                    // The heading's second row repeats these two and has "str." in place of "Siūloma keisti".
                    columns = (makers, Column(row, "Siūloma keisti") ?? columns?.Article ?? -1, opinion);
                    width = row.Count;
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
}
