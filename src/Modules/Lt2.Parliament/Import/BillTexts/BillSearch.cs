using System.Text.RegularExpressions;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.Import.BillTexts;

/// <summary>
/// Design 8.13, "Reading the official texts", and 8.33.2: finding a bill's own document, or its main committee's conclusions, through e-seimas's document search by "Registracijos
/// Nr.", for a bill the Seimas data gave no address for. The number is matched whole ("XVP-22" does not find XVP-2200), and
/// the answer lists every document registered under it, its revisions' too: the bill's text is the one of category TAP, and
/// of several the latest revision's.
/// </summary>
internal static partial class BillSearch
{
    private const string NumberSuffix = ":paramAdoptionNo";

    /// <summary>The fields of the request that searches for the number; null when the form has no field for it.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>>? Request(AgendaSearchForm form, string billNumber)
    {
        ArgumentNullException.ThrowIfNull(form);
        return form.Fields.Any(f => f.Key.EndsWith(NumberSuffix, StringComparison.Ordinal)) ? AgendaSearch.Request(form, (NumberSuffix, billNumber)) : null;
    }

    /// <summary>
    /// The id of the bill's text in the search's answer, null when it lists none. <c>Read</c> is false when the answer has no
    /// complete results table (the session was not kept, the layout changed, or the answer was cut).
    /// </summary>
    public static (bool Read, string? Id) Document(string answer, string billNumber)
    {
        if (AgendaSearch.Rows(answer) is not { } rows)
        {
            return (false, null);
        }

        return (true, rows
            .Where(r => r.Category == "TAP")
            .Select(r => (r.Id, Registered: Cell().Matches(r.Html).Select(c => BillNumbers.Whole(AgendaSearch.Text(c.Groups["html"].Value))).FirstOrDefault(n => n is not null)))
            .Where(r => r.Registered?.Number == billNumber)
            .OrderByDescending(r => r.Registered!.Value.Revision)
            .Select(r => r.Id)
            .FirstOrDefault());
    }

    /// <summary>
    /// The ids of the main committee's conclusions on the bill in the search's answer (design 8.33.2), null when the answer has no
    /// complete results table: the documents of those kinds registered under the number or one of its revisions.
    /// </summary>
    public static IReadOnlyList<string>? Conclusions(string answer, string billNumber) =>
        AgendaSearch.Rows(answer)?
            .Where(r => r.Category == "TAK")
            .Select(r => (r.Id, Cells: Cell().Matches(r.Html).Select(c => AgendaSearch.Text(c.Groups["html"].Value)).ToList()))
            .Where(r => r.Cells.Exists(SeimasParsers.ConclusionSorts.Contains)
                && r.Cells.Select(BillNumbers.Whole).FirstOrDefault(n => n is not null)?.Number == billNumber)
            .Select(r => r.Id)
            .ToList();

    [GeneratedRegex(@"(?is)<td\b[^>]*>(?<html>.*?)</td\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex Cell();
}
