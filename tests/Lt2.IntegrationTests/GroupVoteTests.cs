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
            """,
            ("title", Title), ("bills", Bills), ("main", Bills[0]), ("presentation", Presentation), ("adoption", Adoption));

        // The bills came in by SQL, not by an import: their search cards are made as the worker would after one (design 8.12.5).
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await RemoveAsync();

    private async Task RemoveAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id BETWEEN 99402000 AND 99402999");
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
