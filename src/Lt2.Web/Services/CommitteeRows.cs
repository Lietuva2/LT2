using Lt2.Api.Contracts.Agenda;
using Lt2.Api.Contracts.Digests;
using Lt2.Api.Contracts.Parliament;
using Lt2.Appeals;
using Lt2.Parliament;

namespace Lt2.Web.Services;

/// <summary>
/// The committees' days (design 8.32.4) with each bill as the agenda's row carries it (owner, 2026-12-04: the committees'
/// lists look like the agenda): its numbers with the summary's day, the organisations with a public statement and the readable
/// title, read once for every day. Reads nothing about the caller, so the answer is public and the same for everyone.
/// </summary>
internal sealed class CommitteeRows(IAppealsModule appeals, IOrganisations organisations, RowSummaries summaries)
{
    public async Task<IReadOnlyList<CommitteeDayResponse>> MapAsync(IReadOnlyList<CommitteeDay> days, CancellationToken ct)
    {
        var numbers = days.SelectMany(d => d.Bills).Select(b => b.Number).Distinct(StringComparer.Ordinal).ToList();
        var states = numbers.Count == 0 ? new Dictionary<string, BillRecordState>() : await appeals.BillStatesAsync(numbers, ct);
        var summaryOf = await summaries.OfAsync(states.Values.Select(s => (s.RecordId, s.Status, s.Threshold.Reached)), ct);
        var shown = numbers.Count == 0 ? null : await organisations.ShownOnBillsAsync(numbers, ct);
        return Map(days, states, summaryOf, shown);
    }

    /// <summary>The days with rows from states already read, as the agenda reads them once for its own rows and the committees'.</summary>
    public static IReadOnlyList<CommitteeDayResponse> Map(
        IReadOnlyList<CommitteeDay> days, IReadOnlyDictionary<string, BillRecordState> states,
        IReadOnlyDictionary<Guid, RecordSummaryResponse> summaryOf, IReadOnlyDictionary<string, IReadOnlyList<BillOrganisation>>? shown) =>
        days.Select(d => new CommitteeDayResponse(
                CommitteeEntryWrites.Ref(d.Committee), d.Day, CommitteeMapping.Map(d.Sitting), d.SourceUrl,
                d.Bills.Select(b =>
                {
                    var state = states.GetValueOrDefault(b.Number);
                    return new AgendaItemResponse(
                        b.Number, b.Title, b.Stage, false, d.SourceUrl, AgendaReads.RecordOf(state, summaryOf),
                        AgendaReads.Organisations(state, shown?.GetValueOrDefault(b.Number)), state?.PlainTitle)
                    {
                        BroadInterest = state?.BroadInterest == true,
                    };
                }).ToList()))
            .ToList();
}
