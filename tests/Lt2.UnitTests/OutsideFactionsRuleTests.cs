using Lt2.Parliament.Import.Parsing;
using Lt2.Parliament.Statistics;

namespace Lt2.UnitTests;

/// <summary>Design 7.3: where a sitting MP of no faction stands today.</summary>
public sealed class OutsideFactionsRuleTests
{
    private const string Mixed = "Mišri Seimo narių grupė";

    private static readonly DateOnly Today = new(2026, 11, 12);

    private static OtherMembership In(string body, BodyKind kind, string role, int from = -10, int? to = null) =>
        new(body, kind, role, Today.AddDays(from), to is { } t ? Today.AddDays(t) : null);

    [Fact]
    public void An_MP_of_the_mixed_group_is_named_by_it_and_not_by_another_group() =>
        OutsideFactionsRule.Place([In("Laikinoji agrogrupė", BodyKind.Group, "Narys"), In(Mixed, BodyKind.Group, "Frakcijos narys")], Today).ShouldBe(Mixed);

    [Theory]
    [InlineData("Seimo Pirmininkas")]
    [InlineData("Seimo Pirmininkė")]
    public void The_Speaker_is_named_by_the_post_before_the_mixed_group(string post) =>
        OutsideFactionsRule.Place([In(Mixed, BodyKind.Group, "Frakcijos narys"), In("Seimo valdyba", BodyKind.Other, post)], Today).ShouldBe(post);

    [Fact]
    public void A_deputy_speaker_is_not_the_Speaker() =>
        OutsideFactionsRule.Place([In("Seimo valdyba", BodyKind.Other, "Seimo Pirmininko pavaduotojas")], Today).ShouldBeNull();

    [Fact]
    public void A_membership_that_ended_or_has_not_begun_names_nothing() =>
        OutsideFactionsRule.Place([In("Seimo valdyba", BodyKind.Other, "Seimo Pirmininkas", to: -1), In(Mixed, BodyKind.Group, "Frakcijos narys", from: 1)], Today).ShouldBeNull();
}
