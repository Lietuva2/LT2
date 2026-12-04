using Lt2.Parliament.Domain;

namespace Lt2.UnitTests;

/// <summary>Design 8.32.1: which of the open data's events are committee sittings, and of which committees.</summary>
public sealed class CommitteeSittingRulesTests
{
    private static readonly Guid Budget = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Social = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Foreign = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly Guid European = Guid.Parse("00000000-0000-0000-0000-000000000004");

    private static readonly CommitteeName[] Committees =
    [
        new(Budget, "Biudžeto ir finansų komitetas"),
        new(Social, "Socialinių reikalų ir darbo komitetas"),
        new(Foreign, "Užsienio reikalų komitetas"),
        new(European, "Europos reikalų komitetas"),
    ];

    [Fact]
    public void A_committees_sitting_is_its_name_in_the_genitive_with_posedis()
    {
        var match = CommitteeSittingRules.Match("Biudžeto ir finansų komiteto posėdis", Committees).ShouldNotBeNull();
        match.Committees.ShouldBe([Budget]);
        match.Closed.ShouldBeFalse();
        match.Remote.ShouldBeFalse();
        match.Extraordinary.ShouldBeFalse();
    }

    [Fact]
    public void A_joint_closed_sitting_is_each_named_committees_and_closed()
    {
        var match = CommitteeSittingRules.Match("Bendras uždaras Europos reikalų komiteto ir Užsienio reikalų komiteto posėdis", Committees)
            .ShouldNotBeNull();
        match.Committees.ShouldBe([Foreign, European], ignoreOrder: true);
        match.Closed.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Socialinių reikalų ir darbo komiteto posėdis (nuotoliniu būdu)", false, true, false)]
    [InlineData("Biudžeto ir finansų komiteto neeilinis posėdis", false, false, true)]
    [InlineData("Biudžeto  ir finansų KOMITETO uždaras posėdis", true, false, false)]
    public void The_marks_are_read_from_the_title(string title, bool closed, bool remote, bool extraordinary)
    {
        var match = CommitteeSittingRules.Match(title, Committees).ShouldNotBeNull();
        (match.Closed, match.Remote, match.Extraordinary).ShouldBe((closed, remote, extraordinary));
    }

    [Theory]
    [InlineData("Socialinių reikalų ir darbo komiteto klausymai")]
    [InlineData("Biudžeto ir finansų komiteto pirmininko spaudos konferencija")]
    [InlineData("Antikorupcijos komisijos posėdis")]
    [InlineData("Biudžeto ir finansų komiteto Mokesčių pakomitečio posėdis")]
    [InlineData("Kultūros komiteto posėdis")]
    public void Hearings_press_events_commissions_subcommittees_and_unknown_committees_are_no_sitting(string title) =>
        CommitteeSittingRules.Match(title, Committees).ShouldBeNull();

    [Fact]
    public void A_name_is_not_found_inside_a_longer_word()
    {
        CommitteeSittingRules.Match("Neužsienio reikalų komiteto posėdis", Committees).ShouldBeNull();
    }

    [Theory]
    [InlineData("Biudžeto ir finansų komitetas", "Biudžeto ir finansų komiteto")]
    [InlineData("Ateities komitetas ", "Ateities komiteto")]
    [InlineData("Antikorupcijos komisija", null)]
    public void The_genitive_turns_the_last_word(string name, string? genitive) =>
        CommitteeSittingRules.GenitiveOf(name).ShouldBe(genitive);

    [Theory]
    [InlineData("Seimo I rūmai, 315 kab.", "", "Seimo I rūmai, 315 kab.")]
    [InlineData("Seimo I rūmai", "III r. 2 a.", "Seimo I rūmai, III r. 2 a.")]
    [InlineData(null, " ", null)]
    public void The_room_joins_the_place_and_the_description(string? place, string? description, string? room) =>
        CommitteeSittingRules.Room(place, description).ShouldBe(room);
}
