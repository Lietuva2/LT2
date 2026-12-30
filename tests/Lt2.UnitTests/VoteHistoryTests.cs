using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Client;
using Lt2.Web.Client.Parliament;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.18: the history of the Seimas's votes, its state in the address with fallbacks, its rows by Vilnius day, and
/// where "Rodyti daugiau" and "Senesni balsavimai" lead.
/// </summary>
public sealed class VoteHistoryTests
{
    private static readonly VoteListState Plain = VoteList.Seimas.Read(null, null, null, null);

    [Fact]
    public void The_link_to_all_says_every_vote_only_when_it_leads_to_every_vote()
    {
        Plain.Whole.ShouldBe(VotesWhole.StageResults);
        VoteList.Seimas.Read(kindSlug: "visi").Whole.ShouldBe(VotesWhole.Every);
        VoteList.OfMp("jonas-petraitis").Read(mine: "taip").Whole.ShouldBe(VotesWhole.Every, "a part of the list is no filter");
        VoteList.Seimas.Read(kindSlug: "priemimai").Whole.ShouldBe(VotesWhole.Found);
        VoteList.Seimas.Read(q: "pajamu", kindSlug: "visi").Whole.ShouldBe(VotesWhole.Found);
        VoteList.Seimas.Read(until: "2026-05-19").Whole.ShouldBe(VotesWhole.Found);
        VoteList.Seimas.Read(committee: "biudzeto-ir-finansu-komitetas").Whole.ShouldBe(VotesWhole.Found);
        VoteList.OfMp("jonas-petraitis").Read(ballot: "pries").Whole.ShouldBe(VotesWhole.Found);
    }

    private static DateTimeOffset HeldAt(VoteListItem vote) => vote.Summary.Vote.HeldAt;

    /// <summary>A vote held at a Vilnius time (in November Vilnius is UTC+2).</summary>
    private static VoteListItem Vote(long id, int year, int month, int day, int hour) =>
        new(new VoteSummaryResponse(
                new VoteLink(id, new DateTimeOffset(year, month, day, hour, 0, 0, TimeSpan.FromHours(2)), "Pritarti", "stage-result", "adoption", false, true, new BillLink("XVP-0412", "Pataisa")),
                new VoteTotalsResponse(70, 30, 10, 110, 141),
                null),
            "Klausimas");

    /// <summary><paramref name="count"/> votes, <paramref name="perDay"/> a day, newest first, from 2026-11-13 back.</summary>
    private static List<VoteListItem> Votes(int count, int perDay)
    {
        var start = new DateOnly(2026, 11, 13);
        return Enumerable.Range(0, count)
            .Select(i => { var d = start.AddDays(-(i / perDay)); return Vote(1000 - i, d.Year, d.Month, d.Day, 18 - i % perDay % 10); })
            .ToList();
    }

    [Fact]
    public void The_plain_address_is_the_stage_results_from_the_latest_vote_30_at_a_time()
    {
        Plain.ShouldBe(new VoteListState(VoteList.Seimas, null, "etapai", null, 30));
        Plain.ApiKind.ShouldBe(VoteListQuery.StageResults);
        Plain.Filtered.ShouldBeFalse();
        Plain.Address().ShouldBe("/seimas/balsavimai");
    }

    [Theory]
    [InlineData("priemimai", VoteListQuery.Adoptions)]
    [InlineData("visi", VoteListQuery.All)]
    [InlineData("etapai", VoteListQuery.StageResults)]
    public void Each_choice_of_the_dropdown_asks_the_api_for_its_kind(string kindSlug, string kind) =>
        VoteList.Seimas.Read(null, kindSlug, null, null).ApiKind.ShouldBe(kind);

    [Theory]
    [InlineData(null, "nera", "2026-13-01", "abc")]
    [InlineData("  ", "VISI", "2026-1-5", "100000")]
    [InlineData("", "<b>", "vakar", "-30")]
    [InlineData(null, "", "2026-11-13T00:00", "60.5")]
    [InlineData(null, null, "", "29")]
    [InlineData(null, null, null, "301")]
    public void Unknown_malformed_or_oversized_values_fall_back_to_the_defaults(string? q, string? kindSlug, string? until, string? show) =>
        VoteList.Seimas.Read(q, kindSlug, until, show).ShouldBe(Plain);

    [Fact]
    public void An_oversized_search_is_no_search() =>
        VoteList.Seimas.Read(new string('a', 101), null, null, null).Query.ShouldBeNull();

