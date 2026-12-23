using System.Net;
using System.Net.Http.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 7.2 (owner, 2026-12-01): a vote on a group of items ("Klausimų grupė") is on every bill of the group. Each test
/// invents, in 1999, three bills voted on together after presentation and then adopted together, the first of them the
/// votes' main bill, as the import stores such votes: the main bill on the vote and one <c>vote_bill</c> row for each bill.
/// </summary>
public sealed class GroupVoteTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Title = "Grupinio balsavimo bandomoji pataisa";
    private const long Presentation = 99402001;
    private const long Adoption = 99402002;
    private const string Voter = "bandomasis-grupinis-balsuotojas";
    private static readonly string[] Bills = ["XVP-9881", "XVP-9882", "XVP-9883"];

    public async ValueTask InitializeAsync()
    {
        await RemoveAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) SELECT gen_random_uuid(), n, @title || ' ' || n FROM unnest(@bills) AS n;
            INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result, "for", against, abstain, voted, seats)
            SELECT v.id, (SELECT agenda_item_id FROM parliament.vote WHERE id = 99100101), (SELECT id FROM parliament.bill WHERE number = @main),
                   v.held_at, v.wording, NULL, 'StageResult', v.stage, false, true, 70, 30, 10, 110, 141
            FROM (VALUES (@presentation, timestamptz '1999-03-02 09:41:00+00', 'Pritarta – dėl pritarimo po pateikimo', 'Presentation'),
                         (@adoption, timestamptz '1999-03-16 09:41:00+00', 'Pritarta – dėl priėmimo', 'Adoption')) AS v(id, held_at, wording, stage);
            INSERT INTO parliament.vote_bill (vote_id, bill_id)
            SELECT v.id, b.id FROM parliament.bill b, (VALUES (@presentation), (@adoption)) AS v(id) WHERE b.number = ANY(@bills);
            INSERT INTO parliament.person (id, seimas_person_id, first_name, last_name, slug, gender)
            VALUES (gen_random_uuid(), 99402100, 'Vardas', 'Grupinis', @voter, NULL);
            INSERT INTO parliament.mandate (id, person_id, term_id, "from", "to")
            SELECT gen_random_uuid(), id, (SELECT s.term_id FROM parliament.vote v JOIN parliament.agenda_item i ON i.id = v.agenda_item_id
                                           JOIN parliament.sitting t ON t.id = i.sitting_id JOIN parliament.session s ON s.id = t.session_id WHERE v.id = 99100101),
                   date '1999-03-01', date '1999-03-31'
            FROM parliament.person WHERE slug = @voter;
            INSERT INTO parliament.ballot (vote_id, person_id, faction_label, faction_id, choice)
            SELECT v.id, (SELECT id FROM parliament.person WHERE slug = @voter), NULL, NULL, 'For' FROM (VALUES (@presentation), (@adoption)) AS v(id);
            """,
            ("title", Title), ("bills", Bills), ("main", Bills[0]), ("presentation", Presentation), ("adoption", Adoption), ("voter", Voter));

        // The bills came in by SQL, not by an import: their search cards are made as the worker would after one (design 8.12.5).
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await RemoveAsync();

    private async Task RemoveAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id BETWEEN 99402000 AND 99402999");
        await Database.ExecuteAsync(
            "DELETE FROM parliament.mandate WHERE person_id IN (SELECT id FROM parliament.person WHERE slug = @voter); DELETE FROM parliament.person WHERE slug = @voter",
            ("voter", Voter));
        await Database.DeleteBillsAsync("XVP-988%");
    }

    private async Task<T> GetAsync<T>(string url)
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(url);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Theory]
    [InlineData("XVP-9881")]
    [InlineData("XVP-9882")]
    [InlineData("XVP-9883")]
    public async Task Each_bill_of_the_group_lists_the_groups_votes_as_its_own(string number)
    {
        var bill = await GetAsync<BillResponse>(ParliamentRoutes.BillByNumber(number));

        bill.Votes.Select(v => (v.Vote.Id, v.Vote.Stage, v.Vote.Bill!.Number)).ShouldBe(
        [
            (Presentation, "presentation", number),
            (Adoption, "adoption", number),
        ]);
    }

    [Fact]
    public async Task The_vote_names_every_bill_of_the_group_its_main_bill_first()
    {
        var vote = await GetAsync<VoteResponse>(ParliamentRoutes.VoteById(Presentation));

        vote.Summary.Vote.Bill!.Number.ShouldBe("XVP-9881");
        vote.Bills.ShouldNotBeNull().Select(b => b.Number).ShouldBe(Bills);

        using var browser = NewBrowser();
        var page = await browser.Client.GetStringAsync("/seimas/balsavimai/" + Presentation);
        page.ShouldContain("id=\"vote-bills\"");
        foreach (var number in Bills)
        {
            page.ShouldContain($"href=\"/seimas/{number}\"");
        }
    }

    [Fact]
    public async Task A_list_by_vote_names_the_main_bill_and_counts_the_groups_other_bills()
    {
        var votes = await GetAsync<MpVotesResponse>(ParliamentRoutes.MpVotesBySlug(Voter));

        votes.Items.Select(v => (v.Vote.Id, v.Vote.Bill!.Number, v.Vote.OtherBills)).ShouldBe(
        [
            (Adoption, "XVP-9881", 2),
            (Presentation, "XVP-9881", 2),
        ]);

        using var browser = NewBrowser();
        var page = WebUtility.HtmlDecode(await browser.Client.GetStringAsync($"/p/{Voter}/balsavimai"));
        page.ShouldContain("XVP-9881 · +2 projektai");
    }

    /// <summary>Design 8.18: one bill must be both found by the search and marked, not one of the group found and another marked.</summary>
    [Fact]
    public async Task The_marked_votes_of_a_search_are_on_a_bill_it_finds_and_the_row_names_the_marked_bill()
    {
        try
        {
            await Database.ExecuteAsync(
                "INSERT INTO appeals.bill_record (id, bill_number, description, description_source, status, opened_at, published_at, sending, threshold_set_by, changed_at, broad_interest, broad_interest_by) VALUES (gen_random_uuid(), 'XVP-9882', 'Aprašymas.', 'moderator', 'open', now(), now(), 'automatic', 'default', now(), true, 'ai')");
            var votes = ParliamentRoutes.MpVotesBySlug(Voter) + "?broadInterest=true&q=";

            var unmarked = await GetAsync<MpVotesResponse>(votes + "XVP-9881");
            (unmarked.Total, unmarked.BroadInterestTotal, unmarked.AllTotal).ShouldBe((0, 0, 2));
            unmarked.Items.ShouldBeEmpty();

            var marked = await GetAsync<MpVotesResponse>(votes + "XVP-9882");
            (marked.Total, marked.BroadInterestTotal, marked.AllTotal).ShouldBe((2, 2, 2));
            marked.Items.Select(v => (v.Vote.Id, v.Vote.Bill!.Number, v.Vote.Bill.BroadInterest)).ShouldBe([(Adoption, "XVP-9881", false), (Presentation, "XVP-9881", false)]);
            marked.Items.ShouldAllBe(v => v.Vote.MarkedBills!.Single() == "XVP-9882");

            // Without a search the group's votes are among the marked ones, by whichever of their bills is.
            (await GetAsync<MpVotesResponse>(ParliamentRoutes.MpVotesBySlug(Voter) + "?broadInterest=true")).Total.ShouldBe(2);

            using var browser = NewBrowser();
            var page = WebUtility.HtmlDecode(await browser.Client.GetStringAsync($"/p/{Voter}/balsavimai?q=XVP-9882&aktualus=taip"));
            System.Text.RegularExpressions.Regex.Count(page, "data-broad-interest>Aktualus daugeliui: <span class=\"num\">XVP-9882</span>").ShouldBe(2);
            (await browser.Client.GetStringAsync($"/p/{Voter}/balsavimai?q=XVP-9881&aktualus=taip")).ShouldNotContain("data-broad-interest");

            // The history has a row for each bill, so its tag is the row's own bill's.
            var rows = await GetAsync<VoteListResponse>(ParliamentRoutes.Votes + "?q=grupinio&until=1999-12-31&broadInterest=true");
            rows.Items.Select(i => (i.Summary.Vote.Bill!.Number, i.Summary.Vote.MarkedBills)).ShouldBe([("XVP-9882", null), ("XVP-9882", null)]);
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM appeals.bill_record WHERE bill_number = 'XVP-9882'");
        }
    }

    [Fact]
    public async Task The_history_lists_a_group_vote_once_for_each_of_its_bills_and_a_search_finds_it_by_any_of_them()
    {
        var all = await GetAsync<VoteListResponse>(ParliamentRoutes.Votes + "?q=grupinio&until=1999-12-31");
        all.Total.ShouldBe(6);
        all.Items.Select(i => (i.Summary.Vote.Id, i.Summary.Vote.Bill!.Number)).ShouldBe(
        [
            (Adoption, "XVP-9881"), (Adoption, "XVP-9882"), (Adoption, "XVP-9883"),
            (Presentation, "XVP-9881"), (Presentation, "XVP-9882"), (Presentation, "XVP-9883"),
        ]);

        var one = await GetAsync<VoteListResponse>(ParliamentRoutes.Votes + "?q=XVP-9883&kind=adoptions&until=1999-12-31");
        one.Items.ShouldHaveSingleItem().Summary.Vote.Bill!.Number.ShouldBe("XVP-9883");
    }

    [Fact]
    public async Task An_adoption_on_a_group_finishes_every_bill_of_the_group()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var catalogue = scope.ServiceProvider.GetRequiredService<IBillCatalogue>();

        var finals = await catalogue.FinalVotesAsync(Bills, CancellationToken.None);
        Bills.ShouldAllBe(b => finals[b].VoteId == Adoption);
        (await catalogue.ActiveAsync(CancellationToken.None)).ShouldNotContain(b => Bills.Contains(b.Number));
        (await catalogue.LatestStageResultsAsync(Bills, CancellationToken.None)).Values.Select(v => (v.BillNumber, v.VoteId))
            .OrderBy(v => v.BillNumber, StringComparer.Ordinal)
            .ShouldBe(Bills.Select(b => (b, Adoption)));
    }
}
