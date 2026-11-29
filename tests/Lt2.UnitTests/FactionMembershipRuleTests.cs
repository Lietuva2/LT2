using Lt2.Parliament.Statistics;

namespace Lt2.UnitTests;

/// <summary>Design 5.1 and 7.3: an MP's faction on a day, the same for the ballots, the profiles and the summaries.</summary>
public sealed class FactionMembershipRuleTests
{
    private static readonly Guid Reform = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Civic = new("00000000-0000-0000-0000-00000000000b");
    private static readonly DateOnly Day = new(2026, 11, 12);

    [Fact]
    public void A_membership_counts_from_its_first_day_to_its_last_day()
    {
        FactionSpan[] spans = [new(Reform, Day, Day)];

        FactionMembershipRule.On(spans, Day).ShouldBe(Reform);
        FactionMembershipRule.On(spans, Day.AddDays(-1)).ShouldBeNull();
        FactionMembershipRule.On(spans, Day.AddDays(1)).ShouldBeNull();
    }

    [Fact]
    public void A_membership_without_an_end_counts_on_every_day_after_it_began() =>
        FactionMembershipRule.On([new(Reform, Day.AddYears(-1), null)], Day).ShouldBe(Reform);

    [Fact]
    public void A_membership_that_begins_later_does_not_count_yet() =>
        FactionMembershipRule.On([new(Reform, Day.AddDays(1), null)], Day).ShouldBeNull();

    [Fact]
    public void On_the_day_of_a_change_the_membership_that_began_last_counts() =>
        FactionMembershipRule.On([new(Civic, Day.AddYears(-1), Day), new(Reform, Day, null)], Day).ShouldBe(Reform);

    [Fact]
    public void Between_two_that_began_the_same_day_the_lower_body_id_counts_whatever_their_order() =>
        FactionMembershipRule.On([new(Civic, Day, null), new(Reform, Day, null)], Day).ShouldBe(Reform);

    [Fact]
    public void An_mp_outside_any_faction_has_none() =>
        FactionMembershipRule.On([], Day).ShouldBeNull();

    [Fact]
    public void A_sitting_mp_whose_faction_membership_ended_has_none_on_the_profile() =>
        FactionMembershipRule.Current([new(Reform, Day.AddYears(-1), Day.AddDays(-1))], sitting: true, Day).ShouldBeNull();

    [Fact]
    public void A_sitting_mp_whose_next_faction_membership_has_not_begun_keeps_todays() =>
        FactionMembershipRule.Current([new(Civic, Day.AddYears(-1), null), new(Reform, Day.AddDays(3), null)], sitting: true, Day).ShouldBe(Civic);

    [Fact]
    public void A_former_mp_keeps_the_last_faction_that_had_begun() =>
        FactionMembershipRule.Current(
            [new(Civic, Day.AddYears(-2), Day.AddYears(-1)), new(Reform, Day.AddYears(-1), Day.AddMonths(-1)), new(Civic, Day.AddDays(5), null)],
            sitting: false, Day).ShouldBe(Reform);
}
