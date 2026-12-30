using System.Globalization;
using System.Text.RegularExpressions;
using Lt2.Parliament.Import.BillTexts;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.Import.Debates;

/// <summary>One item's part of a stenogram: the time heading ("14.37"), the title line after it, and its whole text.</summary>
internal sealed record StenogramPart(string At, string Title, string Text)
{
    /// <summary>The heading's time of day in Vilnius, or null when it is none ("25.10").</summary>
    public TimeOnly? Time => TimeOnly.TryParseExact(At, "H.mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
}

/// <summary>
/// Design 8.29.4, "Summaries from the stenogram": a sitting's stenogram as e-seimas gives its text, split into the agenda
/// items' parts the way the skill <c>seimas-debate-summaries</c> reads it. Each part starts at a time heading on its own line
/// ("14.37 val."), followed by the item's title with its number and stage in brackets ("… projektas Nr. XVP-2132(2)
/// ( svarstymas )", "(priėmimo tęsinys)"), and runs to the next heading. Pure.
/// </summary>
internal static partial class StenogramParts
{
    /// <summary>Fewer words than this in the whole part ("Persigalvojau.", "Atsisakau, ačiū.") give up the floor: that is no speech.</summary>
    public const int SpeechMinWords = 3;

    /// <summary>The lines a part starts with, before anything is said: the time and the title.</summary>
    private const int TitleLines = 2;

    /// <summary>A part longer than this is not sent (a whole sitting is about 220 000 characters).</summary>
    public const int MaxLength = 120_000;

