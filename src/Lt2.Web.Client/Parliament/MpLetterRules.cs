using Lt2.Api.Contracts.Parliament;

namespace Lt2.Web.Client.Parliament;

/// <summary>The sitting MPs whose last names begin with one letter, with the English id a letter's link lands on.</summary>
public sealed record MpLetterGroup(string Letter, string Id, IReadOnlyList<MpListItem> Mps);

/// <summary>Design 7.3: how the list of MPs is cut by the first letter of the last name. Pure.</summary>
public static class MpLetterRules
{
    /// <summary>A list this long has the letters; a shorter one (a faction, a search) is read whole.</summary>
    public const int LettersFrom = 30;

    /// <summary>The MPs by letter, in the list's own order; no letter without an MP.</summary>
    public static IReadOnlyList<MpLetterGroup> Groups(IEnumerable<MpListItem> mps)
    {
        ArgumentNullException.ThrowIfNull(mps);
        return [.. mps.GroupBy(m => Letter(m.LastName), StringComparer.Ordinal).Select(g => new MpLetterGroup(g.Key, Id(g.Key), [.. g]))];
    }

    /// <summary>The letter a last name is listed under. A long or nasal vowel stands with its plain one, and "Y" with "I", as
    /// the Lithuanian order of words has them; "Č", "Š" and "Ž" are letters of their own.</summary>
    public static string Letter(string lastName)
    {
        ArgumentNullException.ThrowIfNull(lastName);
        var first = lastName.Trim() is { Length: > 0 } name ? char.ToUpperInvariant(name[0]) : '–';
        return first switch
        {
            'Ą' => "A",
            'Ę' or 'Ė' => "E",
            'Į' or 'Y' => "I",
            'Ų' or 'Ū' => "U",
            _ => first.ToString(),
        };
    }

    /// <summary>An id without letters an address would have to encode: "letter-s", and "letter-s-caron" for "Š".</summary>
    private static string Id(string letter) => "letter-" + letter switch
    {
        "Č" => "c-caron",
        "Š" => "s-caron",
        "Ž" => "z-caron",
        _ => char.IsAsciiLetterUpper(letter[0]) ? letter.ToLowerInvariant() : "other",
    };
}
