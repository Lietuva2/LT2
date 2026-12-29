using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Microsoft.Extensions.Localization;

namespace Lt2.Web.Components.Appeals;

/// <summary>What the "i" beside a list's name says (design 8.12.5; owner, 2026-12-29): the page, then the part shown.</summary>
internal static class ListPartWords
{
    /// <summary>The page's own words and, on a line of its own, what "Aktualūs" or "Mano" is while it is shown; "Visi" needs none.</summary>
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
}
