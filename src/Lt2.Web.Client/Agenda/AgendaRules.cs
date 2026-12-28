using Lt2.Api.Contracts.Parliament;
using Lt2.Api.Contracts;

namespace Lt2.Web.Client.Agenda;

/// <summary>
/// One sitting or voting day of a list as a page shows it (design 8.7, 8.11.1): the rows shown, the rows not shown yet (the next
/// pages, "Rodyti daugiau", AgendaPaging), and how many the day holds in all.
/// </summary>
public sealed record AgendaDayView<T>(IReadOnlyList<T> Shown, IReadOnlyList<T> Rest)
{
    /// <summary>Every row of the day: the "M" of "Rodoma N iš M", the same as the day's head.</summary>
    public int Count => Shown.Count + Rest.Count;
}

/// <summary>
/// The order and the lengths of the agenda's lists (design 8.11.1, 8.7; owner, 2026-11-18). The rows of a day are ordered
/// by what people do on them: activity first (participants on both sides together plus published arguments plus followers,
/// the plain sum of <c>/projektai</c>, design 8.12.5, which the Appeals module counts). Equal activity (owner, 2026-12-01):
/// the bills the Seimas already voted on that day first, then the bill's place in the day's agenda (none last), then how far
/// the bill may go that day (priėmimas, svarstymas, pateikimas, none), then the bill's number. Nothing else ranks a bill: not whether the reader follows it (the server's page is
/// the same for everyone). The agenda page offers the Seimas agenda's own order too (<see cref="InAgendaOrder{T}"/>). The
/// numbers are the design's, not settings.
/// </summary>
public static class AgendaRules
{
    /// <summary>The front page shows the next this many sitting days, and the last this many voting days.</summary>
    public const int FrontDays = 2;

    /// <summary>The front page shows this many rows of each day.</summary>
    public const int FrontPerDay = 5;

    /// <summary>The agenda page shows this many rows of each day before "Rodyti daugiau".</summary>
    public const int PagePerDay = 10;

    /// <summary>
    /// "Rodyti daugiau" under a day adds this many rows, on both pages (owner, 2026-11-19: a page at a time, the first small and
    /// each further one 50 rows, <see cref="ListPaging.RowStep"/>).
    /// </summary>
    public const int MorePerDay = ListPaging.RowStep;

    /// <summary>The most rows of a day an address asks for (a larger number shows this many).</summary>
    public const int MaxAsked = 1000;

    /// <summary>
    /// How many of a day's rows a page shows (owner, 2026-11-19): its first <paramref name="first"/>, or as many as the
    /// address asks when that is more (a number at or below the first is not one the page makes, so it is left out), and
    /// never more than the day has.
    /// </summary>
    public static int ShownOf(int first, int? asked, int count) =>
        Math.Max(0, Math.Min(asked is { } n && n > first ? Math.Min(n, MaxAsked) : first, count));

    /// <summary>
    /// What "Rodyti daugiau" under a day asks for: the rows shown and <see cref="MorePerDay"/> more; null when every row
    /// is shown.
    /// </summary>
    public static int? NextAsked(int shown, int count) => shown < count ? Math.Min(shown + MorePerDay, MaxAsked) : null;

    /// <summary>
    /// Whether a day carries the "Rodoma N iš M" line: its rows do not all fit on its first page (a day whose rows all
    /// fit has none). Once it grows it keeps the line, with no link on the last page.
    /// </summary>
    public static bool Paged(int first, int count) => count > first;

    /// <summary>The stage's place in a day: priėmimas first, then svarstymas, then pateikimas, then none.</summary>
    public static int StageRank(string? stage) => stage switch
    {
        BillStages.Adoption => 0,
        BillStages.Consideration => 1,
        BillStages.Presentation => 2,
        _ => 3,
    };

    /// <summary>
    /// The rows of one day in the agenda's order: by activity, then those the Seimas voted on that day, then
    /// their place in the day's agenda (none last), stage and number.
    /// </summary>
    public static IReadOnlyList<T> WithinDay<T>(
        IEnumerable<T> rows, Func<T, int> activity, Func<T, bool> voted, Func<T, int?> position, Func<T, string?> stage,
        Func<T, string> number)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows
            .OrderByDescending(activity)
            .ThenByDescending(voted)
            .ThenBy(r => position(r) ?? int.MaxValue)
            .ThenBy(r => StageRank(stage(r)))
            .ThenBy(number, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The rows of one day in the Seimas agenda's order, the agenda page's other order (owner, 2026-12-04): by
    /// their place in the day's agenda (none last), then stage and number; activity and the day's votes do not count.
    /// </summary>
    public static IReadOnlyList<T> InAgendaOrder<T>(
        IEnumerable<T> rows, Func<T, int?> position, Func<T, string?> stage, Func<T, string> number)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows
            .OrderBy(r => position(r) ?? int.MaxValue)
            .ThenBy(r => StageRank(stage(r)))
            .ThenBy(number, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// A day's rows, already in the order of <see cref="WithinDay{T}"/>, cut for a page: the first <paramref name="shown"/>
    /// (<see cref="ShownOf"/>) and the rest.
    /// </summary>
    public static AgendaDayView<T> Day<T>(IReadOnlyList<T> ordered, int shown)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        return new AgendaDayView<T>(ordered.Take(shown).ToList(), ordered.Skip(shown).ToList());
    }
}
