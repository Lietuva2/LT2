using System.Text;
using System.Text.RegularExpressions;
using Lt2.SharedKernel;

namespace Lt2.Appeals.Domain;

/// <summary>What the provider said of a description (design 8.13.3).</summary>
internal enum CheckVerdict
{
    /// <summary>Not in the fixed form, or a change that cannot be made exactly: nothing of it is used.</summary>
    Invalid,
    Accurate,
    Unsure,
    Changes,
}

/// <summary>One wrong place: in the readable title or the description, the words there now, what the official text makes of them (empty: nothing) and why.</summary>
internal sealed record CheckChange(bool InTitle, string Old, string New, string Why);

/// <summary>
/// The reading of a check's answer. With <see cref="CheckVerdict.Changes"/>: the places, and the title and the description
/// with exactly those places changed.
/// </summary>
internal sealed record CheckAnswer(CheckVerdict Verdict, IReadOnlyList<CheckChange> Changes, string? Title, string Description)
{
    public static CheckAnswer Of(CheckVerdict verdict) => new(verdict, [], null, "");
}

/// <summary>
/// Design 8.13.3 as pure functions: reads what <c>Ai/description-check.prompt.md</c> asks for and changes a description only at
/// the places it names. Each old text must be found exactly once and no two may overlap; the result keeps the description's
/// and the title's limits. The verdict stands first and nothing but the changes follows it. Anything else is invalid, never
/// half applied.
/// </summary>
internal static partial class DescriptionCheckAnswers
{
    /// <summary>The longest reason kept for one change; the prompt asks for 150.</summary>
    public const int WhyMaxLength = 200;

