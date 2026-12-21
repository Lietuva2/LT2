using Lt2.Parliament.Domain;

namespace Lt2.UnitTests;

/// <summary>Design 8.32.1: which of the listed committee and commission sittings are committee sittings, and of which committees.</summary>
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
        var match = CommitteeSittingRules.Match("Biudžeto ir finansų komiteto posėdis", null, Committees).ShouldNotBeNull();
        match.Committees.ShouldBe([Budget]);
        match.Closed.ShouldBeFalse();
        match.Remote.ShouldBeFalse();
        match.Extraordinary.ShouldBeFalse();
        match.Cancelled.ShouldBeFalse();
    }

    [Fact]
    public void A_sitting_is_the_committees_it_is_listed_under_and_a_joint_one_also_the_other_named_committees()
    {
        CommitteeSittingRules.Match("Komiteto posėdis", Budget, Committees).ShouldNotBeNull().Committees.ShouldBe([Budget]);
        CommitteeSittingRules.Match("Biudžeto ir finansų komiteto ir Socialinių reikalų ir darbo komiteto bendras posėdis", Budget, Committees)
            .ShouldNotBeNull().Committees.ShouldBe([Budget, Social]);
    }

    [Theory]
    [InlineData("Biudžeto ir finansų komiteto posėdis (ATŠAUKTA)")]
    [InlineData("Biudžeto ir finansų komiteto posėdis (atšauktas)2025-10-08")]
    public void A_called_off_sitting_is_marked(string title) =>
        CommitteeSittingRules.Match(title, Budget, Committees).ShouldNotBeNull().Cancelled.ShouldBeTrue();

    [Fact]
    public void A_joint_closed_sitting_is_each_named_committees_and_closed()
    {
        var match = CommitteeSittingRules.Match("Bendras uždaras Europos reikalų komiteto ir Užsienio reikalų komiteto posėdis", null, Committees)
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
        var match = CommitteeSittingRules.Match(title, null, Committees).ShouldNotBeNull();
        (match.Closed, match.Remote, match.Extraordinary).ShouldBe((closed, remote, extraordinary));
    }

    [Theory]
    [InlineData("Socialinių reikalų ir darbo komiteto klausymai")]
    [InlineData("Biudžeto ir finansų komiteto pirmininko spaudos konferencija")]
    [InlineData("Antikorupcijos komisijos posėdis")]
    [InlineData("Biudžeto ir finansų komiteto Mokesčių pakomitečio posėdis")]
    [InlineData("Kultūros komiteto posėdis")]
    public void Hearings_press_events_commissions_subcommittees_and_unknown_committees_are_no_sitting(string title) =>
        CommitteeSittingRules.Match(title, null, Committees).ShouldBeNull();

    [Theory]
    [InlineData("Biudžeto ir finansų komiteto klausymai")]
    [InlineData("Biudžeto ir finansų komiteto darbo grupės pasitarimas")]
    [InlineData("Biudžeto ir finansų komiteto Mokesčių pakomitečio posėdis")]
    public void A_hearing_meeting_or_subcommittee_listed_under_a_committee_is_no_sitting(string title) =>
        CommitteeSittingRules.Match(title, Budget, Committees).ShouldBeNull();

    [Fact]
    public void A_name_is_not_found_inside_a_longer_word()
    {
        CommitteeSittingRules.Match("Neužsienio reikalų komiteto posėdis", null, Committees).ShouldBeNull();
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
    [InlineData("Lietuvos Tarybos salė", "I r. Lietuvos Tarybos salė", "I r. Lietuvos Tarybos salė")]
    [InlineData("315 kab.", "Seimo I rūmai, 315 kab.", "Seimo I rūmai, 315 kab.")]
    [InlineData(null, " ", null)]
    public void The_room_joins_the_room_and_the_place_unless_one_holds_the_other(string? room, string? place, string? joined) =>
        CommitteeSittingRules.Room(room, place).ShouldBe(joined);
}
