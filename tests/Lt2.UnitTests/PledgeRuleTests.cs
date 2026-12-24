using Lt2.Identity;
using Lt2.Identity.Domain;

namespace Lt2.UnitTests;

/// <summary>Design 8.30: pledges and their campaign.</summary>
public sealed class PledgeRuleTests
{
    private static readonly DateOnly Today = new(2026, 12, 1);

    [Fact]
    public void A_one_time_pledge_counts_its_amount_and_a_monthly_one_its_amount_times_its_months()
    {
        PledgeRules.Counted(20, "once", 1).ShouldBe(20);
        PledgeRules.Counted(10, "monthly", 12).ShouldBe(120);
        PledgeRules.Counted(10_000, "monthly", 24).ShouldBe(240_000);
    }

    [Fact]
    public void A_pledge_may_be_withdrawn_before_the_closing_and_after_a_reached_one_but_not_after_an_unreached_one()
    {
        PledgeRules.MayWithdraw(closedAt: null, outcome: null).ShouldBeTrue("open, or awaiting its outcome");
        PledgeRules.MayWithdraw(DateTimeOffset.UnixEpoch, "reached").ShouldBeTrue();
        PledgeRules.MayWithdraw(DateTimeOffset.UnixEpoch, "not-reached").ShouldBeFalse();
    }

    [Fact]
    public void A_one_time_pledge_is_stored_as_one_month()
    {
        PledgeRules.MonthsOf("once", 12).ShouldBe(1);
        PledgeRules.MonthsOf("once", null).ShouldBe(1);
        PledgeRules.MonthsOf("monthly", 6).ShouldBe(6);
    }

    [Theory]
    [InlineData(1, "once", null, null)]
    [InlineData(10_000, "once", null, null)]
    [InlineData(0, "once", null, "pledge.amount")]
    [InlineData(10_001, "once", null, "pledge.amount")]
    [InlineData(10, null, null, "pledge.kind")]
    [InlineData(10, "yearly", null, "pledge.kind")]
    [InlineData(10, "monthly", 1, null)]
    [InlineData(10, "monthly", 24, null)]
    [InlineData(10, "monthly", null, "pledge.months")]
    [InlineData(10, "monthly", 0, "pledge.months")]
    [InlineData(10, "monthly", 25, "pledge.months")]
    public void A_pledge_is_1_to_10000_euros_once_or_monthly_for_1_to_24_months(int amount, string? kind, int? months, string? refusal) =>
        PledgeRules.CheckPledge(amount, kind, months).ShouldBe(refusal);

    [Fact]
    public void A_campaign_needs_a_title_a_text_and_a_goal_and_its_last_day_is_optional_and_not_past()
    {
        PledgeRules.CheckCampaign("Serveris metams", "Kam reikia lėšų.", 3000, null, Today).ShouldBeNull();
        PledgeRules.CheckCampaign("Serveris metams", "Kam reikia lėšų.", 3000, Today, Today).ShouldBeNull();
        PledgeRules.CheckCampaign(" ", "Tekstas", 3000, null, Today).ShouldBe(("pledge.campaign-title", "title"));
        PledgeRules.CheckCampaign(new string('a', 121), "Tekstas", 3000, null, Today).ShouldBe(("pledge.campaign-title", "title"));
        PledgeRules.CheckCampaign("Pavadinimas", "", 3000, null, Today).ShouldBe(("pledge.campaign-text", "text"));
        PledgeRules.CheckCampaign("Pavadinimas", "Tekstas", 0, null, Today).ShouldBe(("pledge.campaign-goal", "goal"));
        PledgeRules.CheckCampaign("Pavadinimas", "Tekstas", 1_000_001, null, Today).ShouldBe(("pledge.campaign-goal", "goal"));
        PledgeRules.CheckCampaign("Pavadinimas", "Tekstas", 3000, Today.AddDays(-1), Today).ShouldBe(("pledge.campaign-last-day", "lastDay"));
    }

    [Fact]
    public void A_campaign_is_open_through_its_last_day_or_until_closed_when_it_has_none()
    {
        PledgeRules.State(null, null, Today).ShouldBe("open");
        PledgeRules.State(null, Today, Today).ShouldBe("open");
        PledgeRules.State(null, Today.AddDays(-1), Today).ShouldBe("awaiting");
        PledgeRules.State(DateTimeOffset.UnixEpoch, null, Today).ShouldBe("closed");
        PledgeRules.State(DateTimeOffset.UnixEpoch, Today.AddDays(5), Today).ShouldBe("closed");
    }

