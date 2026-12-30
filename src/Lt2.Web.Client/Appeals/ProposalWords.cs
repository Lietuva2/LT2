using Lt2.Api.Contracts.Parliament;
using Lt2.Vocabulary;
using Microsoft.Extensions.Localization;

namespace Lt2.Web.Client.Appeals;

/// <summary>The words about proposals to bills (design 8.33) that the bill's page, the list of proposals and the summaries share.</summary>
public static class ProposalWords
{
    /// <summary>How many of a proposal's MPs are named before "ir dar N".</summary>
    public const int NamesShown = 3;

    /// <summary>"1 240 palaiko", with "iš jų 310 prašo balsuoti prieš projektą" and "patvirtinti asmenys: 120" when that many may be told.</summary>
    public static string Support(IStringLocalizer<AppealUi> l, int supporters, int? against, int? confirmed)
    {
        ArgumentNullException.ThrowIfNull(l);
        var support = against is { } n
            ? l.Format("Proposal.Support.Against", Display.Number(supporters), Display.Number(n))
            : l.Format("Proposal.Support", Display.Number(supporters));
        return confirmed is { } persons ? support + " · " + l.Format("Proposal.Support.Confirmed", Display.Number(persons)) : support;
    }

    /// <summary>"Siūlo: …" as plain words: the first MPs named and "ir dar N", or the institution.</summary>
    public static string By(IStringLocalizer<AppealUi> l, IReadOnlyList<string> names, string? institution)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(names);
        return l["Proposal.By"] + " " + Makers(l, names, institution);
    }

    /// <summary>The first <paramref name="shown"/> MPs named and "ir dar N", or the institution.</summary>
    public static string Makers(IStringLocalizer<AppealUi> l, IReadOnlyList<string> names, string? institution, int shown = NamesShown)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0)
        {
            return institution ?? "";
        }

        var named = string.Join(", ", names.Take(shown));
        return names.Count > shown ? named + " " + l.Format("Proposal.Others", Display.Number(names.Count - shown)) : named;
    }

    /// <summary>
    /// "atmestas", or "Seimas nepritarė: 3 straipsnis" when the vote names a part: it says nothing of the rest. A refused one that
    /// is still <paramref name="open"/> is "Seimas nepritarė", since it can be proposed again.
    /// </summary>
    public static string Decision(IStringLocalizer<AppealUi> l, ProposalDecisionResponse decision, bool open)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(decision);
        return (decision.Outcome, decision.Part) switch
        {
            (ProposalOutcomes.Accepted, null) => l["Proposal.Accepted"],
            (ProposalOutcomes.Partly, null) => l["Proposal.Partly"],
            (_, null) => open ? l["Proposal.Refused"] : l["Proposal.Rejected"],
            (ProposalOutcomes.Accepted, { } part) => l.Format("Proposal.Accepted.Part", part),
            (ProposalOutcomes.Partly, { } part) => l.Format("Proposal.Partly.Part", part),
            (_, { } part) => l.Format("Proposal.Rejected.Part", part),
        };
    }

    /// <summary>"Aptariama argumentuose (1) ir komentaruose (3)": how many texts on the bill's page name the proposal (design 8.33.7).</summary>
    public static string Mentioned(IStringLocalizer<AppealUi> l, ProposalMentionsResponse mentions)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(mentions);
        return (mentions.Reasons, mentions.Comments) switch
        {
            (var reasons, 0) => l.Format("Mentions.Arguments", Display.Number(reasons)),
            (0, var comments) => l.Format("Mentions.Comments", Display.Number(comments)),
            var (reasons, comments) => l.Format("Mentions.Both", Display.Number(reasons), Display.Number(comments)),
        };
    }

    /// <summary>"nepritarti", or "pritarti (3 straipsnis), nepritarti (5 straipsnis, kita dalis)": what the main committee thought.</summary>
    public static string Opinion(IStringLocalizer<AppealUi> l, ProposalOpinionResponse opinion)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(opinion);
        return string.Join(", ", opinion.Parts.GroupBy(p => p.Opinion).Select(g =>
        {
            var said = g.Key switch
            {
                ProposalOutcomes.Accepted => l["Proposal.Opinion.Accepted"].Value,
                ProposalOutcomes.Partly => l["Proposal.Opinion.Partly"].Value,
                _ => l["Proposal.Opinion.Rejected"].Value,
            };
            var parts = g.Where(p => p.Part is not null).Select(p => p.Part == ProposalParts.Other ? l["Proposal.Opinion.Other"].Value : p.Part!).ToList();
            return parts.Count == 0 ? said : $"{said} ({string.Join(", ", parts)})";
        }));
    }

    /// <summary>"Seimas nepritarė 2026-12-17", with the parts when the votes were on parts, for one that can still be proposed again.</summary>
    public static string Refused(IStringLocalizer<AppealUi> l, DateOnly on, string? part)
    {
        ArgumentNullException.ThrowIfNull(l);
        return part is null ? l.Format("Proposal.RefusedOn", Display.Day(on)) : l.Format("Proposal.RefusedOn.Part", Display.Day(on), part);
    }

    /// <summary>Whether a shown description is an AI's nobody has corrected, so the sentence that an AI wrote them stands under the rows.</summary>
    public static bool AnyByAi(IEnumerable<BillProposalResponse> proposals) => proposals.Any(p => p.Source == DescriptionSources.Ai);
}
