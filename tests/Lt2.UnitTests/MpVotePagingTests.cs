using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Client;
using Lt2.Web.Client.Parliament;

namespace Lt2.UnitTests;

/// <summary>
/// Design 7.3, 8.18: an MP's votes, filtered and grown as the history of votes is: the state in the address with fallbacks,
/// and where the ballot's links, "Rodyti daugiau" and "Ankstesni balsavimai" lead.
/// </summary>
public sealed class MpVotePagingTests
{
    private const string Slug = "jonas-petraitis";

    private static readonly MpVoteState Plain = MpVotePaging.Read(null, null, null, null, null);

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
        Plain.ShouldBe(new MpVoteState(null, "visi", null, null, 50));
        Plain.ApiKind.ShouldBe(VoteListQuery.All);
        Plain.Filtered.ShouldBeFalse();
        MpVotePaging.Address(Slug, Plain).ShouldBe("/p/jonas-petraitis/balsavimai");
    }

    [Theory]
    [InlineData("visi", VoteListQuery.All)]
    [InlineData("etapai", VoteListQuery.StageResults)]
    [InlineData("priemimai", VoteListQuery.Adoptions)]
    public void Each_choice_of_the_dropdown_asks_the_api_for_its_kind(string kindSlug, string kind) =>
        MpVotePaging.Read(null, kindSlug, null, null, null).ApiKind.ShouldBe(kind);

    [Theory]
    [InlineData("uz", "for")]
    [InlineData("pries", "against")]
    [InlineData("susilaike", "abstain")]
    [InlineData("nebalsavo", "did-not-vote")]
    public void Each_ballot_link_asks_the_api_for_its_choice(string slug, string choice)
    {
        var state = MpVotePaging.Read(null, null, slug, null, null);

        state.Choice.ShouldBe(choice);
        state.Filtered.ShouldBeTrue();
        MpVotePaging.Address(Slug, state).ShouldBe("/p/jonas-petraitis/balsavimai?balsas=" + slug);
    }

    [Theory]
    [InlineData(null, "nera", "for", "2026-13-01", "abc")]
    [InlineData("  ", "VISI", "UZ", "2026-1-5", "100000")]
    [InlineData("", "<b>", "", "vakar", "-30")]
    [InlineData(null, "", null, "2026-11-13T00:00", "60.5")]
    [InlineData(null, null, null, "", "49")]
    [InlineData(null, null, null, null, "301")]
    public void Unknown_malformed_or_oversized_values_fall_back_to_the_defaults(string? q, string? kindSlug, string? ballot, string? until, string? show) =>
        MpVotePaging.Read(q, kindSlug, ballot, until, show).ShouldBe(Plain);

    [Fact]
    public void The_state_is_read_back_into_the_same_address()
    {
        var state = MpVotePaging.Read(" Žuvininkystės ", "priemimai", "pries", " 2026-05-19 ", "100");

        state.ShouldBe(new MpVoteState("Žuvininkystės", "priemimai", "against", new DateOnly(2026, 5, 19), 100));
        MpVotePaging.Address(Slug, state, "vote-61")
            .ShouldBe("/p/jonas-petraitis/balsavimai?q=%C5%BDuvininkyst%C4%97s&kas=priemimai&balsas=pries&iki=2026-05-19&rodyti=100#vote-61");
    }

    [Fact]
    public void More_adds_50_keeping_the_filters_up_to_300()
    {
        var state = MpVotePaging.Read("pajamu", "etapai", "uz", null, null);

        MpVotePaging.More(Slug, state, 50, 120).ShouldBe("/p/jonas-petraitis/balsavimai?q=pajamu&kas=etapai&balsas=uz&rodyti=100");
        MpVotePaging.More(Slug, state with { Shown = 150 }, 120, 120).ShouldBeNull("every vote found is shown");
        MpVotePaging.More(Slug, Plain with { Shown = 250 }, 250, 1000).ShouldBe("/p/jonas-petraitis/balsavimai?rodyti=300");
        MpVotePaging.More(Slug, Plain with { Shown = 300 }, 300, 1000).ShouldBeNull("a page shows at most 300");
    }

    [Fact]
    public void After_300_older_starts_again_from_the_day_of_the_last_vote_shown_or_the_day_before_when_all_are_on_one_day()
    {
        var votes = Votes(300, 7);
        var lastDay = Display.DayOf(votes[^1].Vote.HeldAt);
        var state = MpVotePaging.Read(null, null, "nebalsavo", null, "300");

        MpVotePaging.Older(Slug, state, votes, 301).ShouldBe($"/p/jonas-petraitis/balsavimai?balsas=nebalsavo&iki={Display.Day(lastDay)}#mp-votes");
        MpVotePaging.Older(Slug, state, votes, 300).ShouldBeNull("nothing older");
        MpVotePaging.Older(Slug, state with { Shown = 250 }, votes.Take(250).ToList(), 400).ShouldBeNull("more is offered first");
        MpVotePaging.Older(Slug, state, Votes(300, 400), 500).ShouldBe("/p/jonas-petraitis/balsavimai?balsas=nebalsavo&iki=2026-11-12#mp-votes");
    }
}
