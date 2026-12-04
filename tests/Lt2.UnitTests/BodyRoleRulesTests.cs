using Lt2.Parliament.Domain;

namespace Lt2.UnitTests;

/// <summary>A body's members by role (owner, 2026-12-04): the head first, then the deputies, then the rest.</summary>
public sealed class BodyRoleRulesTests
{
    [Theory]
    [InlineData("Komiteto pirmininkas", 0)]
    [InlineData("Komiteto pirmininkė", 0)]
    [InlineData("Frakcijos seniūnas", 0)]
    [InlineData("Frakcijos seniūnė", 0)]
    [InlineData("Grupės seniūnas", 0)]
    [InlineData("Komiteto pirmininko pavaduotojas", 1)]
    [InlineData("Komiteto pirmininko pavaduotoja", 1)]
    [InlineData("Frakcijos seniūno pavaduotojas", 1)]
    [InlineData("Komiteto narys", 2)]
    [InlineData("Komiteto narė", 2)]
    [InlineData("Frakcijos narys", 2)]
    [InlineData("", 2)]
    public void The_head_goes_first_then_the_deputies_then_the_members(string role, int rank) =>
        BodyRoleRules.Rank(role).ShouldBe(rank);

    [Fact]
    public void Members_sorted_by_rank_put_the_chair_and_deputies_above_the_alphabet()
    {
        string[] roles = ["Komiteto narys", "Komiteto pirmininko pavaduotojas", "Komiteto narė", "Komiteto pirmininkė"];
        roles.OrderBy(BodyRoleRules.Rank).ToArray()
            .ShouldBe(["Komiteto pirmininkė", "Komiteto pirmininko pavaduotojas", "Komiteto narys", "Komiteto narė"]);
    }
}
