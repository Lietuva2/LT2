using Lt2.Api.Contracts.Pledges;

namespace Lt2.UnitTests;

/// <summary>Design 8.30.3: the bar milestone to milestone, the stretch the total is in drawn widest.</summary>
public sealed class PledgeBarLayoutTests
{
    private static readonly (int, string)[] Steps = [(3000, "Paleidžiame svetainę"), (6000, "Antrasis dizaino etapas"), (1000, "Serveris")];

    [Fact]
    public void Without_milestones_the_bar_is_one_stretch_to_the_goal()
    {
        var bar = PledgeBarLayout.Stretches(3000, [], 300, 600);
        bar.ShouldHaveSingleItem().ShouldBe(new PledgeBarStretch(3000, null, true, 100, 100, 200, true));
    }

    [Fact]
    public void The_stretch_the_total_is_in_takes_70_percent_and_those_before_and_after_share_15_each()
    {
        var bar = PledgeBarLayout.Stretches(3000, Steps, 500, 1500);
        bar.Select(s => (s.To, s.Width, s.Current)).ShouldBe([(1000, 15, false), (3000, 70, true), (6000, 15, false)]);
        bar.Select(s => s.IsGoal).ShouldBe([false, true, false]);
        bar.Select(s => s.Text).ShouldBe(["Serveris", "Paleidžiame svetainę", "Antrasis dizaino etapas"]);
    }

    [Fact]
    public void Each_stretch_is_filled_by_what_lies_within_it_received_first()
    {
        var bar = PledgeBarLayout.Stretches(3000, Steps, 500, 1500);
        bar.Select(s => (s.Received, s.Pledged)).ShouldBe([(500, 500), (0, 500), (0, 0)]);
    }

    [Fact]
    public void With_stretches_on_one_side_only_the_current_takes_85_percent()
    {
        PledgeBarLayout.Stretches(3000, Steps, 0, 0).Select(s => (s.Width, s.Current)).ShouldBe([(85, true), (8, false), (7, false)]);
        PledgeBarLayout.Stretches(3000, Steps, 7000, 0).Select(s => (s.Width, s.Current)).ShouldBe([(8, false), (7, false), (85, true)]);
    }

    [Fact]
    public void A_milestone_at_the_goal_is_the_goal_and_its_name_is_kept()
    {
        var bar = PledgeBarLayout.Stretches(3000, [(3000, "Paleidžiame svetainę")], 0, 3500);
        bar.ShouldHaveSingleItem().ShouldBe(new PledgeBarStretch(3000, "Paleidžiame svetainę", true, 100, 0, 1000, true));
    }
}
