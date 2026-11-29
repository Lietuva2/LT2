// One count (owner, 2026-11-17) for the Appeals module, where pre-screening decides, and the browser's writing form, which
// asks before publishing.
using System.Text.RegularExpressions;

namespace Lt2.Vocabulary;

/// <summary>
/// A too short argument (owner, 2026-11-17): fewer words than the setting <c>Appeals:MinReasonWords</c> (3; 0 = off). A word is a
/// run of letters or digits, so punctuation, emoji and spaces count for nothing. Arguments only: a short comment is normal.
/// </summary>
public static partial class ReasonWords
{
    /// <summary>How many words the text has: runs of letters or digits.</summary>
    public static int Count(string? text) => string.IsNullOrEmpty(text) ? 0 : Word().Count(text);

    /// <summary>Too short: the setting is on (above 0) and the text has fewer words than it.</summary>
    public static bool TooShort(string? text, int minWords) => minWords > 0 && Count(text) < minWords;

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();
}
