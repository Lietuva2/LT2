using System.Text.RegularExpressions;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.Import.Conclusions;

/// <summary>
/// What a main committee's conclusion gave: the committee's name as written, the bill it names, its date, the decision
/// (<see cref="CommitteeDecisions"/>) and the vote; or why it could not be read (<see cref="ReadingProblems"/>, with a detail).
/// </summary>
internal sealed record ConclusionParse(
    string? Committee, string? BillNumber, DateOnly? Day, string? Decision, bool Consensus, int? For, int? Against, int? Abstain,
    string? Failure, string? Detail = null)
{
    public bool Succeeded => Failure is null;

    /// <summary>A "papildoma išvada", on what came after the committee's conclusion: often it decides only on each proposal.</summary>
    public bool Additional { get; init; }
}

/// <summary>
/// Design 8.32.3, "Reading the conclusions": a main committee's conclusion as e-seimas gives its text
/// (<c>rs/legalact/TAK/{id}/</c>), read as the browser skill <c>seimas-committee-agenda</c> reads it. The heading names the
/// committee ("LIETUVOS RESPUBLIKOS SEIMO aplinkos apsaugos komitetas PAGRINDINIO KOMITETO IŠVADA DĖL … PROJEKTO NR.
/// XVP-1810"), then the date ("2026-11-11 Nr. 107-P-50"); "Sprendimas:" holds the decision ("pritarti" in any wording,
/// "grąžinti iniciatoriams tobulinti", "atmesti": the first of the three words) and "Balsavimo rezultatai:" the vote
/// ("už – 7, prieš – 0, susilaikė – 0", or "bendru sutarimu", at times after "pritarta"). As the documents are written (2026-12-23): the
/// proposals' tables are left out, each proposal having its own decision and vote there (<see cref="ConclusionTables.WithoutProposals"/>); the
/// number may be in small letters, "SEIMO" may be missing from the heading, a dash before a number, and the colon after "7.2. Sprendimas".
/// And (2026-12-24): the committee in the genitive ("komiteto PAGRINDINIO KOMITETO PAPILDOMA IŠVADA"), a date with spaces or a line's
/// underscores in it, the decision right after "7. Komiteto sprendimas ir pasiūlymai:", the votes in another order or before their
/// words ("7 už; 0 prieš; 2 susilaikė"), and a number mistyped in the heading ("XV-2132") while the decision has it right (<see cref="Decided"/>).
/// </summary>
internal static partial class ConclusionParser
{
    [GeneratedRegex(@"(?i)\b(?:RESPUBLIKOS\s+SEIMO|SEIMO|RESPUBLIKOS)\s+(?<committee>[\p{L} ,-]{3,120}?\s+(?:komitetas|komiteto|komisija|komisijos))\s+PAGRINDINIO\s+KOMITETO\s+(?<additional>PAPILDOMA\s+)?IŠVADA\b", RegexOptions.CultureInvariant)]
    private static partial Regex Heading();

    [GeneratedRegex(@"(?<!\d)(?<year>\d{4})\s*[-–—]\s*(?<month>\d{2})\s*[-–—]\s*(?<day>\d{2})[\s_]+Nr\.", RegexOptions.CultureInvariant)]
    private static partial Regex DateLine();

