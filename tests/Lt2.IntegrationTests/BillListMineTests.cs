using System.Net;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.12.5, "Tik mano" (owner, 2026-12-04): a member's filter of the bills list like the others, combined with the search
/// and the other filters, in the same rows. Only the member's own answer holds it (never cached); a visitor is refused it on the
/// API and has no box on the page, where <c>mano=taip</c> is ignored.
/// </summary>
public sealed partial class BillListMineTests(DatabaseFixture database) : ApiTest(database)
{
    [GeneratedRegex("<li class=\"tl-item\" id=\"bill-([^\"]+)\"")]
    private static partial Regex Row();

    private static List<string> Rows(string html) => Row().Matches(html).Select(m => m.Groups[1].Value).ToList();

    [Fact]
    public async Task Tik_mano_keeps_only_the_members_followed_bills_with_the_other_filters_and_only_in_their_own_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(AppealSteps.SecondBill);
        await member.FollowBillAsync(AppealSteps.ThirdBill);

        using var answer = await member.Client.GetAsync(AppealRoutes.AppealsList(null, false, false, null, limit: BillListLimits.Max, mine: true), ct);
        answer.StatusCode.ShouldBe(HttpStatusCode.OK);
        answer.Headers.CacheControl!.NoStore.ShouldBeTrue("the member's own answer is never kept");
        answer.Headers.ETag.ShouldBeNull();
        var mine = await member.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null, limit: BillListLimits.Max, mine: true));
        mine.Items.Select(i => i.Bill.Number).ShouldBe([AppealSteps.SecondBill, AppealSteps.ThirdBill], ignoreOrder: true);
        mine.Total.ShouldBe(2);

        // It combines with the search as any filter does.
        var searched = await member.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(AppealSteps.ThirdBill, false, false, null, mine: true));
        searched.Items.Select(i => i.Bill.Number).ShouldBe([AppealSteps.ThirdBill]);
        (await member.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(AppealSteps.TaxBill, false, false, null, mine: true))).Items.ShouldBeEmpty();

        // Another member's "Tik mano" is their own; a visitor has none.
        var (other, _) = await Factory.MemberAsync();
        using var _o = other;
        (await other.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null, mine: true))).Items.ShouldBeEmpty();
        using var visitor = NewBrowser();
        using var refused = await visitor.Client.GetAsync(AppealRoutes.AppealsList(null, false, false, null, mine: true), ct);
        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_page_lists_the_members_bills_in_the_same_rows_and_a_visitor_gets_the_whole_list()
    {
        var ct = TestContext.Current.CancellationToken;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(AppealSteps.SecondBill);

        using var page = await member.Client.GetAsync("/projektai?mano=taip", ct);
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        page.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync(ct));
        Rows(html).ShouldBe([AppealSteps.SecondBill]);
        html.ShouldContain("<b aria-current=\"page\" id=\"interest-mine\">Mano <span class=\"num\">1</span></b>");
        html.ShouldContain("<a href=\"/projektai\" id=\"to-all\">Visi svarstomi projektai: ");
        html.ShouldContain("<input type=\"hidden\" name=\"mano\" value=\"taip\"", customMessage: "a search stays in \"Mano\"");
        html.ShouldNotContain("id=\"bill-clear\"", customMessage: "it is no filter to clear");
        html.ShouldContain("href=\"/projektai?rikiuoti=data&mano=taip\" id=\"sort-data\"", customMessage: "an order keeps it");

        var searched = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/projektai?q=" + AppealSteps.TaxBill + "&mano=taip", ct));
        Rows(searched).ShouldBeEmpty();
        searched.ShouldContain("id=\"no-appeals\"");
        searched.ShouldContain("href=\"/projektai?mano=taip\" id=\"bill-clear\">Išvalyti</a>");

        // Elsewhere the member's list is everyone's, with the way to their own.
        var all = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/projektai", ct));
        Rows(all).Count.ShouldBeGreaterThan(1);
        all.ShouldContain("<a href=\"/projektai?mano=taip\" id=\"interest-mine\">Mano <span class=\"num\">1</span></a>", customMessage: "its number stays in every part (owner, 2026-12-30)");
        WebUtility.HtmlDecode(await member.Client.GetStringAsync("/projektai?q=" + AppealSteps.TaxBill, ct))
            .ShouldContain($"<a href=\"/projektai?q={AppealSteps.TaxBill}&mano=taip\" id=\"interest-mine\">Mano <span class=\"num\">0</span></a>", customMessage: "of what the same search finds");
        AppealPageTests.HintOf(all, "page-what").Answer.ShouldNotContain("\n", customMessage: "nothing marked: the list shows everything, which needs no explanation");
        WebUtility.HtmlDecode(await member.Client.GetStringAsync("/projektai/uzdaryti?mano=taip", ct)).ShouldContain("Čia dar nėra jūsų sekamų projektų.");

        // Owner, 2026-12-29: "Mano" alone does not name what the other view holds; with a search or another filter it does, of the member's own.
        async Task<string> Closed(string query) => WebUtility.HtmlDecode(await member.Client.GetStringAsync("/projektai/uzdaryti?" + query, ct));
        (await Closed("mano=taip")).ShouldNotContain("id=\"other-active\"");
        (await Closed("mano=taip&q=" + AppealSteps.SecondBill))
            .ShouldContain($"<a href=\"/projektai?q={AppealSteps.SecondBill}&mano=taip\">Rasta tarp svarstomų projektų: 1 →</a>");
        (await member.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null, mine: true))).OtherTotal.ShouldBeNull();
        (await member.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, true, false, null, mine: true))).OtherTotal.ShouldBe(0, "a filter beside it");

        using var visitor = NewBrowser();
        var theirs = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai?mano=taip", ct));
        theirs.ShouldNotContain("id=\"interest-mine\"", customMessage: "a visitor has none of their own");
        Rows(theirs).ShouldBe(Rows(WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai", ct))), "a visitor's mano=taip is ignored");
    }
}
