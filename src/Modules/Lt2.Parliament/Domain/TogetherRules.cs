using System.Text.RegularExpressions;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.Domain;

/// <summary>
/// Design 7.2, 8.12.1 (owner, 2026-12-07): the bills the Seimas considers together. The open data marks a package only by
/// the agenda's numbering: its bills are sub-items of one item ("1 -  4. 1.", "1 -  4. 2."). Pure; the Parliament module's
/// <see cref="IParliamentQueries.BillAsync"/> applies it.
/// </summary>
internal static partial class TogetherRules
{
    /// <summary>
    /// The item an agenda number is a sub-item of: the number less its last ". n", white space and a trailing dot aside
    /// ("1 -  4. 2." is "1 - 4"); null for a number with no sub-number ("241", "1 -  5.").
    /// </summary>
    public static string? Key(string? number)
    {
        if (string.IsNullOrWhiteSpace(number))
        {
            return null;
        }

        var match = SubItem().Match(SeimasParsers.AgendaNumber(number));
        return match.Success ? match.Groups["item"].Value.TrimEnd() : null;
    }

    /// <summary>
    /// The other bills that share a sub-numbered item with <paramref name="bill"/> in the same sitting, by number: of each
    /// sitting's items (sitting, number, bill), those whose <see cref="Key"/> one of the bill's own items has.
    /// </summary>
    public static IReadOnlyList<string> Together(string bill, IEnumerable<(long Sitting, string? Number, string Bill)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var keyed = items.Select(i => (i.Sitting, Key: Key(i.Number), i.Bill)).Where(i => i.Key is not null).ToList();
        var own = keyed.Where(i => i.Bill == bill).Select(i => (i.Sitting, i.Key)).ToHashSet();
        return keyed.Where(i => i.Bill != bill && own.Contains((i.Sitting, i.Key)))
            .Select(i => i.Bill).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    [GeneratedRegex(@"^(?<item>.*\d)\s*\.\s*\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex SubItem();
}
