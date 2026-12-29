using Lt2.Parliament;
using Lt2.Web.Services;

namespace Lt2.IntegrationTests;

/// <summary>Design 8.7, 8.12.5 (owner, 2026-12-29): a row shows the Seimas's result of its own day, else the bill's latest with its stage.</summary>
public sealed class SeimasResultsTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);

    private static DayStageResult Result(string bill, DateOnly day, long vote, string stage) =>
        new(bill, day, vote, new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero), false, true, new VoteTotalsInfo(70, 20, 5, 95, 141), stage);

    [Fact]
    public void A_row_has_its_own_days_result_and_otherwise_the_latest_with_its_stage()
    {
        var results = new SeimasResults(
            [Result("XVP-0412", Day, 2, "consideration"), Result("XVP-0412", Day.AddDays(-30), 1, "presentation"), Result("XVP-0533", Day, 3, "adoption")]);

        results.On("XVP-0412", Day.AddDays(-30)).ShouldNotBeNull().VoteId.ShouldBe(1);
        results.On("XVP-0412", Day.AddDays(2)).ShouldBeNull();
        var latest = results.Latest("XVP-0412").ShouldNotBeNull();
        (latest.VoteId, latest.Stage).ShouldBe((2L, "consideration"));
    }

    [Fact]
    public void A_bill_the_seimas_voted_no_stage_of_has_none()
    {
        new SeimasResults([Result("XVP-0412", Day, 2, "consideration")]).Latest("XVP-0618").ShouldBeNull();
    }
}