    [GeneratedRegex(@"(?i)\bSprendimas\s*:|\b\d\.\d\.?\s+Sprendimas\b|\bKomiteto\s+sprendimas\s+ir\s+pasiūlymai\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex DecisionLabel();

    [GeneratedRegex(
        """
        (?i)\bBalsavimo\s+rezultatai\s*:\s*(?:
            (?:pritart[ai]\s+)?(?<consensus>bendru\s+sutarimu)
          | už\s*[-–—]?\s*(?<for>\d{1,2})\s*[,;]\s*prieš\s*[-–—]?\s*(?<against>\d{1,2})\s*[,;]\s*susilaikė\s*[-–—]?\s*(?<abstain>\d{1,2})
          | už\s*[-–—]?\s*(?<for>\d{1,2})\s*[,;]\s*susilaikė\s*[-–—]?\s*(?<abstain>\d{1,2})\s*[,;]\s*prieš\s*[-–—]?\s*(?<against>\d{1,2})
          | (?<for>\d{1,2})\s+už\s*[,;]\s*(?<against>\d{1,2})\s+prieš\s*[,;]\s*(?<abstain>\d{1,2})\s+susilaikė)
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Result();

    [GeneratedRegex(@"(?i)\b(?<word>pritarti|grąžinti|atmesti)\b", RegexOptions.CultureInvariant)]
    private static partial Regex DecisionWord();

    /// <summary>The heading's project number however its letters are typed; a law's number ("ĮSTATYMO NR. XV-1051") is not one.</summary>
    [GeneratedRegex(@"(?i)\bPROJEKTO\s+(?:NR\.?\s*)?\p{L}{1,6}\s*[-–—]\s*\d{1,5}", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectNumber();

    [GeneratedRegex(@"\d+", RegexOptions.CultureInvariant)]
    private static partial Regex Digits();

    /// <summary>How much text after the heading the date and the bill's number may be in.</summary>
    private const int HeadWindow = 1500;

    public static ConclusionParse Parse(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var text = ConclusionText.Of(ConclusionTables.WithoutProposals(ConclusionText.WithoutScripts(html)));
        if (Heading().Match(text) is not { Success: true } heading)
        {
            return Failed(ReadingProblems.NoHeading);
        }

        var committee = Nominative(heading.Groups["committee"].Value.Trim());
        var afterHeading = heading.Index + heading.Length;
        var head = text[afterHeading..Math.Min(text.Length, afterHeading + HeadWindow)];
        var date = DateLine().Match(head);
        var bill = BillNumbers.First((date.Success ? head[..date.Index] : head).ToUpperInvariant());
        if (!date.Success || !DateOnly.TryParseExact($"{date.Groups["year"].Value}-{date.Groups["month"].Value}-{date.Groups["day"].Value}", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var day))
        {
            return Failed(ReadingProblems.NoDate) with { Committee = committee, BillNumber = bill };
        }

        var additional = heading.Groups["additional"].Success;
        var results = Result().Matches(text, afterHeading);
        if (results.Count == 0)
        {
            return new ConclusionParse(committee, bill, day, null, false, null, null, null, ReadingProblems.NoResult) { Additional = additional };
        }

        // The decision is the last "Sprendimas:" with a vote after it: another table above it may have its own "Pritarti" and votes.
        var label = DecisionLabel().Matches(text, afterHeading).LastOrDefault(m => m.Index < results[^1].Index);
        var result = label is null ? results[0] : results.First(r => r.Index > label.Index);
        var decided = label is null ? "" : text[(label.Index + label.Length)..result.Index];
        bill ??= Decided(head[..date.Index], decided);
        var decision = DecisionWord().Match(decided) is { Success: true } word
            ? word.Groups["word"].Value.ToLowerInvariant() switch
            {
                "pritarti" => CommitteeDecisions.Approve,
                "grąžinti" => CommitteeDecisions.Return,
                _ => CommitteeDecisions.Reject,
            }
            : null;
        if (decision is null)
        {
            return new ConclusionParse(committee, bill, day, null, false, null, null, null, ReadingProblems.NoDecision) { Additional = additional };
        }

        return result.Groups["consensus"].Success
            ? new ConclusionParse(committee, bill, day, decision, true, null, null, null, null)
            : new ConclusionParse(committee, bill, day, decision, false, Number(result, "for"), Number(result, "against"), Number(result, "abstain"), null);
    }

    /// <summary>
    /// The bill of a decision whose heading has its number mistyped ("PROJEKTO NR. XV-2132"): the one bill the decision names with the
    /// heading's digits, whatever others it refers to, before or after; with no digits in the heading, the only bill it names. Null when
    /// that leaves none or several: a person then says which.
    /// </summary>
    private static string? Decided(string head, string decided)
    {
        var named = BillNumbers.All(decided.ToUpperInvariant());
        if (ProjectNumber().Match(head) is { Success: true } typed)
        {
            named = named.Where(n => ProjectDigits(n) == ProjectDigits(typed.Value)).ToList();
        }

        return named.Count == 1 ? named[0] : null;
    }

    private static int ProjectDigits(string number) => int.Parse(Digits().Match(number).Value, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The committee's name as its own: "teisės ir teisėtvarkos komiteto" is "teisės ir teisėtvarkos komitetas".</summary>
    private static string Nominative(string name) =>
        name.EndsWith("komiteto", StringComparison.OrdinalIgnoreCase) ? name[..^1] + "as"
        : name.EndsWith("komisijos", StringComparison.OrdinalIgnoreCase) ? name[..^2] + "a"
        : name;

    private static ConclusionParse Failed(string code) => new(null, null, null, null, false, null, null, null, code);

    private static int Number(Match match, string group) => int.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
}
