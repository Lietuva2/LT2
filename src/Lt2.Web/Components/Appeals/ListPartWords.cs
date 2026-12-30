using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Lt2.Web.Client.Parliament;
using Microsoft.Extensions.Localization;

namespace Lt2.Web.Components.Appeals;

/// <summary>The words about the part of a list shown (design 8.12.5).</summary>
internal static class ListPartWords
{
    /// <summary>What the "i" beside a list's name says (owner, 2026-12-29): the page's own words and, on a line of its own, what "Aktualūs" or "Mano" is while it is shown; "Visi" needs none.</summary>
    public static string? Explained(string? lead, ListPart part, bool votes, IStringLocalizer<AppealText> text, IStringLocalizer<AppealUi> ui)
    {
        string? words = part switch
        {
            ListPart.Marked => text["List.BroadInterest.Answer"].Value,
            ListPart.Mine => votes ? ui["Mine.VotesHintAnswer"].Value : ui["Mine.HintAnswer"].Value,
            _ => null,
        };
        return lead is null || words is null ? lead ?? words : lead + "\n" + words;
    }

    /// <summary>The link from a part of a list of votes to all of them, by what they are (<see cref="VoteListState.Whole"/>).</summary>
    public static string ToAllVotes(VoteListState state, int all, IStringLocalizer<AppealText> text) => state.Whole switch
    {
        VotesWhole.Every => text.Format("Interest.ToAll.Votes", Display.Number(all)),
        VotesWhole.StageResults => text.Format("Interest.ToAll.Votes.Stages", Display.Number(all)),
        _ => text.Format("Interest.ToAll.Votes.Found", Display.Number(all)),
    };
}
