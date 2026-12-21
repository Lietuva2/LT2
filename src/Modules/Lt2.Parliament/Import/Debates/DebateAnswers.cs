using System.Globalization;
using System.Text.RegularExpressions;
using Lt2.Parliament.Domain;

namespace Lt2.Parliament.Import.Debates;

/// <summary>How the provider's answer for a debate reads (design 8.29.4).</summary>
internal enum DebateAnswerKind
{
    /// <summary>A block for every speaker, at least one summary written.</summary>
    Valid,

    /// <summary>The one sentence saying the stenogram does not hold the item.</summary>
    NotFound,

    /// <summary>Anything else: nothing is saved.</summary>
    Invalid,
}

/// <summary>One speaker's part of the answer: the motive (<c>DebateMotives</c>, or null) and the summary (may be empty).</summary>
internal sealed record DebateAnswerLine(string? Motive, string Text);

/// <summary>The answer read: its kind and, when valid, one line per speaker in the list's order.</summary>
internal sealed record DebateAnswer(DebateAnswerKind Kind, IReadOnlyList<DebateAnswerLine> Lines)
{
    public static readonly DebateAnswer Invalid = new(DebateAnswerKind.Invalid, []);
}

/// <summary>
/// Design 8.29.4: the provider's answer in the debate prompt's fixed form (<c>debate-summary.prompt.md</c>): for each listed
/// speaker a block "[N]", "Motyvai: už | prieš | nenurodyta", "Santrauka: …". Anything else, a speaker missing or twice, a
/// summary over <see cref="DebateRules.TextMaxLength"/> characters, or no summary at all, is invalid: nothing is cut or
/// guessed. Pure.
/// </summary>
internal static partial class DebateAnswers
{
    public const string NotFoundAnswer = "Stenogramoje šio klausimo nerasta.";

    [GeneratedRegex(@"^\[(?<n>\d{1,3})\]\s*\n\s*Motyvai:\s*(?<motive>už|prieš|nenurodyta)\s*\n\s*Santrauka:[ \t]*(?<text>.*?)\s*(?=\n\s*\[\d{1,3}\]|\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Block();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Space();

    public static DebateAnswer Read(string? answer, int speakers)
    {
        var text = (answer ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        if (text.Trim('„', '“', '"', ' ') == NotFoundAnswer)
        {
            return new DebateAnswer(DebateAnswerKind.NotFound, []);
        }

        var blocks = Block().Matches(text);
        if (speakers < 1 || blocks.Count != speakers || Block().Replace(text, "").Trim().Length > 0)
        {
            return DebateAnswer.Invalid;
        }

        var lines = new DebateAnswerLine?[speakers];
        foreach (Match block in blocks)
        {
            var n = int.Parse(block.Groups["n"].Value, CultureInfo.InvariantCulture);
            if (n < 1 || n > speakers || lines[n - 1] is not null)
            {
                return DebateAnswer.Invalid;
            }

            var summary = Space().Replace(block.Groups["text"].Value, " ").Trim();
            if (summary.Length > DebateRules.TextMaxLength)
            {
                return DebateAnswer.Invalid;
            }

            var motive = block.Groups["motive"].Value switch
            {
                "už" => DebateMotives.For,
                "prieš" => DebateMotives.Against,
                _ => null,
            };
            lines[n - 1] = new DebateAnswerLine(motive, summary);
        }

        return lines.All(l => l!.Text.Length == 0) ? DebateAnswer.Invalid : new DebateAnswer(DebateAnswerKind.Valid, lines.Select(l => l!).ToList());
    }
}