    [Fact]
    public void The_state_is_read_back_into_the_same_address()
    {
        var state = VoteList.Seimas.Read(" Žuvininkystės ", "visi", " 2026-05-19 ", "90");

        state.ShouldBe(new VoteListState(VoteList.Seimas, "Žuvininkystės", "visi", new DateOnly(2026, 5, 19), 90));
        state.Filtered.ShouldBeTrue();
        state.Address("vote-61").ShouldBe("/seimas/balsavimai?q=%C5%BDuvininkyst%C4%97s&kas=visi&iki=2026-05-19&rodyti=90#vote-61");
        VoteList.Seimas.Read(null, null, null, "300").Shown.ShouldBe(300);
    }

    [Fact]
    public void The_lists_open_with_the_votes_on_the_marked_bills_until_something_is_searched_or_filtered()
    {
        Plain.Opened.BroadInterest.ShouldBe(true);
        Plain.Opened.Address().ShouldBe("/seimas/balsavimai", "what the list opens with is not in its address");
        VoteList.Seimas.Read("pajamu", null, null, null).Opened.BroadInterest.ShouldBeNull();
        VoteList.Seimas.Read(null, "visi", null, null).Opened.BroadInterest.ShouldBeNull();
        var mine = VoteList.Seimas.Read(null, null, null, null, mine: "taip", broadInterest: "taip").Opened;
        (mine.Mine, mine.BroadInterest, mine.Active, mine.Filtered).ShouldBe((true, null, 0, false), "the member's own votes, marked or not");
        mine.Address().ShouldBe("/seimas/balsavimai?mano=taip");
        VoteList.Seimas.Read(null, null, null, null, broadInterest: "true").ShouldBe(Plain, "only the page's own words");

        VoteList.OfMp("jonas-petraitis").Read(ballot: "uz").Opened.BroadInterest.ShouldBe(true, "the ballot is no filter");
        VoteList.OfMp("jonas-petraitis").Read(kindSlug: "etapai").Opened.BroadInterest.ShouldBeNull();
    }

    [Fact]
    public void Every_vote_or_the_marked_ones_stays_chosen_in_the_address()
    {
        var every = VoteList.Seimas.Read(null, null, null, "80", broadInterest: "visi").Opened;
        (every.BroadInterest, every.Active, every.Filtered).ShouldBe((false, 0, false));
        every.Address().ShouldBe("/seimas/balsavimai?aktualus=visi&rodyti=80");

        var found = VoteList.Seimas.Read("pajamu", null, null, null, broadInterest: "taip").Opened;
        found.Address().ShouldBe("/seimas/balsavimai?q=pajamu&aktualus=taip");
        (found with { BroadInterest = false }).Address().ShouldBe("/seimas/balsavimai?q=pajamu", "a search looks in every vote");

        VoteList.OfMp("jonas-petraitis").Read(ballot: "uz", broadInterest: "visi").Address().ShouldBe("/p/jonas-petraitis/balsavimai?balsas=uz&aktualus=visi");
        VoteList.OfMp("jonas-petraitis").Whole.ShouldBe("/p/jonas-petraitis/balsavimai?aktualus=visi");
    }

    [Fact]
    public void Older_votes_stay_on_the_marked_bills_though_their_day_is_a_filter()
    {
        var votes = Votes(300, 400);

        (Plain.Opened with { Shown = 300 }).Older(votes, HeldAt, 500).ShouldBe("/seimas/balsavimai?iki=2026-11-12&aktualus=taip#votes");
        ((Plain with { BroadInterest = false }).Opened with { Shown = 300 }).Older(votes, HeldAt, 500).ShouldBe("/seimas/balsavimai?iki=2026-11-12#votes");
    }

    [Fact]
    public void Rows_fall_into_vilnius_days_newest_first_each_day_once_and_numbered_through()
    {
        // 23:30 UTC on 12 November is already 13 November in Vilnius.
        var late = new VoteListItem(Vote(1, 2026, 11, 13, 1).Summary with
        {
            Vote = Vote(1, 2026, 11, 13, 1).Summary.Vote with { HeldAt = new DateTimeOffset(2026, 11, 12, 23, 30, 0, TimeSpan.Zero) },
        }, "Klausimas");
        var votes = new List<VoteListItem> { Vote(5, 2026, 11, 13, 15), late, Vote(3, 2026, 11, 12, 18), Vote(2, 2026, 11, 12, 11), Vote(4, 2026, 3, 17, 10) };

        var days = VoteList.Days(votes, HeldAt);

        days.Select(d => d.Day).ShouldBe([new DateOnly(2026, 11, 13), new DateOnly(2026, 11, 12), new DateOnly(2026, 3, 17)]);
        days[0].Rows.Select(r => r.Vote.Summary.Vote.Id).ShouldBe([5L, 1L]);
        days.SelectMany(d => d.Rows).Select(r => r.Number).ShouldBe([1, 2, 3, 4, 5]);
        VoteList.Days(new List<VoteListItem>(), HeldAt).ShouldBeEmpty();
    }

