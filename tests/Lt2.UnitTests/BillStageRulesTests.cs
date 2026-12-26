using Lt2.Web.Client.Parliament;

namespace Lt2.UnitTests;

/// <summary>Design 8.12.1 (owner, 2026-12-26): a stage without a result is ahead, or its vote is missing from the open data.</summary>
public sealed class BillStageRulesTests
{
    private static string[] Of(string stages) => stages.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    [Theory]
    [InlineData("consideration", "presentation")]
    [InlineData("adoption", "presentation consideration")]
    [InlineData("presentation adoption", "consideration")]
    [InlineData("", "")]
    [InlineData("presentation", "")]
    [InlineData("presentation consideration adoption", "")]
    public void A_stage_without_a_result_is_missing_only_when_a_later_stage_has_one(string voted, string missing) =>
        new[] { "presentation", "consideration", "adoption" }.Where(s => BillStageRules.IsMissing(s, Of(voted))).ShouldBe(Of(missing));

    [Theory]
    [InlineData("", "presentation")]
    [InlineData("presentation", "consideration")]
    [InlineData("consideration", "adoption")]
    [InlineData("adoption", null)]
    public void A_planned_date_without_a_named_stage_is_for_the_first_stage_ahead_never_for_a_missing_one(string voted, string? planned) =>
        BillStageRules.Planned(null, Of(voted)).ShouldBe(planned);

    [Theory]
    [InlineData("adoption", "consideration", "adoption")]
    [InlineData("presentation", "consideration", "presentation")]
    [InlineData("consideration", "consideration", null)]
    public void A_planned_date_is_for_the_stage_the_agenda_names_unless_it_has_a_result(string named, string voted, string? planned) =>
        BillStageRules.Planned(named, Of(voted)).ShouldBe(planned);
}
