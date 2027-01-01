using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Client.Appeals;

namespace Lt2.UnitTests.Components;

/// <summary>The list to mention from (design 8.33.7, 8.36): who and what it holds first when more is found than it shows.</summary>
public sealed class MentionChoicesTests
{
    [Theory]
    [InlineData(140, 0, 20, 0)]
    [InlineData(140, 3, 17, 3)]
    [InlineData(140, 60, 10, 10)]
    [InlineData(2, 60, 2, 18)]
    [InlineData(4, 3, 4, 3)]
    public void Mps_stand_before_the_proposals_and_neither_hides_the_other(int mps, int proposals, int shownMps, int shownProposals)
    {
        var found = Mps(mps).Concat(Enumerable.Range(0, proposals).Select(n =>
            new MentionChoice($"p{n}", MentionGroup.Considered, "Pasiūlymas", "", "") { Proposal = new(Guid.NewGuid(), "Pasiūlymas", [], null) })).ToList();

        var first = MentionChoices.First(found);

        first.TakeWhile(c => c.Mp is not null).Count().ShouldBe(shownMps);
        first.SkipWhile(c => c.Mp is not null).Count(c => c.Proposal is not null).ShouldBe(shownProposals);
    }

    [Theory]
    [InlineData(140, 12, 60, 7, 7, 6)]
    [InlineData(140, 2, 0, 18, 2, 0)]
    [InlineData(1, 3, 60, 1, 3, 16)]
    public void Members_have_places_of_their_own_between_them(int mps, int members, int proposals, int shownMps, int shownMembers, int shownProposals)
    {
        var people = MentionChoices.Of(new BillPeopleResponse(Enumerable.Range(0, members).Select(n => new BillPersonResponse($"id{n}", $"Dalyvis {n}", null)).ToList()), MentionGroup.OnBill);
        var found = Mps(mps).Concat(people).Concat(Enumerable.Range(0, proposals).Select(n =>
            new MentionChoice($"p{n}", MentionGroup.Considered, "Pasiūlymas", "", "") { Proposal = new(Guid.NewGuid(), "Pasiūlymas", [], null) })).ToList();

        var first = MentionChoices.First(found);

        (first.Count(c => c.Mp is not null), first.Count(c => c.Member is not null), first.Count(c => c.Proposal is not null)).ShouldBe((shownMps, shownMembers, shownProposals));
        first.Select(c => c.Mp is not null ? 0 : c.Member is not null ? 1 : 2).ShouldBeInOrder();
    }

    [Fact]
    public void An_mp_is_found_by_a_part_of_the_name_without_the_letters_marks()
    {
        var mps = MentionChoices.Of(new BillMpsResponse([new("z", "Živilė", "Šarkė", "Mišri frakcija", true), new("o", "Ona", "Jonaitienė", null, false)]));

        MentionChoices.Matching(mps, "sark ziv").ShouldHaveSingleItem().Group.ShouldBe(MentionGroup.Initiators);
        MentionChoices.Matching(mps, "misri").ShouldBeEmpty("the faction is not a name");
        MentionChoices.Matching(mps, "").Count.ShouldBe(2);
    }

    private static IEnumerable<MentionChoice> Mps(int count) =>
        MentionChoices.Of(new BillMpsResponse(Enumerable.Range(0, count).Select(n => new BillMpResponse($"mp{n}", "Vardas", $"Pavardė{n}", null, false)).ToList()));
}
