using Lt2.Parliament.Import;

namespace Lt2.Parliament.ImportTests.Import;

/// <summary>Design 7.2: when the import runs, when a vote result that was missing is asked for again, and when the TAIS projects are.</summary>
public sealed class ImportScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 12, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(10, 23, false)]
    [InlineData(10, 24, true)]
    [InlineData(90, 24, false)]
    [InlineData(90, 24 * 7, true)]
    public void A_missing_result_is_asked_for_daily_while_the_vote_is_recent_and_weekly_after_60_days(int voteAgeDays, int hoursSinceAsked, bool due) =>
        ImportSchedule.IsMissingResultDue(Now, Now.AddDays(-voteAgeDays), Now.AddHours(-hoursSinceAsked)).ShouldBe(due);

    [Theory]
    [InlineData(true, 1, 0, true)]
    [InlineData(true, 47, 0, true)]
    [InlineData(true, 49, 0, false)]
    [InlineData(true, 24 * 10, 24 * 9, false)]
    [InlineData(false, 49, 0, true)]
    [InlineData(false, 24 * 13, 0, true)]
    [InlineData(false, 24 * 15, 23, false)]
    [InlineData(false, 24 * 15, 24, true)]
    public void A_stored_result_is_asked_for_again_for_two_days_and_a_missing_one_every_run_for_fourteen_then_on_the_back_off(
        bool hasResult, int voteAgeHours, int hoursSinceAsked, bool due) =>
        ImportSchedule.IsResultDue(Now, Now.AddHours(-voteAgeHours), hasResult, Now.AddHours(-hoursSinceAsked), refetchDays: 14, resultRefetchDays: 2).ShouldBe(due);

    [Theory]
    [InlineData(0, false)]
    [InlineData(57, false)]
    [InlineData(58, true)]
    [InlineData(60, true)]
    [InlineData(24 * 60, true)]
    public void The_tais_projects_are_asked_for_at_most_hourly_with_the_runs_slack(int minutesSinceAsked, bool due) =>
        ImportSchedule.IsProjectsDue(Now, Now.AddMinutes(-minutesSinceAsked)).ShouldBe(due);

    [Theory]
    [InlineData(ImportParts.None, ImportParts.Members, false)]
    [InlineData(ImportParts.Members, ImportParts.Members, true)]
    [InlineData(ImportParts.Members, ImportParts.Votes, false)]
    [InlineData(ImportParts.Sittings | ImportParts.Votes, ImportParts.Votes, true)]
    [InlineData(ImportParts.All, ImportParts.Sittings, true)]
    [InlineData(ImportParts.All, ImportParts.None, false)]
    public void A_request_is_forced_only_when_its_part_is(ImportParts force, ImportParts part, bool forced) =>
        ImportSchedule.IsForced(force, part).ShouldBe(forced);

    [Theory]
    [InlineData(ImportParts.None, "https://apps.lrs.lt/sip/")]
    [InlineData(ImportParts.Votes, "https://apps.lrs.lt/sip/ forced: votes")]
    [InlineData(ImportParts.Votes | ImportParts.Members, "https://apps.lrs.lt/sip/ forced: members, votes")]
    [InlineData(ImportParts.All, "https://apps.lrs.lt/sip/ forced: members, sittings, votes")]
    public void A_run_records_its_forced_parts_after_the_address_in_the_walks_order(ImportParts force, string source) =>
        ImportSchedule.RunSource("https://apps.lrs.lt/sip/", force).ShouldBe(source);

    private static readonly DateOnly Tuesday = new(2026, 12, 1);

    private static SittingTimes Started(long id, string number) => new(id, number, new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.Zero), null);

    private static SittingTimes Waiting(long id, string? number, string? plannedDay = null) =>
        new(id, number, null, plannedDay is null ? null : new DateTimeOffset(DateOnly.Parse(plannedDay, System.Globalization.CultureInfo.InvariantCulture).ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero));

    [Fact]
    public void The_upcoming_sittings_are_the_first_ones_by_number_after_the_last_that_started()
    {
        var sittings = new[]
        {
            Started(-502205, "205"), Waiting(-502209, "209"), Waiting(-502207, "207", "2026-12-01"), Waiting(-502206, "206", "2026-12-01"),
            Waiting(-502208, "208"), Waiting(-502210, "210"),
        };

        ImportSchedule.UpcomingSittings(sittings, Tuesday, 4).ShouldBe([-502206, -502207, -502208, -502209]);
        ImportSchedule.UpcomingSittings(sittings, Tuesday, 0).ShouldBeEmpty();
    }

    [Fact]
    public void A_sitting_that_was_not_held_falls_out_once_a_later_one_started_or_its_planned_day_passed()
    {
        var sittings = new[]
        {
            Waiting(-502204, "204"), Started(-502205, "205"), Waiting(-502206, "206", "2026-11-27"), Waiting(-502207, "207", "2026-12-01"),
            Waiting(-502208, null),
        };

        ImportSchedule.UpcomingSittings(sittings, Tuesday, 4).ShouldBe([-502207, -502208]);
    }

    [Fact]
    public void Before_any_sitting_of_the_session_started_its_first_ones_are_upcoming()
    {
        var sittings = new[] { Waiting(-1002, "2"), Waiting(-1001, "1"), Waiting(-1003, "3") };

        ImportSchedule.UpcomingSittings(sittings, Tuesday, 2).ShouldBe([-1001, -1002]);
    }

    [Theory]
    [InlineData("2026-12-01 08:00", null, "2026-12-01")]
    [InlineData(null, "2026-12-01 12:00", "2026-12-01")]
    [InlineData("2026-11-30 22:30", "2026-12-03 12:00", "2026-12-01")]
    [InlineData(null, null, null)]
    public void A_sittings_day_is_the_vilnius_day_it_started_or_else_the_one_its_agenda_plans(string? startsAt, string? plannedStartsAt, string? day) =>
        ImportSchedule.SittingDay(Utc(startsAt), Utc(plannedStartsAt))
            .ShouldBe(day is null ? null : DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture));

    private static DateTimeOffset? Utc(string? text) =>
        text is null ? null : DateTimeOffset.ParseExact(text + "Z", "yyyy-MM-dd HH:mmK", System.Globalization.CultureInfo.InvariantCulture);
}