    [Fact]
    public void A_campaign_has_up_to_five_milestones_each_a_distinct_sum_with_a_short_text()
    {
        PledgeRules.CheckMilestones(null).ShouldBeNull();
        PledgeRules.CheckMilestones([]).ShouldBeNull();
        PledgeRules.CheckMilestones([(3000, "Paleidžiame svetainę"), (8000, "Antrasis etapas")]).ShouldBeNull();
        PledgeRules.CheckMilestones([(1, "a"), (2, "b"), (3, "c"), (4, "d"), (5, "e"), (6, "f")]).ShouldBe("pledge.milestones");
        PledgeRules.CheckMilestones([(3000, "a"), (3000, "b")]).ShouldBe("pledge.milestones");
        PledgeRules.CheckMilestones([(0, "a")]).ShouldBe("pledge.milestones");
        PledgeRules.CheckMilestones([(1_000_001, "a")]).ShouldBe("pledge.milestones");
        PledgeRules.CheckMilestones([(100, " ")]).ShouldBe("pledge.milestones");
        PledgeRules.CheckMilestones([(100, new string('a', 121))]).ShouldBe("pledge.milestones");
    }

    [Fact]
    public void An_estimate_has_up_to_forty_costs_each_with_a_name_a_sum_and_for_a_monthly_one_its_months()
    {
        static PledgeCostLine Cost(string name = "Serveriai", string? note = null, int amount = 40, string kind = "monthly", int? months = 12) =>
            new(name, note, amount, kind, months);
        static (string, string)? Check(params PledgeCostLine[] costs) => PledgeRules.CheckEstimate(null, null, costs, [5000, 13_000]);

        PledgeRules.CheckEstimate(null, null, null, []).ShouldBeNull();
        Check().ShouldBeNull();
        Check(Cost(), Cost(kind: "once", months: null), Cost(new string('a', 120), new string('b', 300), 1_000_000, months: 24)).ShouldBeNull();
        Check([.. Enumerable.Range(0, 40).Select(_ => Cost())]).ShouldBeNull("two costs may be alike");

        var refused = ("pledge.costs", "costs");
        Check([.. Enumerable.Range(0, 41).Select(_ => Cost())]).ShouldBe(refused);
        Check(Cost(name: " ")).ShouldBe(refused);
        Check(Cost(name: new string('a', 121))).ShouldBe(refused);
        Check(Cost(note: new string('b', 301))).ShouldBe(refused);
        Check(Cost(amount: 0)).ShouldBe(refused);
        Check(Cost(amount: 1_000_001)).ShouldBe(refused);
        Check(Cost(kind: "yearly")).ShouldBe(refused);
        Check(Cost(months: null)).ShouldBe(refused);
        Check(Cost(months: 0)).ShouldBe(refused);
        Check(Cost(months: 25)).ShouldBe(refused);
    }

    [Fact]
    public void A_cost_may_belong_to_one_of_the_campaigns_own_milestones()
    {
        static (string, string)? Check(int? milestone, params int[] milestones) =>
            PledgeRules.CheckEstimate(null, null, [new("Serveriai", null, 40, "monthly", 12, milestone)], milestones);

        Check(null).ShouldBeNull();
        Check(null, 5000).ShouldBeNull();
        Check(5000, 5000, 13_000).ShouldBeNull();
        Check(5000).ShouldBe(("pledge.cost-milestone", "costs"));
        Check(6000, 5000, 13_000).ShouldBe(("pledge.cost-milestone", "costs"));
    }

    [Fact]
    public void An_estimates_title_and_note_are_optional_and_short()
    {
        PledgeRules.CheckEstimate(new string('a', 120), new string('b', 600), [], []).ShouldBeNull();
        PledgeRules.CheckEstimate(new string('a', 121), null, [], []).ShouldBe(("pledge.estimate-title", "estimateTitle"));
        PledgeRules.CheckEstimate(null, new string('b', 601), [], []).ShouldBe(("pledge.estimate-note", "estimateNote"));
    }

    [Fact]
    public void The_bar_stands_for_the_goal_or_the_highest_milestone_beyond_it_and_marks_each_sum_on_it()
    {
        PledgeRules.Scale(3000, []).ShouldBe(3000);
        PledgeRules.Scale(3000, [1000, 2000]).ShouldBe(3000);
        PledgeRules.Scale(3000, [3000, 8000]).ShouldBe(8000);
        PledgeRules.Mark(3000, 8000).ShouldBe(37);
        PledgeRules.Mark(8000, 8000).ShouldBe(100);
        PledgeRules.Mark(100, 0).ShouldBe(0);
    }

