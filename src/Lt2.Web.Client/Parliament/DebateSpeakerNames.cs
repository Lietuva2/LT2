using Lt2.Vocabulary;

namespace Lt2.Web.Client.Parliament;

/// <summary>One speaker of the form "Kalbų santraukos": what stands beside the name, and the text that names only them in "Kas atsakė".</summary>
public sealed record DebateSpeakerName(string Key, string Name, string? Detail, string Label);

/// <summary>
/// Design 8.29.4: who answered, between the form's text and the speaker's key. Two speakers can have the same name (the open
/// data lists an MP by number in one speech and by name only in another), so a repeated name is told apart by what stands
/// beside it.
/// </summary>
public static class DebateSpeakerNames
{
    /// <summary>
    /// The speakers with a label each, all different: the name, and for a repeated name the faction or post in brackets, or
    /// <paramref name="numbered"/> (their number in the list) where that is missing or the same too.
    /// </summary>
    public static IReadOnlyList<DebateSpeakerName> Of(IReadOnlyList<(string Key, string Name, string? Detail)> speakers, Func<int, string> numbered)
    {
        ArgumentNullException.ThrowIfNull(speakers);
        ArgumentNullException.ThrowIfNull(numbered);
        return speakers.Select((s, i) =>
        {
            var namesakes = speakers.Where((_, j) => j != i).Where(o => Same(o.Name, s.Name)).ToList();
            if (namesakes.Count == 0)
            {
                return new DebateSpeakerName(s.Key, s.Name, s.Detail, s.Name);
            }

            var detail = s.Detail is null ? numbered(i + 1)
                : namesakes.Any(o => o.Detail is { } other && Same(other, s.Detail)) ? $"{s.Detail}, {numbered(i + 1)}"
                : s.Detail;
            return new DebateSpeakerName(s.Key, s.Name, detail, $"{s.Name} ({detail})");
        }).ToList();
    }

    /// <summary>What the field shows for the answer stored: the speaker's label, or the name of someone not listed.</summary>
    public static string LabelOf(IReadOnlyList<DebateSpeakerName> speakers, string key, string name)
    {
        ArgumentNullException.ThrowIfNull(speakers);
        return speakers.FirstOrDefault(s => s.Key == key)?.Label ?? name;
    }

    /// <summary>
    /// The key of the speaker typed: by their label or a name only one has, otherwise someone the open data does not list, by
    /// name (design 8.29.2, "The answer"). Null when several speakers have the name.
    /// </summary>
    public static string? KeyOf(IReadOnlyList<DebateSpeakerName> speakers, string typed)
    {
        ArgumentNullException.ThrowIfNull(speakers);
        if (speakers.FirstOrDefault(s => Same(s.Label, typed)) is { } labelled)
        {
            return labelled.Key;
        }

        return speakers.Any(s => Same(s.Name, typed)) ? null : DebateSpeakerKeys.OfName(typed);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
