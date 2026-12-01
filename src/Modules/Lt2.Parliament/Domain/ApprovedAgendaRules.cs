using Lt2.Parliament.Import.Parsing;
using Lt2.Parliament.Infrastructure;

namespace Lt2.Parliament.Domain;

/// <summary>
/// Design 8.4, "The approved agenda": the open data lists a sitting's proposed agenda before the sitting, and the Seimas approves
/// the day's agenda at the start of the day's first sitting. Once a sitting of the day has started, the day's bills are the
/// ones its sittings' agendas list, the sittings dated that day that have not started included: they replace the draft entered
/// for the day (or read by the watcher), and a moderator's date still wins. Pure; the import applies it
/// (<c>ParliamentImporter.ApplyApprovedAgendasAsync</c>).
/// </summary>
internal static class ApprovedAgendaRules
{
    /// <summary>
    /// The day's bills from the agenda items of its sittings in the day's agenda order (its sittings by time, each in its own
    /// order), as (bill number, the item's stage text): each bill once, at the furthest stage the day lists for it (a bill
    /// presented and considered the same day is "svarstymas"), in the order of its first item, its place in the day
    /// (<see cref="EntryLine.Line"/>, 1 first; design 8.11.1, "The order within a day"). Items without a bill are left out.
    /// </summary>
    public static IReadOnlyList<EntryLine> Bills(IEnumerable<(string? Number, string? Stage)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items
            .Where(i => !string.IsNullOrEmpty(i.Number))
            .GroupBy(i => i.Number!, StringComparer.Ordinal)
            .Select((g, place) => new EntryLine(place + 1, g.Key, Codes.Of(g.Select(i => VoteRules.Stage(i.Stage)).Max()), ""))
            .ToList();
    }

    /// <summary>
    /// What a day's approval changed against its draft (design 8.11.1): the approved bills the draft did not hold, and the
    /// draft's bills the approved agenda does not hold, each in number order; null when the day had no draft, since then
    /// there is nothing to compare with.
    /// </summary>
    public static (IReadOnlyList<string> Added, IReadOnlyList<string> Dropped)? Changes(
        IReadOnlyCollection<string> draft, IReadOnlyCollection<string> approved)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(approved);
        if (draft.Count == 0)
        {
            return null;
        }

        var before = draft.ToHashSet(StringComparer.Ordinal);
        var after = approved.ToHashSet(StringComparer.Ordinal);
        return (
            after.Where(n => !before.Contains(n)).Order(StringComparer.Ordinal).ToList(),
            before.Where(n => !after.Contains(n)).Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// Whether the agendas of a day's sittings decide its planned bills: a sitting of the day has started (before that the
    /// agendas are only proposed), the day is today or later (a past day's dates are shown nowhere) and the day's agendas list
    /// at least one bill (an empty answer never takes a bill off, as an empty page changes nothing for the watcher, design 6.8).
    /// </summary>
    public static bool Decides(DateOnly day, DateOnly today, bool started, int bills) => started && day >= today && bills > 0;
}
