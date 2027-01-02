using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Lt2.SharedKernel;

namespace Lt2.Appeals.Domain;

/// <summary>Who gave a bill its tags (<see cref="BillRecord.TagsBy"/>). A moderator's choice is never written over by the AI.</summary>
internal static class TagGivers
{
    public const string Ai = "ai";
    public const string Moderator = "moderator";
}

/// <summary>
/// Design 8.13.5 as pure functions: what a tag may be, which bills the AI tags, and the reading of its answer
/// (<c>Ai/bill-tags.prompt.md</c>). Tags are free: there is no list of allowed ones.
/// </summary>
internal static partial class TagRules
{
    /// <summary>The most tags one bill has.</summary>
    public const int MaxPerBill = 5;

    /// <summary>The longest tag.</summary>
    public const int MaxLength = 40;

    /// <summary>Bills in one request.</summary>
    public const int BatchSize = 20;

    /// <summary>Requests in one run, so a run that also reads the notes of its bills stays short; the next comes in minutes.</summary>
    public const int BatchesPerRun = 2;

    /// <summary>The most tags in use the AI is shown, the most used first.</summary>
    public const int MaxShown = 600;

    /// <summary>A bill the provider gave no usable answer about is asked again after this.</summary>
    public static readonly TimeSpan Retry = TimeSpan.FromDays(1);

    private static readonly CultureInfo Lithuanian = CultureInfo.GetCultureInfo("lt-LT");

    /// <summary>Whether the AI may tag the bill now: shown, described, without tags given by anyone, and last tried at least a day ago.</summary>
    public static bool IsDue(string recordStatus, string description, string? givenBy, DateTimeOffset? triedAt, DateTimeOffset now) =>
        RecordRules.IsShown(recordStatus) && description.Length > 0 && givenBy is null && (triedAt is null || triedAt + Retry <= now);

    /// <summary>
    /// A tag as it is kept: lower case, without "#", its words joined by "_" ("Socialinis būstas" is "socialinis_būstas"); null for what
    /// is no tag: nothing left, over <see cref="MaxLength"/>, no letter, or a character that is neither a letter nor a digit.
    /// </summary>
    public static string? Normalise(string? text)
    {
        var words = (text ?? "").Trim().TrimStart('#').ToLower(Lithuanian).Normalize(NormalizationForm.FormC)
            .Split([' ', '\t', '\u00a0', '_', '-', '–'], StringSplitOptions.RemoveEmptyEntries);
        var tag = string.Join('_', words);
        return tag.Length is > 1 and <= MaxLength && tag.Any(char.IsLetter) && tag.All(c => c == '_' || char.IsLetterOrDigit(c)) ? tag : null;
    }

    /// <summary>The form two writings of one tag share, as the search folds words: "šeima" and "seima" are one tag.</summary>
    public static string Key(string tag) => SearchText.Fold(tag);

    /// <summary>A moderator's tags of one bill, as typed with commas between them: in order, each once; null when one of them is no tag or there are too many.</summary>
    public static IReadOnlyList<string>? Typed(string? text)
    {
        var typed = (text ?? "").Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Normalise).ToList();
        var tags = typed.OfType<string>().DistinctBy(Key).ToList();
        return typed.Contains(null) || tags.Count > MaxPerBill ? null : tags;
    }

    /// <summary>
    /// The tags in an answer about <paramref name="bills"/> bills, by index from 0. What is no tag is left out; a bill the answer leaves
    /// out, names twice, or gives no tag has none: it is asked again another day.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<string>> Read(string? answer, int bills)
    {
        var lines = (answer ?? "").Split('\n')
            .Select(l => Line().Match(l.Trim()))
            .Where(m => m.Success)
            .Select(m => (Number: int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), Tags: m.Groups[2].Value))
            .Where(l => l.Number >= 1 && l.Number <= bills);
        return lines.GroupBy(l => l.Number).Where(g => g.Count() == 1)
            .Select(g => (g.Key, Tags: g.Single().Tags.Split(',').Select(Normalise).OfType<string>().DistinctBy(Key).Take(MaxPerBill).ToList()))
            .Where(b => b.Tags.Count > 0)
            .ToDictionary(b => b.Key - 1, b => (IReadOnlyList<string>)b.Tags);
    }

    /// <summary>
    /// Tags as they stand after the moderators' renames and with the writing in use: a renamed one is its new name, a removed one (null) is gone,
    /// and one written otherwise than a tag in use ("seima" beside "šeima") is that tag.
    /// </summary>
    public static IReadOnlyList<string> Settled(
        IEnumerable<string> tags, IReadOnlyDictionary<string, string?> renamed, IReadOnlyDictionary<string, string> inUse) =>
        tags.Select(t => renamed.TryGetValue(Key(t), out var to) ? to : t).OfType<string>()
            .Select(t => inUse.GetValueOrDefault(Key(t), t))
            .DistinctBy(Key).Take(MaxPerBill).ToList();

    [GeneratedRegex(@"^(\d{1,3})\s*[:.]\s*(\S.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();
}

/// <summary>
/// The words the authors of a bill name for finding it, from its explanatory note: the section the Seimas's rules ask for
/// ("Reikšminiai žodžiai, kurių reikia šiam projektui įtraukti į kompiuterinę paieškos sistemą, įskaitant Europos žodyno „Eurovoc“ terminus, temas
/// bei sritis"). Each author words them their own way, so they help the AI choose a bill's tags and are not shown or kept. Pure.
/// </summary>
internal static partial class AuthorKeywords
{
    /// <summary>The most characters of them the AI is given.</summary>
    public const int MaxLength = 400;

    /// <summary>The words as written, or null when the note has no such section or it names none ("Nėra").</summary>
    public static string? Of(string note)
    {
        ArgumentNullException.ThrowIfNull(note);
        var text = White().Replace(note, " ");
        if (Heading().Match(text) is not { Success: true } heading)
        {
            return null;
        }

        var rest = text[(heading.Index + heading.Length)..];
        rest = Lead().Replace(rest, "");
        if (Next().Match(rest) is { Success: true } next)
        {
            rest = rest[..next.Index];
        }

        rest = rest.Trim(' ', '.', ':', ';', ',', '–', '-');
        return rest.Length == 0 || None().IsMatch(rest) ? null : rest.Length <= MaxLength ? rest : rest[..MaxLength];
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex White();

    /// <summary>The section's heading, up to its last words: the thesaurus with its "terminus, temas bei sritis", or "paieškos sistemą" alone.</summary>
    [GeneratedRegex(@"(?:reikšmini(?:ai|us|ų)\s[^.]{0,120}?|žodžiai,?\s[^.]{0,80}?)paieškos\s+sistemą(?:,?\s*įskaitant[^.:]{0,80}?Eurovoc[“”""]?(?:\s*terminus)?(?:,?\s*temas)?(?:\s*(?:bei|ir)\s*sritis)?)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Heading();

    /// <summary>What stands between the heading and the words: punctuation, "yra", and the section's own "Reikšminiai … žodžiai:".</summary>
    [GeneratedRegex(@"^[\s.:,–-]*(?:yra\b[\s:–-]*)?(?:reikšminiai\s[^:]{0,60}?žodžiai\s*[:–-]\s*)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Lead();

    /// <summary>Where the next section or the signature begins.</summary>
    [GeneratedRegex(@"(?:^|\s)\d{1,2}\s?[.)]|\bKit[ai],?\s+iniciatori|\bKiti\s+reikaling|\bTeikia\b|\bSeimo\s+nar(?:ys|iai|ė)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Next();

    [GeneratedRegex(@"^(?:nėra|nenurodoma|nereikia)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex None();
}
