using System.Net;
using System.Net.Http.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 7.2, 8.12.1 (owner, 2026-12-07) over HTTP: a bill lists the bills the Seimas considers together with it. Each test
/// invents, in a sitting of the seed, four bills: three are sub-items of one agenda item ("1 -  4. 1." to "1 -  4. 3."), the
/// fourth a sub-item of another; and a fifth bill shares a vote on a group of items with the first.
/// </summary>
public sealed class TogetherTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Title = "Kartu svarstoma bandomoji pataisa";
    private const long Vote = 99403001;
    private static readonly string[] Bills = ["XVP-9871", "XVP-9872", "XVP-9873", "XVP-9874", "XVP-9875"];

    public async ValueTask InitializeAsync()
    {
        await RemoveAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) SELECT gen_random_uuid(), n, @title || ' ' || n FROM unnest(@bills) AS n;
            INSERT INTO parliament.agenda_item (id, sitting_id, bill_id, number, title, stage, position, listed)
            SELECT i.id, (SELECT a.sitting_id FROM parliament.vote v JOIN parliament.agenda_item a ON a.id = v.agenda_item_id WHERE v.id = 99100101),
                   (SELECT id FROM parliament.bill WHERE number = i.bill), i.number, @title, 'Svarstymas', NULL, true
            FROM (VALUES (99403101, '1 -  4. 1.', 'XVP-9871'), (99403102, '1 -  4. 2.', 'XVP-9872'), (99403103, '1 -  4. 3.', 'XVP-9873'),
                         (99403104, '1 -  5. 1.', 'XVP-9874')) AS i(id, number, bill);
            INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result, "for", against, abstain, voted, seats)
            VALUES (@vote, 99403101, (SELECT id FROM parliament.bill WHERE number = 'XVP-9871'), timestamptz '1999-03-02 09:41:00+00',
                    'Pritarta – dėl pritarimo po pateikimo', NULL, 'StageResult', 'Presentation', true, true, 0, 0, 0, 0, 141);
            INSERT INTO parliament.vote_bill (vote_id, bill_id)
            SELECT @vote, id FROM parliament.bill WHERE number IN ('XVP-9871', 'XVP-9875');
            """,
            ("title", Title), ("bills", Bills), ("vote", Vote));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await RemoveAsync();

    private async Task RemoveAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id BETWEEN 99403000 AND 99403099");
        await Database.ExecuteAsync("DELETE FROM parliament.agenda_item WHERE id BETWEEN 99403100 AND 99403199");
        await Database.DeleteBillsAsync("XVP-987%");
    }

    private async Task<BillResponse> BillAsync(string number)
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(ParliamentRoutes.BillByNumber(number));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<BillResponse>())!;
    }

    [Fact]
    public async Task A_bill_is_together_with_the_other_sub_items_of_its_agenda_item_and_the_other_bills_of_its_votes()
    {
        (await BillAsync("XVP-9871")).Together.Select(b => (b.Number, b.Title)).ShouldBe(
        [
            ("XVP-9872", Title + " XVP-9872"),
            ("XVP-9873", Title + " XVP-9873"),
            ("XVP-9875", Title + " XVP-9875"),
        ]);
        (await BillAsync("XVP-9872")).Together.Select(b => b.Number).ShouldBe(["XVP-9871", "XVP-9873"]);
        (await BillAsync("XVP-9875")).Together.Select(b => b.Number).ShouldBe(["XVP-9871"]);
    }

    [Fact]
    public async Task A_bill_alone_under_its_agenda_item_lists_none()
    {
        (await BillAsync("XVP-9874")).Together.ShouldBeEmpty();

        using var browser = NewBrowser();
        (await browser.Client.GetStringAsync("/seimas/XVP-9874")).ShouldNotContain("id=\"together\"");
    }

    /// <summary>Owner, 2026-12-28: the list opens on a press and its line says how many; a single bill stands in the line itself.</summary>
    [Fact]
    public async Task The_bills_page_links_the_bills_considered_together()
    {
        using var browser = NewBrowser();
        var page = WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/seimas/XVP-9872"));

        page.ShouldContain("id=\"together\"");
        page.ShouldContain("<details class=\"more stack stack--tight small\" id=\"together\">", customMessage: "closed at first");
        page.ShouldContain(">Seime svarstoma kartu su 2 projektais</summary>");
        page.ShouldContain("href=\"/seimas/XVP-9871\"");
        page.ShouldContain("href=\"/seimas/XVP-9873\"");

        page = WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/seimas/XVP-9875"));
        page.ShouldContain("<p class=\"small\" id=\"together\">Seime svarstoma kartu su: <a href=\"/seimas/XVP-9871\">XVP-9871</a> · ");
    }
}
