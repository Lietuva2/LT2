using Lt2.Api.Contracts.Agenda;
using Lt2.Api.Contracts.Digests;
using Lt2.Api.Contracts.Parliament;
using Lt2.Appeals;
using Lt2.Parliament;

namespace Lt2.Web.Services;

/// <summary>
/// The committees' days (design 8.32.4) with each bill as the agenda's row carries it (owner, 2026-12-04: the committees'
/// lists look like the agenda): its numbers, the Seimas's latest stage result, the organisations with a public statement and the readable
/// title, read once for every day. Reads nothing about the caller, so the answer is public and the same for everyone.
/// </summary>
internal sealed class CommitteeRows(IAppealsModule appeals, IOrganisations organisations, IParliamentQueries parliament)
{
    public async Task<IReadOnlyList<CommitteeDayResponse>> MapAsync(IReadOnlyList<CommitteeDay> days, CancellationToken ct)
    {
        var numbers = days.SelectMany(d => d.Bills).Select(b => b.Number).Distinct(StringComparer.Ordinal).ToList();
        var states = numbers.Count == 0 ? new Dictionary<string, BillRecordState>() : await appeals.BillStatesAsync(numbers, ct);
        var shown = numbers.Count == 0 ? null : await organisations.ShownOnBillsAsync(numbers, ct);
        return Map(days, states, shown, new SeimasResults(await parliament.StageResultsOfAsync(numbers, ct)));
    }

    /// <summary>The days with rows from states already read, as the agenda reads them once for its own rows and the committees'.</summary>
    public static IReadOnlyList<CommitteeDayResponse> Map(
        IReadOnlyList<CommitteeDay> days, IReadOnlyDictionary<string, BillRecordState> states,
        IReadOnlyDictionary<string, IReadOnlyList<BillOrganisation>>? shown, SeimasResults seimas) =>
        days.Select(d => new CommitteeDayResponse(
                CommitteeEntryWrites.Ref(d.Committee), d.Day, CommitteeMapping.Map(d.Sitting), d.SourceUrl,
                d.Bills.Select(b =>
                {
                    var state = states.GetValueOrDefault(b.Number);
                    return new AgendaItemResponse(
                        b.Number, b.Title, b.Stage, false, d.SourceUrl, AgendaReads.RecordOf(state),
                        AgendaReads.Organisations(state, shown?.GetValueOrDefault(b.Number)), state?.PlainTitle)
                    {
                        LatestSeimas = seimas.Latest(b.Number),
                        BroadInterest = state?.BroadInterest == true,
                    };
                }).ToList()))
            .ToList();
}
