using Lt2.Api.Contracts.Appeals;
using Lt2.Appeals;
using Lt2.Parliament;
using Lt2.SharedKernel;

namespace Lt2.Web.Services;

/// <summary>
/// <c>GET /api/v1/appeals</c> (design 8.12.5), composed by the host: the list as the Appeals module gives it, and what the row
/// shared with the agenda and the front page needs besides (owner, 2026-11-23): the organisations with a public statement on each bill shown, composed
/// as the agenda does (<see cref="AgendaReads.OrganisationsOf"/>), each bill's next committee day (design 8.32.4) and the Seimas's latest stage result on it (owner, 2026-12-29). The
/// committee filters (design 8.32.4: the bills a committee leads, those with a committee day within 14 days) are the Parliament
/// module's numbers, handed to the Appeals module as the bills to keep, and so are the bills a member follows for "Mano",
/// which the caller reads (<see cref="AppealsReads"/>). The stage is the bill's planned item's, which the Appeals module
/// already gives. Reads nothing about the caller itself, so without those bills the answer is public and the same for everyone.
/// </summary>
internal sealed class BillListReads(IAppealsModule appeals, IOrganisations organisations, ICommitteeReads committees, IParliamentQueries parliament, TimeProvider clock)
{
    /// <summary>"Svarstomi komitete per 14 dienų": a committee day from today to this many days ahead.</summary>
    public const int InCommitteeDays = 14;

    /// <param name="followed">"Mano": the bills the member follows, or null for every bill.</param>
    public async Task<BillListResponse> ListAsync(BillListQuery query, string? committee, bool inCommittee, IReadOnlySet<string>? followed, CancellationToken ct)
    {
        var today = VilniusTime.Today(clock);
        IReadOnlySet<string>? only = null;
        if (!string.IsNullOrWhiteSpace(committee))
        {
            only = await committees.LedByAsync(committee.Trim(), ct);
        }

        // The other view's count (design 8.12.5) keeps the filters the link to it carries: the committee and "Mano".
        var otherOnly = only;
        if (followed is not null)
        {
            otherOnly = otherOnly is null ? followed : otherOnly.Where(followed.Contains).ToHashSet(StringComparer.Ordinal);
        }

        if (inCommittee)
        {
            var soon = await committees.InCommitteeAsync(today, today.AddDays(InCommitteeDays), ct);
            only = only is null ? soon : only.Where(soon.Contains).ToHashSet(StringComparer.Ordinal);
        }

        if (followed is not null)
        {
            only = only is null ? followed : only.Where(followed.Contains).ToHashSet(StringComparer.Ordinal);
        }

        // "Mano" alone names nothing in the other view (owner, 2026-12-29); with another filter, as with a search, it does.
        var countOther = followed is not null && (!string.IsNullOrWhiteSpace(committee) || inCommittee || query.PlannedOnly);
        var page = AppealMapping.Map(await appeals.ListAsync(query with { Only = only, OtherOnly = otherOnly, CountOther = countOther }, ct));
        var numbers = page.Items.Select(i => i.Bill.Number).ToList();
        var shown = await organisations.ShownOnBillsAsync(numbers, ct);
        var next = await committees.NextDaysAsync(numbers, today, ct);
        var seimas = new SeimasResults(await parliament.StageResultsOfAsync(numbers, ct));
        return page with
        {
            Items = page.Items
                .Select(i => i with
                {
                    Organisations = AgendaReads.OrganisationsOf(shown.GetValueOrDefault(i.Bill.Number)),
                    Committee = CommitteeMapping.Map(next.GetValueOrDefault(i.Bill.Number)),
                    Seimas = seimas.Latest(i.Bill.Number),
                })
                .ToList(),
        };
    }
}
