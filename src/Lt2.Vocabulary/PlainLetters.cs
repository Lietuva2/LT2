namespace Lt2.Vocabulary;

/// <summary>Small letters without their Lithuanian marks, so that "sarke" finds "Šarkė". The browser has no tables to do it with.</summary>
public static class PlainLetters
{
    public static string Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Concat(text.ToLowerInvariant().Select(c => c switch
        {
            'ą' => 'a',
            'č' => 'c',
            'ę' or 'ė' => 'e',
            'į' => 'i',
            'š' => 's',
            'ų' or 'ū' => 'u',
            'ž' => 'z',
            _ => c,
        }));
    }

    /// <summary>The words of what was typed to find a name by, in plain letters: letters and digits only, each word once.</summary>
    public static IReadOnlyList<string> Words(string? typed) =>
        new string(Of(typed ?? "").Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
}
