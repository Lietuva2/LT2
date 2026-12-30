using System.Text.RegularExpressions;
using Lt2.Vocabulary;

namespace Lt2.Web.Components.Parliament;

/// <summary>
/// Design 8.18: what the Seimas decided, in a sentence, for the few wordings nearly every stage result has in the open data
/// ("Pritarta – dėl šio įstatymo priėmimo" is "Seimas priėmė įstatymą"). It says only what the wording says; any other wording
/// gives nothing and is shown as the Seimas gives it. The names are keys of <c>ParliamentText</c>.
/// </summary>
internal static partial class VoteWords
{
    /// <summary>The outcome's sentence, what it decided on as its argument (an act's key, for an adoption), and what comes after such a decision.</summary>
    internal sealed record Sentence(string Key, string? Act, string? Next);

    /// <param name="several">The vote was on several bills at once.</param>
    /// <param name="stage">The stage the vote is the result of (<c>BillStages</c>), for a wording that is the outcome alone ("Pritarta bendru sutarimu"); null for any other vote.</param>
    /// <param name="adopted">The vote adopted the act though the open data words it as no decision (design 7.2).</param>
    internal static Sentence? Of(string? wording, string? stage, bool several, bool adopted)
    {
        if (wording is null || Split(wording, stage) is not ({ } outcome, { } motion))
        {
            return null;
        }

        var result = adopted ? "yes" : outcome.ToLowerInvariant() switch
        {
            "pritarta" or "pritarta bendru sutarimu" => "yes",
            "nepritarta" => "no",
            _ => "none",
        };
        if (Stage().Match(motion) is { Success: true } decided)
        {
            var code = decided.Groups[1].Value == "pateikimo" ? BillStages.Presentation : BillStages.Consideration;
            var many = several ? ".many" : "";
            return new($"Vote.Decided.{code}.{result}{many}", null, result == "yes" ? $"Vote.Next.{code}{many}" : null);
        }

        // Several acts adopted by one vote: the wording is about one ("šio įstatymo"), so it stays as it is.
        if (!several && Adoption().Match(motion) is { Success: true } adoption)
        {
            var act = adoption.Groups[1].Value switch
            {
                "konstitucinio įstatymo" => "constitutional-law",
                "statuto" => "statute",
                "nutarimo" => "resolution",
                _ => "law",
            };
            return new($"Vote.Decided.adoption.{result}", act, result == "yes" && act == "law" ? "Vote.Next.law" : null);
        }

        return null;
    }

    private static (string? Outcome, string Motion) Split(string wording, string? stage) =>
        wording.TrimEnd(' ', '–', '.') is var bare && VotePage.IsOutcome(bare) && stage is BillStages.Presentation or BillStages.Consideration
            ? (bare, stage == BillStages.Presentation ? "Po pateikimo" : "Po svarstymo")
            : VotePage.Motion(wording);

    /// <summary>"Dėl pritarimo po svarstymo", by consensus "Po svarstymo"; the open data also has it as "priitarimo".</summary>
    [GeneratedRegex(@"^(?:Dėl prii?tarimo po|Po) (pateikimo|svarstymo)\.?$", RegexOptions.CultureInvariant)]
    private static partial Regex Stage();

    /// <summary>"Dėl šio įstatymo priėmimo", also as "statymo"; a resolution of the Seimas with or without "Seimo".</summary>
    [GeneratedRegex(@"^Dėl šio (?:Seimo )?(konstitucinio įstatymo|į?statymo|statuto|nutarimo) priėmimo\.?$", RegexOptions.CultureInvariant)]
    private static partial Regex Adoption();
}
