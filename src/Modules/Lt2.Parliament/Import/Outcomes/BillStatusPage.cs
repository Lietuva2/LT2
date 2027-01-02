using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.Import.Outcomes;

/// <summary>What a bill's e-seimas page says of its status: the word, the outcome it names, or why it could not be read.</summary>
internal sealed record BillStatusRead(string? Status, StatedOutcome? Outcome, string? Problem)
{
    /// <summary>The day the bill was registered (<see cref="BillOutcomeRules.RegisteredOn"/>); null when the page names none.</summary>
    public DateOnly? RegisteredOn { get; init; }

    /// <summary>The page is of an earlier text of the bill: it says nothing of how the bill ended, and does not link to the newer one.</summary>
    public bool IsOlderText { get; init; }
}

/// <summary>
/// Design 7.2, "How a bill ended": the status of a bill on its e-seimas page (<c>portal/legalAct/lt/TAP/{id}</c>). The table row
/// "Būsena:" holds the word ("Registruotas", "Atmestas", "Atsiimtas", "Priimtas teisės aktas", "Senas variantas (…)"), and the hidden box
/// beside it the chronology, a line for each event: its day, its name and a number in brackets. Pure.
/// </summary>
internal static partial class BillStatusPage
{
    private const string AdoptedStatus = "Priimtas teisės aktas";
    private const string RejectedStatus = "Atmestas";
    private const string WithdrawnStatus = "Atsiimtas";

    /// <summary>"Senas variantas (kai užregistruojamas naujas projekto variantas)": a newer text has the bill's status.</summary>
    private const string OlderTextStatus = "Senas variantas";

    [GeneratedRegex(@"(?i)<td\b[^>]*>\s*Būsena:\s*</td>\s*<td\b[^>]*>(?<status>[^<]*)", RegexOptions.CultureInvariant)]
    private static partial Regex StatusCell();

    [GeneratedRegex(@"(?is)<td\b[^>]*>\s*Parengė:\s*</td>\s*<td\b[^>]*>(?<names>.*?)</td>", RegexOptions.CultureInvariant)]
    private static partial Regex PreparedCell();

    [GeneratedRegex(@"(?i)<td\b[^>]*>\s*Reg\. Nr\.:\s*</td>\s*<td\b[^>]*>(?<number>.*?)</td>", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex NumberCell();

    [GeneratedRegex(@"<[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    [GeneratedRegex(@"(?is)<div\b[^>]*\bid=""mainForm:chronologyOverlay""[^>]*>(?<lines>.*?)</div>\s*</div>", RegexOptions.CultureInvariant)]
    private static partial Regex ChronologyBox();

    [GeneratedRegex(@"(?i)(?<day>\d{4}-\d{2}-\d{2})\s*<span\b[^>]*>(?<event>[^<]*)</span>(?:\s*<span\b[^>]*>\s*\((?<note>[^<]*)\)\s*</span>)?", RegexOptions.CultureInvariant)]
    private static partial Regex ChronologyLine();

    /// <summary>
    /// Reads the page. The outcome is the chronology's (<see cref="BillOutcomeRules.Of"/>) and counts only under a status that
    /// says the bill ended; such a status without its event in the chronology, or a page without a status, is
    /// <see cref="ReadingProblems.NoStatus"/>.
    /// </summary>
    public static BillStatusRead Parse(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var status = StatusCell().Match(html) is { Success: true } cell ? WebUtility.HtmlDecode(cell.Groups["status"].Value).Trim() : "";
        if (status.Length == 0)
        {
            return new BillStatusRead(null, null, ReadingProblems.NoStatus);
        }

        var kind = status switch
        {
            AdoptedStatus => BillOutcomeKinds.Adopted,
            RejectedStatus => BillOutcomeKinds.Rejected,
            WithdrawnStatus => BillOutcomeKinds.Withdrawn,
            _ => null,
        };
        var chronology = Chronology(html);
        var outcome = kind is null ? null : BillOutcomeRules.Of(chronology);
        return new BillStatusRead(status, outcome?.Outcome == kind ? outcome : null, outcome?.Outcome == kind ? null : ReadingProblems.NoStatus)
        {
            RegisteredOn = BillOutcomeRules.RegisteredOn(chronology),
            IsOlderText = status.StartsWith(OlderTextStatus, StringComparison.Ordinal),
        };
    }

    /// <summary>Who prepared the text, as "Parengė:" names them with commas between; null for a page without the line.</summary>
    public static string? PreparedBy(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        return PreparedCell().Match(html) is { Success: true } cell ? WebUtility.HtmlDecode(Tag().Replace(cell.Groups["names"].Value, " ")).Trim() : null;
    }

    /// <summary>The page is of the bill's first text: its "Reg. Nr.:" has no revision (<c>XVP-1334</c>, not <c>XVP-1334(2)</c>).</summary>
    public static bool IsFirstText(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        return NumberCell().Match(html) is { Success: true } cell
            && BillNumbers.Whole(WebUtility.HtmlDecode(Tag().Replace(cell.Groups["number"].Value, " "))) is { Revision: 1 };
    }

    private static List<ChronologyEntry> Chronology(string html) =>
        ChronologyBox().Match(html) is { Success: true } box
            ? ChronologyLine().Matches(box.Groups["lines"].Value)
                .Select(m => (Read: DateOnly.TryParseExact(m.Groups["day"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day), Day: day, Line: m))
                .Where(e => e.Read)
                .Select(e => new ChronologyEntry(
                    e.Day,
                    WebUtility.HtmlDecode(e.Line.Groups["event"].Value).Trim(),
                    e.Line.Groups["note"] is { Success: true } note ? WebUtility.HtmlDecode(note.Value).Trim() : null))
                .ToList()
            : [];
}