    [Theory]
    [InlineData(0, 0, 1000, 0, 0)]
    [InlineData(250, 500, 1000, 25, 50)]
    [InlineData(999, 0, 1000, 99, 0)]
    [InlineData(600, 900, 1000, 60, 40)]
    [InlineData(1500, 200, 1000, 100, 0)]
    [InlineData(-5, 100, 1000, 0, 10)]
    [InlineData(10, 10, 0, 0, 0)]
    public void The_bar_shows_received_then_pledged_in_whole_percent_together_at_most_100(long received, long pledged, int scale, int receivedPercent, int pledgedPercent) =>
        PledgeRules.Bar(received, pledged, scale).ShouldBe((receivedPercent, pledgedPercent));

    [Fact]
    public void A_payment_code_is_LT2_and_four_unmistakable_characters_read_as_a_bank_statement_shows_it()
    {
        PledgeRules.NewReference().ShouldMatch("^LT2-[A-HJKMNP-Z2-9]{4}$");
        PledgeRules.ReadReference("LT2-7KQ4").ShouldBe("LT2-7KQ4");
        PledgeRules.ReadReference(" lt2 7kq4 ").ShouldBe("LT2-7KQ4");
        PledgeRules.ReadReference("7KQ4").ShouldBe("LT2-7KQ4");
        PledgeRules.ReadReference("LT2-7KQ0").ShouldBeNull("0 is not in the alphabet");
        PledgeRules.ReadReference("LT2-7KQ").ShouldBeNull();
        PledgeRules.ReadReference(null).ShouldBeNull();
    }

    [Fact]
    public void What_a_pledge_still_promises_is_what_it_counts_less_what_was_paid_never_below_0()
    {
        PledgeRules.Outstanding(20, "monthly", 10, 60).ShouldBe(140);
        PledgeRules.Outstanding(50, "once", 1, 0).ShouldBe(50);
        PledgeRules.Outstanding(50, "once", 1, 80).ShouldBe(0);
    }

    [Fact]
    public void After_a_reached_close_an_address_is_kept_90_days_or_for_a_monthly_pledge_its_months_and_30_days()
    {
        PledgeRules.KeepUntil(Today, "once", 1).ShouldBe(new DateOnly(2027, 3, 1));
        PledgeRules.KeepUntil(Today, "monthly", 12).ShouldBe(new DateOnly(2027, 12, 31));
        PledgeRules.KeepUntil(Today, "monthly", 1).ShouldBe(new DateOnly(2027, 1, 31));
    }

    [Fact]
    public void A_pledge_is_reminded_while_something_is_still_to_come_at_most_once_in_14_days()
    {
        var now = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        PledgeRules.MayRemind(50, null, now).ShouldBeTrue();
        PledgeRules.MayRemind(0, null, now).ShouldBeFalse("paid in full");
        PledgeRules.MayRemind(50, now.AddDays(-13), now).ShouldBeFalse();
        PledgeRules.MayRemind(50, now.AddDays(-14), now).ShouldBeTrue();
    }

    [Fact]
    public void A_monthly_pledge_is_asked_a_calendar_month_after_its_last_ask_while_something_is_still_to_come()
    {
        var now = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        PledgeRules.MonthlyDue("monthly", 40, now.AddMonths(-1), now).ShouldBeTrue();
        PledgeRules.MonthlyDue("monthly", 40, now.AddMonths(-1).AddMinutes(1), now).ShouldBeFalse();
        PledgeRules.MonthlyDue("monthly", 0, now.AddMonths(-2), now).ShouldBeFalse("paid in full");
        PledgeRules.MonthlyDue("monthly", 40, null, now).ShouldBeFalse("never asked: the first ask is the administrator's");
        PledgeRules.MonthlyDue("once", 40, now.AddMonths(-2), now).ShouldBeFalse();
    }

    [Fact]
    public void The_goal_is_reached_when_what_came_in_and_what_the_pledges_still_promise_make_it()
    {
        PledgeRules.GoalReached(30, 70, 100).ShouldBeTrue();
        PledgeRules.GoalReached(30, 69, 100).ShouldBeFalse();
        PledgeRules.GoalReached(120, 0, 100).ShouldBeTrue();
    }
}
