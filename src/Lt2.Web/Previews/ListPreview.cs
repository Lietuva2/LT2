using Lt2.SharedKernel;

namespace Lt2.Web.Previews;

/// <summary>
/// A list of bills or votes as it is shared (design 8.11.5, 8.22.5; owner, 2027-01-02): its address with what is chosen in it, and what
/// its link preview, the share sheet and its picture call it.
/// </summary>
/// <param name="Address">
/// The list's address, written by the page from the choices it knows, never the requested one: without "Mano", how far the list was
/// grown, or anything after a "#".
/// </param>
/// <param name="Name">What the list is, "Svarstomi projektai".</param>
/// <param name="Chosen">What is chosen in it, in the page's own words: "#šeima", "aktualūs daugeliui".</param>
/// <param name="Call">The line on the picture that invites the reader; null for none.</param>
public sealed record ListPreview(string Address, string Name, IReadOnlyList<string> Chosen, string? Call)
{
    public static ListPreview Of(string address, string name, string? call, params string?[] chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        return new ListPreview(address, name, [.. chosen.OfType<string>().Where(c => c.Length > 0)], call);
    }

    /// <summary>"Svarstomi projektai · #šeima, aktualūs daugeliui"; the name alone when nothing is chosen.</summary>
    public string Title => Chosen.Count == 0 ? Name : Name + " · " + string.Join(", ", Chosen);

    /// <summary>
    /// The search as the title names it: tags as they are, other words in quotation marks. Null for a search that found nothing or has
    /// more words than are looked for: anyone can write any words into a link, and a preview carries the site's name, so it repeats
    /// only words that bills here hold.
    /// </summary>
    public static string? Search(string? query, int found)
    {
        var words = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || found == 0 || words.Length > SearchText.MaxWords)
        {
            return null;
        }

        var text = string.Join(' ', words);
        return words.All(w => w.Length > 1 && w[0] == '#') ? text : "„" + text + "“";
    }
}
