using Lt2.Api.Contracts.Parliament;
using Lt2.Vocabulary;
using Microsoft.Extensions.Localization;

namespace Lt2.Web.Client.Appeals;

/// <summary>The words about proposals to bills (design 8.33) that the bill's page, the list of proposals and the summaries share.</summary>
public static class ProposalWords
{
    /// <summary>How many of a proposal's MPs are named before "ir dar N".</summary>
    public const int NamesShown = 3;

    /// <summary>"1 240 palaiko", with "iš jų 310 prašo balsuoti prieš projektą" when that many may be told.</summary>
    public static string Support(IStringLocalizer<AppealUi> l, int supporters, int? against)
    {
        ArgumentNullException.ThrowIfNull(l);
        return against is { } n
            ? l.Format("Proposal.Support.Against", Display.Number(supporters), Display.Number(n))
            : l.Format("Proposal.Support", Display.Number(supporters));
    }

    /// <summary>"Siūlo: …" as plain words: the first MPs named and "ir dar N", or the institution.</summary>
    public static string By(IStringLocalizer<AppealUi> l, IReadOnlyList<string> names, string? institution)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0)
        {
            return l["Proposal.By"] + " " + institution;
        }

        var named = l["Proposal.By"] + " " + string.Join(", ", names.Take(NamesShown));
        return names.Count > NamesShown ? named + " " + l.Format("Proposal.Others", Display.Number(names.Count - NamesShown)) : named;
    }

    /// <summary>"atmestas", or "Seimas nepritarė: 3 straipsnis" when the vote names a part: it says nothing of the rest.</summary>
    public static string Decision(IStringLocalizer<AppealUi> l, ProposalDecisionResponse decision)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(decision);
        return (decision.Outcome, decision.Part) switch
        {
            (ProposalOutcomes.Accepted, null) => l["Proposal.Accepted"],
            (ProposalOutcomes.Partly, null) => l["Proposal.Partly"],
            (_, null) => l["Proposal.Rejected"],
            (ProposalOutcomes.Accepted, { } part) => l.Format("Proposal.Accepted.Part", part),
            (ProposalOutcomes.Partly, { } part) => l.Format("Proposal.Partly.Part", part),
            (_, { } part) => l.Format("Proposal.Rejected.Part", part),
        };
    }

    /// <summary>Whether a shown description is an AI's nobody has corrected, so the label "Sukurta DI" stands with the rows.</summary>
    public static bool AnyByAi(IEnumerable<BillProposalResponse> proposals) => proposals.Any(p => p.Source == DescriptionSources.Ai);
}
