using Lt2.Vocabulary;

namespace Lt2.Web.Client.Parliament;

/// <summary>
/// Design 8.12.1: what "Stadijos Seime" on a bill's page says of a stage without a result. A bill goes through the stages in
/// one order (<see cref="BillStages.All"/>), so a stage before one the Seimas has voted on is behind it.
/// </summary>
public static class BillStageRules
{
    /// <summary>
    /// The stage has no result while a later one has: its vote is missing from the open data, not still ahead (owner,
    /// 2026-12-26), so the page says "Nėra duomenų" and never "dar nebalsuota".
    /// </summary>
    public static bool IsMissing(string stage, IReadOnlyCollection<string?> voted) =>
        !voted.Contains(stage) && BillStages.All.SkipWhile(s => s != stage).Skip(1).Any(voted.Contains);

    /// <summary>
    /// The stage a planned date is for: the one the agenda or the moderator names (<paramref name="named"/>), else the first one
    /// still ahead; none when that stage already has a result.
    /// </summary>
    public static string? Planned(string? named, IReadOnlyCollection<string?> voted) =>
        named is null
            ? BillStages.All.FirstOrDefault(s => !voted.Contains(s) && !IsMissing(s, voted))
            : voted.Contains(named) ? null : named;
}
