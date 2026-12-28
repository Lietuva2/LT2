using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Client;
using Lt2.Web.Client.Parliament;

namespace Lt2.UnitTests;

/// <summary>
/// Design 7.3, 8.18: an MP's votes, filtered and grown as the history of votes is: the state in the address with fallbacks,
/// and where the ballot's links, "Rodyti daugiau" and "Ankstesni balsavimai" lead.
/// </summary>
public sealed class MpVoteListTests
{
    private static readonly VoteList List = VoteList.OfMp("jonas-petraitis");

    private static readonly VoteListState Plain = List.Read();

    /// <summary><paramref name="count"/> votes, <paramref name="perDay"/> a day, newest first, from 2026-11-13 back (Vilnius is UTC+2 then).</summary>
    private static List<MpVoteResponse> Votes(int count, int perDay)
    {
        var start = new DateOnly(2026, 11, 13);
        return Enumerable.Range(0, count)
            .Select(i =>
            {
                var d = start.AddDays(-(i / perDay));
                var held = new DateTimeOffset(d.Year, d.Month, d.Day, 18 - i % perDay % 10, 0, 0, TimeSpan.FromHours(2));
                return new MpVoteResponse(new VoteLink(1000 - i, held, "Pritarti", "stage-result", "adoption", false, true, new BillLink("XVP-0412", "Pataisa")), "against", null);
            })
            .ToList();
    }

    [Fact]
    public void The_plain_address_is_every_vote_from_the_latest_50_at_a_time()
    {
        Plain.ShouldBe(new VoteListState(List, null, "visi", null, 50));
        Plain.ApiKind.ShouldBe(VoteListQuery.All);
        Plain.Filtered.ShouldBeFalse();
        Plain.Address().ShouldBe("/p/jonas-petraitis/balsavimai");
    }

    [Theory]
    [InlineData("visi", VoteListQuery.All)]
    [InlineData("etapai", VoteListQuery.StageResults)]
    [InlineData("priemimai", VoteListQuery.Adoptions)]
    public void Each_choice_of_the_dropdown_asks_the_api_for_its_kind(string kindSlug, string kind) =>
        List.Read(kindSlug: kindSlug).ApiKind.ShouldBe(kind);

    [Theory]
    [InlineData("uz", "for")]
    [InlineData("pries", "against")]
    [InlineData("susilaike", "abstain")]
    [InlineData("nebalsavo", "did-not-vote")]
    public void Each_ballot_link_asks_the_api_for_its_choice(string slug, string choice)
    {
        var state = List.Read(ballot: slug);

        state.Choice.ShouldBe(choice);
        state.Filtered.ShouldBeTrue();
        state.Address().ShouldBe("/p/jonas-petraitis/balsavimai?balsas=" + slug);
    }

    [Theory]
    [InlineData(null, "nera", "for", "2026-13-01", "abc")]
    [InlineData("  ", "VISI", "UZ", "2026-1-5", "100000")]
    [InlineData("", "<b>", "", "vakar", "-30")]
    [InlineData(null, "", null, "2026-11-13T00:00", "60.5")]
    [InlineData(null, null, null, "", "49")]
    [InlineData(null, null, null, null, "301")]
    public void Unknown_malformed_or_oversized_values_fall_back_to_the_defaults(string? q, string? kindSlug, string? ballot, string? until, string? show) =>
        List.Read(q, kindSlug, until, show, ballot: ballot).ShouldBe(Plain);

    [Fact]
    public void The_state_is_read_back_into_the_same_address()
    {
        var state = List.Read(" Žuvininkystės ", "priemimai", " 2026-05-19 ", "100", ballot: "pries");

        state.ShouldBe(new VoteListState(List, "Žuvininkystės", "priemimai", new DateOnly(2026, 5, 19), 100, Choice: "against"));
        state.Address("vote-61")
            .ShouldBe("/p/jonas-petraitis/balsavimai?q=%C5%BDuvininkyst%C4%97s&kas=priemimai&balsas=pries&iki=2026-05-19&rodyti=100#vote-61");
    }

    [Fact]
    public void More_adds_50_keeping_the_filters_up_to_300()
    {
        var state = List.Read("pajamu", "etapai", ballot: "uz");

        state.More(50, 120).ShouldBe("/p/jonas-petraitis/balsavimai?q=pajamu&kas=etapai&balsas=uz&rodyti=100");
        (state with { Shown = 150 }).More(120, 120).ShouldBeNull("every vote found is shown");
        (Plain with { Shown = 250 }).More(250, 1000).ShouldBe("/p/jonas-petraitis/balsavimai?rodyti=300");
        (Plain with { Shown = 300 }).More(300, 1000).ShouldBeNull("a page shows at most 300");
    }

    [Fact]
    public void After_300_older_starts_again_from_the_day_of_the_last_vote_shown_or_the_day_before_when_all_are_on_one_day()
    {
        var votes = Votes(300, 7);
        var lastDay = Display.DayOf(votes[^1].Vote.HeldAt);
        var state = List.Read(show: "300", ballot: "nebalsavo");

        state.Older(votes, v => v.Vote.HeldAt, 301).ShouldBe($"/p/jonas-petraitis/balsavimai?balsas=nebalsavo&iki={Display.Day(lastDay)}#mp-votes");
        state.Older(votes, v => v.Vote.HeldAt, 300).ShouldBeNull("nothing older");
        (state with { Shown = 250 }).Older(votes.Take(250).ToList(), v => v.Vote.HeldAt, 400).ShouldBeNull("more is offered first");
        state.Older(Votes(300, 400), v => v.Vote.HeldAt, 500).ShouldBe("/p/jonas-petraitis/balsavimai?balsas=nebalsavo&iki=2026-11-12#mp-votes");
    }
}