    public static CheckAnswer Read(string? answer, string? title, string description)
    {
        var whole = (answer ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        var form = Form().Match(whole);
        if (!form.Success)
        {
            return CheckAnswer.Of(CheckVerdict.Invalid);
        }

        // Words beside the changes, one cut off, or a second verdict: the answer does not say one thing.
        var after = form.Groups["changes"].Value;
        var blocks = Change().Matches(after);
        if (!string.IsNullOrWhiteSpace(Change().Replace(after, "")))
        {
            return CheckAnswer.Of(CheckVerdict.Invalid);
        }

        switch (form.Groups["verdict"].Value.ToLowerInvariant())
        {
            case "accurate" when blocks.Count == 0:
                return CheckAnswer.Of(CheckVerdict.Accurate);
            case "unsure" when blocks.Count == 0:
                return CheckAnswer.Of(CheckVerdict.Unsure);
            case "changes" when blocks.Count > 0 && blocks.Count == ChangeStart().Count(after):
                break;
            default:
                return CheckAnswer.Of(CheckVerdict.Invalid);
        }

        var changes = blocks.Select(b => new CheckChange(
            b.Groups["where"].Value.Equals("title", StringComparison.OrdinalIgnoreCase),
            b.Groups["old"].Value.Trim('\n'),
            b.Groups["new"].Value.Trim('\n'),
            Short(b.Groups["why"].Value))).ToList();
        if (changes.Any(c => c.Why.Length == 0 || c.Old == c.New)
            || Apply(title ?? "", changes.Where(c => c.InTitle)) is not { } newTitle
            || Apply(description, changes.Where(c => !c.InTitle)) is not { } newDescription)
        {
            return CheckAnswer.Of(CheckVerdict.Invalid);
        }

        var titled = AppealRules.NormalisePlainTitle(newTitle);
        var text = AppealRules.NormaliseText(newDescription);
        var unchanged = text == description && titled == AppealRules.NormalisePlainTitle(title);
        return unchanged
            || (titled is null && AppealRules.NormalisePlainTitle(title) is not null)
            || AppealRules.CheckPlainTitle(titled) is not null
            || AppealRules.CheckDescription(text) is not null
                ? CheckAnswer.Of(CheckVerdict.Invalid)
                : new CheckAnswer(CheckVerdict.Changes, changes, titled, text);
    }

    /// <summary><paramref name="text"/> with each old text replaced, or null when one is not there exactly once or two overlap.</summary>
    private static string? Apply(string text, IEnumerable<CheckChange> changes)
    {
        var places = new List<(int Start, int End, string New)>();
        var searched = Spaced(text);
        foreach (var change in changes)
        {
            var old = Spaced(change.Old);
            var at = string.IsNullOrWhiteSpace(old) ? -1 : searched.IndexOf(old, StringComparison.Ordinal);
            if (at < 0 || searched.IndexOf(old, at + 1, StringComparison.Ordinal) >= 0)
            {
                return null;
            }

            // A whole line removed takes its line break with it.
            var end = at + change.Old.Length;
            if (change.New.Length == 0 && (at == 0 || text[at - 1] == '\n') && end < text.Length && text[end] == '\n')
            {
                end++;
            }

            places.Add((at, end, change.New));
        }

        var made = new StringBuilder();
        var from = 0;
        foreach (var (start, end, replacement) in places.OrderBy(p => p.Start))
        {
            if (start < from)
            {
                return null;
            }

            made.Append(text, from, start - from).Append(replacement);
            from = end;
        }

        return made.Append(text, from, text.Length - from).ToString();
    }

    /// <summary>A no-break space reads as a space, so a place copied without it is still found; the length stays.</summary>
    private static string Spaced(string text) => text.Replace('\u00a0', ' ');

    private static string Short(string why)
    {
        var line = string.Join(' ', why.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= WhyMaxLength ? line : line[..(WhyMaxLength - 1)].TrimEnd() + "…";
    }

    [GeneratedRegex(@"^<verdict>\s*(?<verdict>\w+)\s*</verdict>(?<changes>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Form();

    [GeneratedRegex(@"<change>\s*<where>\s*(?<where>title|description)\s*</where>\s*<old>(?<old>.*?)</old>\s*<new>(?<new>.*?)</new>\s*<why>(?<why>.*?)</why>\s*</change>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Change();

    [GeneratedRegex("<change>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChangeStart();
}

/// <summary>
/// The Lithuanian texts a check leaves (design 8.13.3): the public statement in the description's history, and the findings
/// moderators read. They are stored, like the statements people and the summary job write, so they are made here once and not
/// from resources when shown.
/// </summary>
internal static class DescriptionCheckTexts
{
    /// <summary>The findings' length at which the rest are only said to exist.</summary>
    public const int FindingsMaxLength = 4000;

    private const string More = "- ir kitos vietos";

    /// <summary>"Palygintas tekstas: Įstatymas Nr. XV-1313 (TAR, 2026-12-11)." or "… projektas XVP-2135(2) (e. Seimas, 2026-12-10).".</summary>
    private static string Compared(string? actKind, NewestBillText text) =>
        "Palygintas tekstas: "
        + (actKind is null ? "projektas " + text.Number : $"{(actKind.Length == 0 ? "teisės aktas" : actKind)} Nr. {text.Number}")
        + $" ({(actKind is null ? "e. Seimas" : "TAR")}{(text.Day is { } day ? ", " + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : "")}).";

    /// <param name="actKind">The act's kind for a published act ("Įstatymas"); null for a bill's text.</param>
    /// <param name="text">The text compared.</param>
    public static string Accurate(string? actKind, NewestBillText text) =>
        "Aprašymą automatiškai palygino DI; žmogus palyginimo neperžiūrėjo.\n" + Compared(actKind, text) + "\nNetikslumų nerasta.";

    public static string Corrected(string? actKind, NewestBillText text, IReadOnlyList<CheckChange> changes)
    {
        var head = "Aprašymą automatiškai palygino ir pataisė DI; žmogus pataisymų neperžiūrėjo.\n" + Compared(actKind, text) + "\nPakeista:";
        return Listed(head, changes.Select(c => c.Why).Distinct(StringComparer.Ordinal).ToList(), StatementRules.MaxLength);
    }

    /// <summary>Each wrong place as a moderator reads it: what stands there, what the official text makes of it, and why.</summary>
    public static string Findings(IReadOnlyList<CheckChange> changes) =>
        Listed("", changes.Select(c =>
            (c.InTitle ? "trumpas pavadinimas: " : "")
            + (c.New.Length == 0 ? $"„{Line(c.Old)}“ nebetinka" : $"„{Line(c.Old)}“ → „{Line(c.New)}“")
            + ": " + c.Why).ToList(), FindingsMaxLength);

    /// <summary>A quoted place on one line, so it stays one item of the list.</summary>
    private static string Line(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// The items as a list under the head, whole ones only: those past the limit are only said to exist. One item is no list
    /// (a single dash is not shown as one, design 8.2): it follows the head on its line.
    /// </summary>
    private static string Listed(string head, List<string> items, int maxLength)
    {
        if (items.Count == 1)
        {
            var one = head.Length == 0 ? items[0] : head + " " + items[0];
            return one.Length <= maxLength ? one : one[..(maxLength - 1)].TrimEnd() + "…";
        }

        var made = new StringBuilder(head);
        foreach (var item in items)
        {
            if (made.Length + 1 + 2 + item.Length + 1 + More.Length > maxLength)
            {
                return made.Append(made.Length == 0 ? "" : "\n").Append(More).ToString();
            }

            made.Append(made.Length == 0 ? "- " : "\n- ").Append(item);
        }

        return made.ToString();
    }
}
