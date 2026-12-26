using System.Net;
using System.Text.RegularExpressions;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.12.1 (owner, 2026-12-26): "Stadijos Seime" says "Nėra duomenų" of a stage whose vote the open data lacks (a later
/// stage has a result), and "dar nebalsuota" only of a stage still ahead.
/// </summary>
public sealed class BillStagesTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9881";
    private const long Vote = 99404001;

    public async ValueTask InitializeAsync()
    {
        await RemoveAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @bill, 'Bandomoji pataisa be pateikimo balsavimo');
            INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result, "for", against, abstain, voted, seats)
            SELECT @vote, agenda_item_id, (SELECT id FROM parliament.bill WHERE number = @bill), timestamptz '1999-03-02 09:41:00+00',
                   'Pritarta – dėl pritarimo po svarstymo', NULL, 'StageResult', 'Consideration', false, true, 66, 0, 12, 78, 141
            FROM parliament.vote WHERE id = 99100101;
            INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT @vote, id FROM parliament.bill WHERE number = @bill;
            """,
            ("bill", Bill), ("vote", Vote));
    }

    public async ValueTask DisposeAsync() => await RemoveAsync();

    private async Task RemoveAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @vote", ("vote", Vote));
        await Database.DeleteBillsAsync(Bill);
    }

    [Fact]
    public async Task A_stage_without_a_result_before_one_voted_on_has_no_data_and_one_after_it_is_not_yet_voted_on()
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync("/seimas/" + Bill);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        var missing = Stage(html, "presentation");
        missing.ShouldContain("Nėra duomenų");
        missing.ShouldNotContain("dar nebalsuota");
        missing.ShouldNotContain("stage--next", customMessage: "behind the bill, not ahead");
        Stage(html, "consideration").ShouldContain("66 : 0");
        var ahead = Stage(html, "adoption");
        ahead.ShouldContain("dar nebalsuota");
        ahead.ShouldContain("stage--next");
    }

    private static string Stage(string html, string stage) =>
        Regex.Match(html, $"<li class=\"stage[^>]*id=\"stage-{stage}\".*?</li>", RegexOptions.Singleline).Value;
}
