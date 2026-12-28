using Lt2.SharedKernel;
using Lt2.Web.Client;
using Microsoft.Extensions.Localization;

namespace Lt2.Web.Components.Parliament;

/// <summary>Marker type for the Lithuanian texts of the parliament pages in ParliamentText.resx.</summary>
public sealed class ParliamentText;

/// <summary>
/// The parliament pages' words for dates, choices, stages and positions, in Lithuanian. Numbers and dates in numbers
/// come from <see cref="Display"/>, the one formatting class of the interface; a share with nothing to count is
/// "no data", never 0 %.
/// </summary>
internal sealed class Formats(IStringLocalizer<ParliamentText> t)
{
    public IStringLocalizer<ParliamentText> T => t;

    public string Date(DateOnly date) => t.Format("Date.Format", date.Year, t[$"Month.{date.Month}"], date.Day);

    public string Date(DateTimeOffset at) => Date(Display.DayOf(at));

    /// <summary>A day in words without the year, "lapkričio 19 d." (the front page's timeline, design 8.7).</summary>
    public string DayMonth(DateOnly date) => t.Format("Date.DayMonth", t[$"Month.{date.Month}"], date.Day);

    /// <summary>The weekday in words, "ketvirtadienis".</summary>
    public string Weekday(DateOnly date) => t[$"Weekday.{date.DayOfWeek}"];

    public string Time(DateTimeOffset at) => t.Format("Time.Format", Date(at), Display.Time(at));

    /// <summary>A main committee's conclusion as a neutral line (design 8.32.4): "pritarti · bendru sutarimu" or "… · už 7, prieš 0, susilaikė 2".</summary>
    public string Conclusion(Lt2.Api.Contracts.Parliament.CommitteeConclusionResponse c) =>
        t[$"CommitteeDecision.{c.Decision}"] + " · " + (c.Consensus
            ? t["Committee.Consensus"]
            : t.Format("Committee.Votes", Display.Number(c.For ?? 0), Display.Number(c.Against ?? 0), Display.Number(c.Abstain ?? 0)));

    public string Choice(string? code) => code is null ? t["Consensus.Tag"] : t[$"Choice.{code}"];

    /// <summary>The mark of an MP's choice or a faction's position: for, against, or the hollow mark for no vote.</summary>
    public static string ChoiceClass(string? code) => Lt2.Web.Client.Parliament.ChoiceMarks.Class(code);

    public string Stage(string? code) => code is null ? "" : t[$"Stage.{code}"];

    public string Kind(string code) => t[$"VoteKind.{code}"];

    /// <summary>Design 7.2: "+3 projektai" beside the bill a vote on a group of items is listed under.</summary>
    public string OtherBills(int n) =>
        t.Format(LithuanianCounts.Pick(n, "Vote.OtherBills.One", "Vote.OtherBills.Few", "Vote.OtherBills.Many"), Display.Number(n));

    /// <summary>"Seime svarstoma kartu su 7 projektais": the closed line over the bills considered with this one.</summary>
    public string Together(int n) =>
        t.Format(LithuanianCounts.Pick(n, "Bill.Together.One", "Bill.Together.Few", "Bill.Together.Many"), Display.Number(n));

    public string Position(string code) => t[$"Position.{code}"];

    public string Counts(int @for, int against, int abstain) =>
        t.Format("Faction.Counts", Display.Number(@for), Display.Number(against), Display.Number(abstain));
}