    [GeneratedRegex(@"(?i)/legalAct/lt/TAK/(?<id>[0-9a-f]{32})(?:[/?#]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex StenogramAddress();

    [GeneratedRegex(@"^(?<at>\d{1,2}\.\d{2})\s*val\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Heading();

    [GeneratedRegex(@"\(\s*(?<words>[\p{L} ,]{4,60}?)\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex Brackets();

    /// <summary>
    /// Who speaks from this line on: "A. BUSILA ( LSDPF ). …", "J. OLEKAS. …", or the chair, with a name when they change
    /// ("PIRMININKAS (D. GRIŠKEVIČIUS, DFVL). …"). The document's formatting leaves spaces inside a name: "K . MASIULIS",
    /// "K. SPŪDY S.", "P IRMININKĖ .".
    /// </summary>
    [GeneratedRegex(@"^(?<who>(?:(?:\p{Lu} ?\. ?){1,2}\p{Lu}[\p{Lu}\p{M}'’ –-]+|P ?I ?R ?M ?I ?N ?I ?N ?K[\p{Lu} ]+)\s*(?:\([^)]*\))?)\s*\.", RegexOptions.CultureInvariant)]
    private static partial Regex SpeakerLabel();

    /// <summary>The id of the stenogram's e-seimas document in its address (<c>…/portal/legalAct/lt/TAK/{id}</c>), or null.</summary>
    public static string? DocumentId(string? address) =>
        address is not null && StenogramAddress().Match(address) is { Success: true } m ? m.Groups["id"].Value.ToLowerInvariant() : null;

    /// <summary>
    /// The parts of the document e-seimas gave, or null when it is not a whole stenogram: empty, a page of something else, cut off
    /// before the end of its HTML, or ending with an item's heading or title and nothing said under it. What such a document does
    /// not hold may stand in the whole one.
    /// </summary>
    public static IReadOnlyList<StenogramPart>? Read(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var text = BillTextPages.PlainText(html);
        var lines = text.Split('\n');
        var last = Array.FindLastIndex(lines, line => Heading().IsMatch(line));
        var whole = html.Contains("</html>", StringComparison.OrdinalIgnoreCase)
            && (last < 0 ? text.Contains("STENOGRAMA", StringComparison.Ordinal) : lines.Length - last > TitleLines);
        return whole ? Split(text) : null;
    }

    /// <summary>
    /// The parts of a stenogram's plain text (one paragraph a line); what comes before the first heading is left out, and so is an
    /// item with nothing after its title.
    /// </summary>
    public static IReadOnlyList<StenogramPart> Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var parts = new List<StenogramPart>();
        string? at = null;
        var lines = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            if (Heading().Match(line.Trim()) is { Success: true } heading)
            {
                Close();
                at = heading.Groups["at"].Value;
                lines.Clear();
            }

            if (at is not null && line.Trim().Length > 0)
            {
                lines.Add(line.Trim());
            }
        }

        Close();
        return parts;

        void Close()
        {
            if (at is not null && lines.Count > TitleLines)
            {
                parts.Add(new StenogramPart(at, lines[1], string.Join('\n', lines)));
            }
        }
    }

    /// <summary>
    /// The stages a part's title names in its brackets (<c>BillStages</c>): "pateikimas", "svarstymas", "priėmimas" and their
    /// forms ("priėmimo tęsinys"), several for "( pateikimas, svarstymas ir priėmimas )"; empty when it names none.
    /// </summary>
    public static IReadOnlyList<string> StagesOf(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        foreach (var words in Brackets().Matches(title).Select(m => m.Groups["words"].Value.ToLowerInvariant()).Reverse())
        {
            var stages = new List<string>();
            if (words.Contains("pateikim", StringComparison.Ordinal))
            {
                stages.Add(BillStages.Presentation);
            }

            if (words.Contains("svarstym", StringComparison.Ordinal))
            {
                stages.Add(BillStages.Consideration);
            }

            if (words.Contains("priėmim", StringComparison.Ordinal))
            {
                stages.Add(BillStages.Adoption);
            }

            if (stages.Count > 0)
            {
                return stages;
            }
        }

        return [];
    }

    /// <summary>
    /// The text of a bill's item at a stage: every part whose title names the bill's number and, when the stage is known,
    /// that stage (a title naming no stage counts only when no title names it), joined in order; null when none does.
    /// </summary>
    public static string? Find(IReadOnlyList<StenogramPart> parts, string billNumber, string? stage)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var named = parts.Where(p => BillNumbers.All(p.Title).Contains(billNumber, StringComparer.Ordinal)).ToList();
        if (stage is not null)
        {
            var staged = named.Where(p => StagesOf(p.Title).Contains(stage)).ToList();
            named = staged.Count > 0 ? staged : named.Where(p => StagesOf(p.Title).Count == 0).ToList();
        }

        return named.Count == 0 ? null : string.Join("\n\n", named.Select(p => p.Text));
    }

    /// <summary>
    /// The part of an item without a bill number (a week's agenda approved, a minister's answers), by the time its first speech
    /// began: the last one whose heading is not later. The time alone may point at another item's part, so it counts only when its
    /// title names no bill and someone listed speaks in it (<see cref="AnyoneSpoke"/>); null otherwise, and when two parts of
    /// that minute are such, since nothing then says which of them is the item's.
    /// </summary>
    /// <param name="parts">The parts of all the day's stenograms: with one missing, an earlier item's part would be the last.</param>
    /// <param name="firstSpeech">When the first speech began, Vilnius time.</param>
    /// <param name="names">Who is listed as having spoken.</param>
    public static StenogramPart? RunningAt(IEnumerable<StenogramPart> parts, TimeOnly firstSpeech, IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var running = parts.Where(p => p.Time <= firstSpeech).GroupBy(p => p.Time).MaxBy(g => g.Key);
        return running?.Where(p => BillNumbers.All(p.Title).Count == 0 && AnyoneSpoke(p.Text, names)).Take(2).ToList() is [var only] ? only : null;
    }

    /// <summary>
    /// Whether any of these people speaks in an item's text (<see cref="Find"/>): at least <see cref="SpeechMinWords"/> words
    /// under their surname. The open data also lists those who had put their names down and were absent or gave up the floor.
    /// Loose on purpose, so nobody's speech is hidden: any part of a double surname will do, whatever the first name.
    /// </summary>
    /// <param name="names">First names, then the surname, as the open data gives them ("Agnė Jakavičiutė-Miliauskienė").</param>
    public static bool AnyoneSpoke(string text, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(names);
        var words = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        string? who = null;
        foreach (var line in text.Split('\n'))
        {
            var said = line;
            if (Heading().IsMatch(line))
            {
                who = null;
            }
            else if (SpeakerLabel().Match(line) is { Success: true } label)
            {
                who = string.Concat(label.Groups["who"].Value.Where(c => !char.IsWhiteSpace(c)));
                said = line[label.Length..];
            }

            if (who is not null)
            {
                words[who] = words.GetValueOrDefault(who) + said.Split(' ').Count(w => w.Any(char.IsLetter));
            }
        }

        return names
            .Select(name => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Split('-', StringSplitOptions.RemoveEmptyEntries) ?? [])
            .Any(surname => words.Where(w => surname.Any(s => w.Key.Contains(s, StringComparison.OrdinalIgnoreCase))).Sum(w => w.Value) >= SpeechMinWords);
    }
}
