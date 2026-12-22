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

/// <summary>
/// One speaker's part of the answer: the motive (<c>DebateMotives</c>, or null), the summary (may be empty) and what the
/// speaker was answered, when they were.
/// </summary>
internal sealed record DebateAnswerLine(string? Motive, string Text, DebateAnswerReply? Reply = null);

/// <summary>What a speaker was answered: by the listed speaker at <paramref name="Speaker"/> (from 0), or by <paramref name="Name"/>, whom the list leaves out.</summary>
internal sealed record DebateAnswerReply(int? Speaker, string? Name, string Text)
{
    /// <summary>Who answered, as the summaries keep it (<see cref="DebateRules.SpeakerKey"/>).</summary>
    public string KeyIn(IReadOnlyList<string> speakerKeys) => Speaker is { } i ? speakerKeys[i] : DebateRules.SpeakerKey(null, Name!);
}

/// <summary>The answer read: its kind and, when valid, one line per speaker in the list's order.</summary>
internal sealed record DebateAnswer(DebateAnswerKind Kind, IReadOnlyList<DebateAnswerLine> Lines)
{
    public static readonly DebateAnswer Invalid = new(DebateAnswerKind.Invalid, []);
}

/// <summary>
/// Design 8.29.4: the provider's answer in the debate prompt's fixed form (<c>debate-summary.prompt.md</c>): for each listed
/// speaker a block "[N]", "Motyvai: už | prieš | nenurodyta", "Santrauka: …", "Atsakė: …" (another speaker's number, or the name
/// of someone not listed), "Atsakymas: …"; the last two may be empty or left out. Anything else, a speaker missing or twice, an
/// answer without who gave it, without a summary above it or by the speaker themselves, a text over
/// <see cref="DebateRules.TextMaxLength"/> characters, or no summary at all, is invalid: nothing is cut or guessed. Pure.
/// </summary>
internal static partial class DebateAnswers
{
    public const string NotFoundAnswer = "Stenogramoje šio klausimo nerasta.";

    [GeneratedRegex(@"^\[(?<n>\d{1,3})\]\s*\n\s*Motyvai:\s*(?<motive>už|prieš|nenurodyta)\s*\n\s*Santrauka:[ \t]*(?<text>.*?)\s*(?:\n\s*Atsakė:[ \t]*(?<by>[^\n]*)\n\s*Atsakymas:[ \t]*(?<reply>.*?)\s*)?(?=\n\s*\[\d{1,3}\]|\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Block();

    /// <summary>A listed speaker's number, with or without its brackets.</summary>
    [GeneratedRegex(@"^\[?(?<n>\d{1,3})\]?\.?$", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    /// <summary>A name as the stenogram gives it: letters, and what stands between the parts of a name.</summary>
    [GeneratedRegex(@"^\p{L}[\p{L}\p{M} .’'–-]{2,99}$", RegexOptions.CultureInvariant)]
    private static partial Regex PersonName();

    /// <summary>One of the block's own labels left inside a summary: its lines are out of order.</summary>
    [GeneratedRegex(@"^\s*(?:Motyvai|Santrauka|Atsakė|Atsakymas):", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Label();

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

            var summary = OneLine(block.Groups["text"].Value);
            var reply = Reply(OneLine(block.Groups["by"].Value), OneLine(block.Groups["reply"].Value), n - 1, speakers, out var replyValid);
            if (summary.Length > DebateRules.TextMaxLength || Label().IsMatch(block.Groups["text"].Value) || Label().IsMatch(block.Groups["reply"].Value)
                || !replyValid || (reply is not null && summary.Length == 0))
            {
                return DebateAnswer.Invalid;
            }

            var motive = block.Groups["motive"].Value switch
            {
                "už" => DebateMotives.For,
                "prieš" => DebateMotives.Against,
                _ => null,
            };
            lines[n - 1] = new DebateAnswerLine(motive, summary, reply);
        }

        return lines.All(l => l!.Text.Length == 0) ? DebateAnswer.Invalid : new DebateAnswer(DebateAnswerKind.Valid, lines.Select(l => l!).ToList());
    }

    private static string OneLine(string text) => Space().Replace(text, " ").Trim();

    /// <summary>The answer the speaker at <paramref name="asker"/> was given; null when both lines are empty.</summary>
    private static DebateAnswerReply? Reply(string by, string text, int asker, int speakers, out bool valid)
    {
        valid = by.Length == 0 && text.Length == 0;
        if (by.Length == 0 || text.Length is 0 or > DebateRules.TextMaxLength)
        {
            return null;
        }

        if (Number().Match(by) is { Success: true } number)
        {
            var speaker = int.Parse(number.Groups["n"].Value, CultureInfo.InvariantCulture) - 1;
            valid = speaker >= 0 && speaker < speakers && speaker != asker;
            return valid ? new DebateAnswerReply(speaker, null, text) : null;
        }

        valid = PersonName().IsMatch(by);
        return valid ? new DebateAnswerReply(null, by, text) : null;
    }
}
