using System.Net;
using System.Text.RegularExpressions;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.12.1 (owner, 2026-12-28): the voting sheet of a bill the Seimas has voted a stage of shows the Seimas's latest stage
/// result under the participants' numbers, without a switch; the page carries no ballot and no seat map, which stand on the
/// vote's own page, one link away.
/// </summary>
public sealed class BillSeimasNumbersTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Empty = "XVP-S0001";

    public async ValueTask InitializeAsync()
    {
        await Database.DeleteBillsAsync(Empty);
        await Database.ExecuteAsync("INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @n, 'Balsavimų neturintis projektas')", ("n", Empty));
    }

    public async ValueTask DisposeAsync() => await Database.DeleteBillsAsync(Empty);

    private async Task<string> PageAsync(string number)
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync("/seimas/" + number);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, number);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    /// <summary>The Seimas's part of the voting sheet; it is the last before the threshold.</summary>
    private static string SeimasPartOf(string html) =>
        html[html.IndexOf("id=\"seimas-numbers\"", StringComparison.Ordinal)..html.IndexOf("id=\"threshold\"", StringComparison.Ordinal)];

    [Fact]
    public async Task The_latest_stage_result_stands_under_the_participants_with_a_link_to_the_votes_page_and_no_ballot()
    {
        var html = await PageAsync(AppealSteps.TaxBill);
        var part = SeimasPartOf(html);

        html.IndexOf("id=\"count-for\"", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("id=\"seimas-numbers\"", StringComparison.Ordinal), "the participants first");
        part.ShouldContain("Seimas · Svarstymas");
        part.ShouldContain("2026-05-19", customMessage: "short, so that the line with the link fits a phone (owner, 2026-12-29)");
        Regex.Matches(part, "<b[^>]*>(\\d+)</b>").Select(m => m.Groups[1].Value).ShouldBe(["74", "44", "10"]);
        part.ShouldContain("<svg class=\"splitbar ");
        part.ShouldContain("<a href=\"/seimas/balsavimai/99100006\" id=\"seimas-vote-page\">Kaip balsavo Seimas</a>");
        Regex.Count(part, "<a [^>]*href=\"/seimas/").ShouldBe(1, "one link, to the top of the vote's page (owner, 2026-12-23)");

        // The page holds no ballot; the MPs it names are those who initiated the bill (design 7.2).
        html.ShouldNotContain("class=\"seatmap\"");
        html = Regex.Replace(html, "<div [^>]*id=\"initiators\".*?</div>", "", RegexOptions.Singleline);
        html.ShouldNotContain("href=\"/p/", customMessage: "no MP's row on the bill's page");
        html.ShouldNotContain("Jonas Petraitis");
    }

    [Fact]
    public async Task A_stage_approved_by_consensus_says_so_without_numbers()
    {
        var part = SeimasPartOf(await PageAsync(AppealSteps.SecondBill));

        part.ShouldContain("bendru sutarimu");
        part.ShouldNotContain("side-counts");
        part.ShouldNotContain("splitbar");
        part.ShouldContain("id=\"seimas-vote-page\"");
    }

    [Fact]
    public async Task A_bill_the_Seimas_has_not_voted_has_only_the_participants_numbers()
    {
        var html = await PageAsync(Empty);

        html.ShouldContain("id=\"h-sides\">Ko prašote Seimo narių?</h2>");
        html.ShouldContain("id=\"count-for\"");
        html.ShouldContain("id=\"not-a-poll\"");
        html.ShouldNotContain("id=\"seimas-numbers\"");
    }

    [Fact]
    public async Task The_vote_page_still_draws_its_seat_map_on_the_server()
    {
        using var browser = NewBrowser();
        var html = WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/seimas/balsavimai/99100006"));

        html.ShouldContain("<svg class=\"seatmap\"");
        Regex.Count(html, "<rect [^>]*class=\"seat ").ShouldBeGreaterThan(0);
    }
}