    [Fact]
    public void More_adds_30_landing_on_the_first_row_added_and_keeps_the_rest_of_the_state()
    {
        var state = VoteList.Seimas.Read("pajamu", "visi", "2026-05-19", null);

        state.More(30, 95).ShouldBe("/seimas/balsavimai?q=pajamu&kas=visi&iki=2026-05-19&rodyti=80");
        (state with { Shown = 80 }).More(80, 95).ShouldBe("/seimas/balsavimai?q=pajamu&kas=visi&iki=2026-05-19&rodyti=130");
        (state with { Shown = 130 }).More(95, 95).ShouldBeNull("every vote found is shown");
        Plain.More(30, 30).ShouldBeNull();
        (Plain with { Shown = 285 }).More(285, 1000).ShouldBe("/seimas/balsavimai?rodyti=300", "never beyond 300");
        (Plain with { Shown = 300 }).More(300, 1000).ShouldBeNull("a page shows at most 300");
    }

    [Fact]
    public void After_300_older_starts_again_from_the_day_of_the_last_vote_shown()
    {
        var votes = Votes(300, 7);
        var lastDay = Display.DayOf(votes[^1].Summary.Vote.HeldAt);
        var state = VoteList.Seimas.Read("pajamu", "priemimai", null, "300");

        state.Older(votes, HeldAt, 301).ShouldBe($"/seimas/balsavimai?q=pajamu&kas=priemimai&iki={Display.Day(lastDay)}#votes");
        state.Older(votes, HeldAt, 300).ShouldBeNull("nothing older");
        (state with { Shown = 270 }).Older(votes.Take(270).ToList(), HeldAt, 400).ShouldBeNull("more is offered first");
    }

    [Fact]
    public void When_all_300_fall_on_one_day_older_starts_from_the_day_before()
    {
        var votes = Votes(300, 400);

        (Plain with { Shown = 300 }).Older(votes, HeldAt, 500).ShouldBe("/seimas/balsavimai?iki=2026-11-12#votes");
    }

    [Theory]
    [InlineData("stage-results", "stage-results")]
    [InlineData("adoptions", "adoptions")]
    [InlineData("all", "all")]
    [InlineData(null, "stage-results")]
    [InlineData("ALL", "stage-results")]
    [InlineData("visi", "stage-results")]
    public void The_api_reads_an_unknown_kind_as_the_stage_results(string? kind, string expected) =>
        VoteListQuery.Kind(kind).ShouldBe(expected);

    [Theory]
    [InlineData(null, 30)]
    [InlineData("abc", 30)]
    [InlineData("0", 30)]
    [InlineData("-5", 30)]
    [InlineData("12", 12)]
    [InlineData("300", 300)]
    [InlineData("100000", 300)]
    [InlineData("99999999999999", 30)]
    public void The_api_limit_is_at_least_1_and_at_most_300(string? limit, int expected) =>
        VoteListQuery.Limit(limit).ShouldBe(expected);

    [Theory]
    [InlineData(null, 30, 50)]
    [InlineData(0, 30, 50)]
    [InlineData(-5, 30, 50)]
    [InlineData(12, 12, 12)]
    [InlineData(300, 300, 300)]
    [InlineData(100000, 300, 300)]
    public void A_limit_the_server_passes_is_read_as_the_api_reads_its_text(int? limit, int votes, int mpVotes)
    {
        VoteListQuery.Limit(limit).ShouldBe(votes);
        MpVoteLimits.Of(limit).ShouldBe(mpVotes);
        VoteListQuery.Limit(limit?.ToString(System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(votes);
        MpVoteLimits.Of(limit?.ToString(System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(mpVotes);
    }

    [Fact]
    public void The_api_day_is_yyyy_mm_dd_or_none()
    {
        VoteListQuery.Until("2026-05-19").ShouldBe(new DateOnly(2026, 5, 19));
        VoteListQuery.Until("19.05.2026").ShouldBeNull();
        VoteListQuery.Until(null).ShouldBeNull();
    }
}
