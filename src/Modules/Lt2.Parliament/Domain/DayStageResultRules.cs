namespace Lt2.Parliament.Domain;

/// <summary>
/// Design 8.7, 8.11.1 (owner, 2026-12-01): a planned day's row shows the Seimas's stage result on the bill that day. When the
/// bill had more than one that day, the latest stands (the later time, then the later vote). Pure; the Parliament module's
/// <see cref="IParliamentQueries.StageResultsOnDaysAsync"/> applies it.
/// </summary>
internal static class DayStageResultRules
{
    /// <summary>One result for each bill and Vilnius day: the latest held; in bill number, then day order.</summary>
    public static IReadOnlyList<DayStageResult> LatestOfEachDay(IEnumerable<DayStageResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        return results
            .GroupBy(r => (r.BillNumber, r.Day))
            .Select(g => g.OrderByDescending(r => r.HeldAt).ThenByDescending(r => r.VoteId).First())
            .OrderBy(r => r.BillNumber, StringComparer.Ordinal).ThenBy(r => r.Day)
            .ToList();
    }
}
