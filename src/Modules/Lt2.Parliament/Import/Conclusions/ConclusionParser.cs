using System.Net;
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
}

/// <summary>
/// Design 8.32.3, "Reading the conclusions": a main committee's conclusion as e-seimas gives its text
/// (<c>rs/legalact/TAK/{id}/</c>), read as the browser skill <c>seimas-committee-agenda</c> reads it. The heading names the
/// committee ("LIETUVOS RESPUBLIKOS SEIMO aplinkos apsaugos komitetas PAGRINDINIO KOMITETO IŠVADA DĖL … PROJEKTO NR.
/// XVP-1810"), then the date ("2026-11-11 Nr. 107-P-50"); "Sprendimas:" holds the decision ("pritarti" in any wording,
/// "grąžinti iniciatoriams tobulinti", "atmesti": the first of the three words) and "Balsavimo rezultatai:" the vote
/// ("už – 7, prieš – 0, susilaikė – 0", or "bendru sutarimu", at times after "pritarta"). The number may be in small letters.
/// </summary>
internal static partial class ConclusionParser
{
    [GeneratedRegex(@"(?is)<(script|style)\b.*?</\1>", RegexOptions.CultureInvariant)]
    private static partial Regex ScriptOrStyle();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Space();

    [GeneratedRegex(@"(?i)\bSEIMO\s+(?<committee>[\p{L} ,-]{3,120}?\s+(komitetas|komisija))\s+PAGRINDINIO\s+KOMITETO\s+(PAPILDOMA\s+)?IŠVADA\b", RegexOptions.CultureInvariant)]
    private static partial Regex Heading();

    [GeneratedRegex(@"(?<date>\d{4}-\d{2}-\d{2})\s+Nr\.", RegexOptions.CultureInvariant)]
    private static partial Regex DateLine();

    [GeneratedRegex(@"(?i)\bSprendimas\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex DecisionLabel();

    [GeneratedRegex(@"(?i)\bBalsavimo\s+rezultatai\s*:\s*(?:(?:pritarta\s+)?(?<consensus>bendru\s+sutarimu)|už\s*[-–—]\s*(?<for>\d{1,2})\s*[,;]\s*prieš\s*[-–—]\s*(?<against>\d{1,2})\s*[,;]\s*susilaikė\s*[-–—]\s*(?<abstain>\d{1,2}))", RegexOptions.CultureInvariant)]
    private static partial Regex Result();

    [GeneratedRegex(@"(?i)\b(?<word>pritarti|grąžinti|atmesti)\b", RegexOptions.CultureInvariant)]
    private static partial Regex DecisionWord();

    /// <summary>How much text after the heading the date and the bill's number may be in.</summary>
    private const int HeadWindow = 1500;

    public static ConclusionParse Parse(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var text = Space().Replace(WebUtility.HtmlDecode(Tag().Replace(ScriptOrStyle().Replace(html, " "), " ")), " ").Trim();
        if (Heading().Match(text) is not { Success: true } heading)
        {
            return Failed(ReadingProblems.NoHeading);
        }

        var committee = heading.Groups["committee"].Value.Trim();
        var afterHeading = heading.Index + heading.Length;
        var head = text[afterHeading..Math.Min(text.Length, afterHeading + HeadWindow)];
        var date = DateLine().Match(head);
        var bill = BillNumbers.First((date.Success ? head[..date.Index] : head).ToUpperInvariant());
        if (!date.Success || !DateOnly.TryParseExact(date.Groups["date"].Value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var day))
        {
            return Failed(ReadingProblems.NoDate) with { Committee = committee, BillNumber = bill };
        }

        var result = Result().Match(text, afterHeading);
        if (!result.Success)
        {
            return new ConclusionParse(committee, bill, day, null, false, null, null, null, ReadingProblems.NoResult);
        }

        // The decision is the last "Sprendimas:" before the vote: the proposals' table above it has its own "Pritarti".
        var label = DecisionLabel().Matches(text[..result.Index]).LastOrDefault(m => m.Index > afterHeading);
        var decision = label is null ? null : DecisionWord().Match(text[(label.Index + label.Length)..result.Index]) is { Success: true } word
            ? word.Groups["word"].Value.ToLowerInvariant() switch
            {
                "pritarti" => CommitteeDecisions.Approve,
                "grąžinti" => CommitteeDecisions.Return,
                _ => CommitteeDecisions.Reject,
            }
            : null;
        if (decision is null)
        {
            return new ConclusionParse(committee, bill, day, null, false, null, null, null, ReadingProblems.NoDecision);
        }

        return result.Groups["consensus"].Success
            ? new ConclusionParse(committee, bill, day, decision, true, null, null, null, null)
            : new ConclusionParse(committee, bill, day, decision, false, Number(result, "for"), Number(result, "against"), Number(result, "abstain"), null);
    }

    private static ConclusionParse Failed(string code) => new(null, null, null, null, false, null, null, null, code);

    private static int Number(Match match, string group) => int.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
}
