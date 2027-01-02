using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Lt2.Appeals.Application;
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

    /// <summary>The most words in one tag.</summary>
    public const int MaxWords = 3;

    /// <summary>Bills in one request.</summary>
    public const int BatchSize = 20;

    /// <summary>Requests in one run, so a run that also reads the notes of its bills stays short; the next comes in minutes.</summary>
    public const int BatchesPerRun = 2;

    /// <summary>The most tags in use the AI is shown, the most used first.</summary>
    public const int MaxShown = 600;

    /// <summary>Tagged bills whose package is read in one run, apart from those being tagged.</summary>
    public const int PackagesPerRun = 20;

    /// <summary>Packages that could not be read, after which a run reads no more: e-seimas may be down.</summary>
    public const int PackageFailures = 3;

    /// <summary>A bill the provider gave no usable answer about is asked again after this, and one whose package could not be read is read again.</summary>
    public static readonly TimeSpan Retry = TimeSpan.FromDays(1);

    private static readonly CultureInfo Lithuanian = CultureInfo.GetCultureInfo("lt-LT");

    /// <summary>Whether the AI may tag the bill now: shown, described, without tags given by anyone, and last tried at least a day ago.</summary>
    public static bool IsDue(string recordStatus, string description, string? givenBy, DateTimeOffset? triedAt, DateTimeOffset now) =>
        RecordRules.IsShown(recordStatus) && description.Length > 0 && givenBy is null && (triedAt is null || triedAt + Retry <= now);

    /// <summary>
    /// A tag as it is kept: lower case, without "#", its words joined by "_" ("Socialinis būstas" is "socialinis_būstas"); null for what
    /// is no tag: nothing left, over <see cref="MaxLength"/> or <see cref="MaxWords"/>, no letter, or a character that is neither a letter nor a digit.
    /// </summary>
    public static string? Normalise(string? text)
    {
        var words = (text ?? "").Trim().TrimStart('#').ToLower(Lithuanian).Normalize(NormalizationForm.FormC)
            .Split([' ', '\t', '\u00a0', '_', '-', '–'], StringSplitOptions.RemoveEmptyEntries);
        var tag = string.Join('_', words);
        return words.Length <= MaxWords && tag.Length is > 1 and <= MaxLength && tag.Any(char.IsLetter) && tag.All(c => c == '_' || char.IsLetterOrDigit(c)) ? tag : null;
    }

    /// <summary>The form two writings of one tag share, as the search folds words: "šeima" and "seima" are one tag.</summary>
    public static string Key(string tag) => SearchText.Fold(tag);

    /// <summary>The one writing of each tag in use, by its key: the one most bills have.</summary>
    public static IReadOnlyDictionary<string, string> Writings(IEnumerable<string> tags) =>
        tags.GroupBy(t => t, StringComparer.Ordinal).Select(g => (Tag: g.Key, Bills: g.Count())).GroupBy(t => Key(t.Tag), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(t => t.Bills).ThenBy(t => t.Tag, StringComparer.Ordinal).First().Tag, StringComparer.Ordinal);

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

    /// <summary>Each tag the bills have, in its one writing, with how many of the open ones have it (design 8.11.9).</summary>
    public static IReadOnlyList<TagFacts> Facts(TaggedBillSet bills)
    {
        var open = bills.Open.SelectMany(b => b.Keyed.Keys).GroupBy(k => k, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return Writings(bills.ByNumber.Values.SelectMany(b => b.Keyed.Values)).Select(t => new TagFacts(t.Key, t.Value, open.GetValueOrDefault(t.Key))).ToList();
    }

    /// <summary>
    /// The tags suggested to who has to do with the <paramref name="own"/> bills (design 8.11.9): those an open bill has, the more of the person's bills have
    /// one and the fewer bills in all, the sooner. When their bills give none, the ones most open bills have.
    /// </summary>
    public static IReadOnlyList<TagFacts> Suggested(IReadOnlyCollection<TaggedBill> own, TaggedBillSet bills, IReadOnlySet<string> except, int take)
    {
        var offered = Facts(bills).Where(t => t.Open > 0 && !except.Contains(t.Key)).ToList();
        var theirs = own.SelectMany(b => b.Keyed.Keys).GroupBy(k => k, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count() * bills.Weights.GetValueOrDefault(g.Key), StringComparer.Ordinal);
        var of = offered.Where(t => theirs.ContainsKey(t.Key)).ToList();
        return (of.Count > 0 ? of.OrderByDescending(t => theirs[t.Key]) : offered.OrderByDescending(t => t.Open))
            .ThenByDescending(t => t.Open).ThenBy(t => t.Key, StringComparer.Ordinal).Take(take).ToList();
    }

    [GeneratedRegex(@"^(\d{1,3})\s*[:.]\s*(\S.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();
}

/// <summary>
/// The words the authors of a bill name for finding it, from its explanatory note: the section the Seimas's rules ask for
/// ("Reikšminiai žodžiai, kurių reikia šiam projektui įtraukti į kompiuterinę paieškos sistemą, įskaitant Europos žodyno „Eurovoc“ terminus, temas
/// bei sritis"). Each author words them their own way, so they help the AI choose a bill's tags and are not shown or kept. The note's authors often sign right
/// under them, with an address or a telephone: only the section's own paragraph is read, and nothing at all when a person may be named in it. Pure.
/// </summary>
internal static partial class AuthorKeywords
{
    /// <summary>The most characters of them the AI is given.</summary>
    public const int MaxLength = 400;

    /// <summary>
    /// The words as written, or null when the note has no such section, it names none ("Nėra"), or who wrote the note cannot be told apart from them. They are
    /// the first paragraph after the heading, and those after it while each ends with a comma or a semicolon.
    /// </summary>
    public static string? Of(string note)
    {
        ArgumentNullException.ThrowIfNull(note);
        var text = Breaks().Replace(White().Replace(note, " "), "\n");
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

        rest = Paragraphs(rest).Trim(' ', '.', ':', ';', ',', '–', '-');
        return rest.Length == 0 || None().IsMatch(rest) || Contact().IsMatch(rest) || Name().IsMatch(rest) ? null
            : rest.Length <= MaxLength ? rest : rest[..MaxLength];
    }

    private static string Paragraphs(string text)
    {
        var taken = new List<string>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            taken.Add(line);
            if (line[^1] is not (',' or ';'))
            {
                break;
            }
        }

        return string.Join(' ', taken);
    }

    [GeneratedRegex(@"[^\S\n]+", RegexOptions.CultureInvariant)]
    private static partial Regex White();

    [GeneratedRegex(@"\s*\n\s*", RegexOptions.CultureInvariant)]
    private static partial Regex Breaks();

    /// <summary>An address, a telephone or a page: what stands beside a name.</summary>
    [GeneratedRegex(@"@|\bwww\.|https?:|\b(?:tel|mob)\.|\bel\.\s*p(?:aš|\.)|\+?\d[\d\s()-]{6,}\d", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Contact();

    /// <summary>
    /// What may be a person's name: two words that begin with capitals one after another ("Aplinkos ministras Vardas Pavardė", "V. Pavardė"), or an initial and
    /// one. "Lietuvos Respublika" and "Europos Sąjunga", which keywords hold, are none.
    /// </summary>
    [GeneratedRegex(@"(?<![\p{L}-])(?<!\b(?:Lietuvos|Europos)\s)(?!(?:Lietuvos|Europos)\s)(?:\p{Lu}\.\s?|\p{Lu}[\p{L}-]+\s)\p{Lu}[\p{L}-]+", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    /// <summary>The section's heading, up to its last words: the thesaurus with its "terminus, temas bei sritis", or "paieškos sistemą" alone.</summary>
    [GeneratedRegex(@"(?:reikšmini(?:ai|us|ų)\s[^.]{0,120}?|žodžiai,?\s[^.]{0,80}?)paieškos\s+sistemą(?:,?\s*įskaitant[^.:]{0,80}?Eurovoc[“”""]?(?:\s*terminus)?(?:,?\s*temas)?(?:\s*(?:bei|ir)\s*sritis)?)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Heading();

    /// <summary>What stands between the heading and the words: punctuation, "yra", and the section's own "Reikšminiai … žodžiai:".</summary>
    [GeneratedRegex(@"^[\s.:,–-]*(?:yra\b[\s:–-]*)?(?:reikšminiai\s[^:]{0,60}?žodžiai\s*[:–-]\s*)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Lead();

    /// <summary>Where the next section or the signature begins.</summary>
    [GeneratedRegex(@"(?:^|\s)\d{1,2}\s?[.)]|\b(?:Pa)?reng(?:ė|ėj\w*|usi|ęs)\b|\bKit[ai],?\s+iniciatori|\bKiti\s+reikaling|\bTeikia\b|\bSeimo\s+nar(?:ys|iai|ė|ės|ių\s+grup\w*)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Next();

    [GeneratedRegex(@"^(?:nėra|nenurodoma|nereikia)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex None();
}
