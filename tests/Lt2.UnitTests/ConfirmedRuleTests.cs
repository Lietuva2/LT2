using Lt2.Appeals;
using Lt2.Appeals.Domain;

namespace Lt2.UnitTests;

/// <summary>Design 6.6: the numbers of confirmed persons never show one person's sides.</summary>
public sealed class ConfirmedRuleTests
{
    private const int Ten = 10;

    [Fact]
    public void Nobody_waiting_or_gone_counts_everyone_again() =>
        ConfirmedRules.StepOf(joined: 0, left: 0, Ten).ShouldBe(ConfirmedStep.CountEveryone);

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public void A_few_who_joined_wait_while_those_counted_before_are_counted_again(int joined) =>
        ConfirmedRules.StepOf(joined, left: 0, Ten).ShouldBe(ConfirmedStep.CountKnown);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 9)]
    [InlineData(9, 9)]
    [InlineData(1, 1)]
    public void A_few_who_left_change_nothing_however_few_joined(int joined, int left) =>
        ConfirmedRules.StepOf(joined, left, Ten).ShouldBe(ConfirmedStep.Wait, "one person leaving and joining again is not two");

    [Theory]
    [InlineData(10, 0)]
    [InlineData(0, 10)]
    [InlineData(10, 1)]
    [InlineData(3, 12)]
    public void A_group_of_the_minimum_joins_or_leaves_together(int joined, int left) =>
        ConfirmedRules.StepOf(joined, left, Ten).ShouldBe(ConfirmedStep.CountEveryone);

    [Theory]
    [InlineData(9, 100, null)]
    [InlineData(10, 100, 10)]
    [InlineData(91, 100, null)]
    [InlineData(90, 100, 90)]
    [InlineData(100, 100, 100)]
    [InlineData(null, 100, null)]
    public void A_sides_confirmed_persons_are_shown_only_when_they_and_the_rest_are_enough(int? confirmed, int total, int? shown) =>
        ConfirmedRules.Shown(confirmed, total, Ten).ShouldBe(shown);

    [Fact]
    public void A_number_older_than_the_total_beside_it_is_not_shown_when_it_no_longer_fits() =>
        ConfirmedRules.Shown(100, 99, Ten).ShouldBeNull();

    [Fact]
    public void Each_side_is_judged_alone()
    {
        var counts = ConfirmedRules.Beside(new SideCounts(6800, 6150, 4280, 3900), 412, 4275, Ten);

        (counts.ForConfirmed, counts.AgainstConfirmed).ShouldBe((412, null));
        (counts.For, counts.Against).ShouldBe((6800, 4280));
    }
}
