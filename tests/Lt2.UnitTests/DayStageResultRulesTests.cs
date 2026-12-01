using Lt2.Parliament;
using Lt2.Parliament.Domain;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.7, 8.11.1 (owner, 2026-12-01): a planned day's row shows the Seimas's stage result on the bill that day, the latest
/// when there were more.
/// </summary>
public sealed class DayStageResultRulesTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);

    private static DayStageResult Result(string bill, DateOnly day, long vote, int hour) =>
        new(bill, day, vote, new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero), false, true, new VoteTotalsInfo(70, 20, 5, 95, 141));

    [Fact]
    public void Of_a_bills_stage_results_on_one_day_the_latest_is_shown()
    {
        var shown = DayStageResultRules.LatestOfEachDay([Result("XVP-0412", Day, 3, 9), Result("XVP-0412", Day, 1, 12), Result("XVP-0412", Day, 2, 10)]);

        shown.ShouldHaveSingleItem().VoteId.ShouldBe(1, "the one held last");
    }

    [Fact]
    public void Of_two_results_held_at_the_same_moment_the_later_vote_is_shown()
    {
        DayStageResultRules.LatestOfEachDay([Result("XVP-0412", Day, 7, 11), Result("XVP-0412", Day, 8, 11)]).ShouldHaveSingleItem().VoteId.ShouldBe(8);
    }

    [Fact]
    public void Each_bill_and_each_day_has_its_own_result()
    {
        var shown = DayStageResultRules.LatestOfEachDay(
            [Result("XVP-0533", Day, 4, 10), Result("XVP-0412", Day, 5, 10), Result("XVP-0412", Day.AddDays(1), 6, 10)]);

        shown.Select(r => (r.BillNumber, r.Day, r.VoteId)).ShouldBe([("XVP-0412", Day, 5L), ("XVP-0412", Day.AddDays(1), 6L), ("XVP-0533", Day, 4L)]);
    }
}
