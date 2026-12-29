using Lt2.Api.Contracts.Agenda;
using Lt2.Parliament;

namespace Lt2.Web.Services;

/// <summary>
/// The Seimas's stage results of a list's bills, read once for all its rows (design 8.7, 8.12.5): the one of a row's own day,
/// else the bill's latest, with its stage, so that it is not read as the planned vote's.
/// </summary>
internal sealed class SeimasResults(IReadOnlyList<DayStageResult> results)
{
    // Each bill's results by day, the earliest first.
    private readonly ILookup<string, DayStageResult> _ofBill = results.OrderBy(r => r.HeldAt).ToLookup(r => r.BillNumber, StringComparer.Ordinal);

    public DayStageResult? On(string number, DateOnly day) => _ofBill[number].FirstOrDefault(r => r.Day == day);

    /// <summary>The bill's latest result as a row carries it; null when the Seimas voted no stage of it.</summary>
    public AgendaSeimasResponse? Latest(string number) => _ofBill[number].LastOrDefault() is { } last ? Map(last) with { Stage = last.Stage } : null;

    public static AgendaSeimasResponse Map(DayStageResult r) => new(r.VoteId, r.IsConsensus, r.HasResult, r.Totals.ToResponse());
}
