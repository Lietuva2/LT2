using System.Globalization;
using System.Text.RegularExpressions;

namespace Lt2.Appeals.Domain;

/// <summary>What the AI said of one bill (design 8.13.4): whether many are likely to care about it, and why when so.</summary>
internal sealed record InterestVerdict(bool Marked, string? Reason);

/// <summary>
/// Design 8.13.4 as pure functions: which bills the AI judges, how many a request, when one is tried again, and the reading of
/// its answer (<c>Ai/broad-interest.prompt.md</c>).
/// </summary>
internal static partial class BroadInterestRules
{
    /// <summary>Bills in one request.</summary>
    public const int BatchSize = 20;

    /// <summary>The longest reason taken from the AI; the prompt asks for 150 characters.</summary>
    public const int ReasonMaxLength = 200;

    /// <summary>A bill the provider gave no usable answer about is asked again after this.</summary>
    public static readonly TimeSpan Retry = TimeSpan.FromDays(1);

    /// <summary>
    /// Whether the AI may judge the bill now: its record is shown (open or closed) and has a description, nobody (the AI or a
    /// moderator) has judged it, and the last try was at least a day ago.
    /// </summary>
    public static bool IsDue(string recordStatus, string description, bool? judged, DateTimeOffset? triedAt, DateTimeOffset now) =>
        RecordRules.IsShown(recordStatus) && description.Length > 0 && judged is null && (triedAt is null || triedAt + Retry <= now);

    /// <summary>
    /// A moderator's mark or its removal (design 8.13.4) needs a shown record with a description, beside which the mark stands,
    /// and must change something. Null when allowed, else the error.
    /// </summary>
    public static string? CheckSet(string recordStatus, string description, bool marked, bool? now) =>
        !RecordRules.IsShown(recordStatus) || description.Length == 0 || marked == (now == true) ? "moderation.wrong-state" : null;

    /// <summary>
    /// The verdicts in an answer about <paramref name="bills"/> bills, by index from 0. A bill the answer leaves out, names
    /// twice, or marks without a reason of the allowed length has none: it is asked again another day, never guessed.
    /// </summary>
    public static IReadOnlyDictionary<int, InterestVerdict> Read(string? answer, int bills)
    {
        var verdicts = new Dictionary<int, InterestVerdict>();
        var seen = new HashSet<int>();
        var twice = new HashSet<int>();
        foreach (var line in (answer ?? "").Split('\n'))
        {
            var match = Line().Match(line.Trim());
            if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1 || number > bills)
            {
                continue;
            }

            if (!seen.Add(number))
            {
                twice.Add(number);
                continue;
            }

            var marked = match.Groups[2].Value.Equals("yes", StringComparison.OrdinalIgnoreCase);
            var reason = match.Groups[3].Value.Trim();
            if (!marked)
            {
                verdicts[number - 1] = new InterestVerdict(false, null);
            }
            else if (reason.Length is > 0 and <= ReasonMaxLength)
            {
                verdicts[number - 1] = new InterestVerdict(true, reason);
            }
        }

        foreach (var number in twice)
        {
            verdicts.Remove(number - 1);
        }

        return verdicts;
    }

    [GeneratedRegex(@"^(\d{1,3})\s*[:.]\s*(yes|no)\b\s*(?:[–—:-]\s*(.*))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Line();
}
