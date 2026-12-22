using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Agenda;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Parliament;
using Lt2.Appeals;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Web.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using BillListResponse = Lt2.Api.Contracts.Appeals.BillListResponse;

namespace Lt2.IntegrationTests;

/// <summary>
/// "Aktualus daugeliui" (design 8.13.4) over HTTP and the job, with a fake provider: described bills are judged once, from their
/// public texts only; the marked ones are kept by the filter in the API and on the page and say why; a moderator's decision
/// replaces the AI's and stays; nothing is judged without a provider or with the setting at 0.
/// </summary>
public sealed class BroadInterestTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Reason = "Keistųsi rinkliavos, kurias moka dauguma gyventojų.";
    private static readonly string[] Bills = [AppealSteps.TaxBill, AppealSteps.SecondBill, AppealSteps.ThirdBill];

    /// <summary>The rows' tag; the filter's box and its hint say "Aktualūs daugeliui" and are not it.</summary>
    private const string Tag = "data-broad-interest";

    /// <summary>One row of a list of bills, from its id to the next row's: a row holds no list items of its own.</summary>
    private static string RowOf(string page, string id)
    {
        var start = page.IndexOf($"id=\"{id}\"", StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0, id);
        return page[start..page.IndexOf("</li>", start, StringComparison.Ordinal)];
    }

    private SummaryFactory Server => SummaryFactory.Shared(Database);

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();

        // Records other classes left described are not this class's: judged already, so only its own bills are due.
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET broad_interest = false, broad_interest_by = 'ai' WHERE broad_interest IS NULL");
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET broad_interest_tried_at = NULL");
    }

    public async ValueTask DisposeAsync()
    {
        Server.Assistant.Interesting.Clear();
        await CleanAsync();
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET broad_interest = NULL, broad_interest_by = NULL, broad_interest_reason = NULL, broad_interest_tried_at = NULL");
        GC.SuppressFinalize(this);
    }

    private async Task CleanAsync()
    {
        foreach (var bill in Bills)
        {
            await Database.FreeBillAsync(bill);
        }
    }

    private static async Task<BroadInterestRunResult> RunAsync(Lt2Factory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IBroadInterestRun>().RunAsync(CancellationToken.None);
    }

    private static async Task DescribeAsync(TestBrowser moderator, string bill)
    {
        using var described = await moderator.SendAsync(
            HttpMethod.Put, AppealRoutes.BillDescriptionOf(bill), new ModeratorDescriptionRequest { Description = $"Projektas {bill} keičia tvarką.", PlainTitle = "Keičiama tvarka", Statement = "Bandymas." });
        described.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    private static async Task<string> PageAsync(TestBrowser browser, string path) => WebUtility.HtmlDecode(await browser.Client.GetStringAsync(path));

    private static async Task<HttpStatusCode> SetAsync(TestBrowser browser, string bill, bool marked, string statement)
    {
        using var answer = await browser.SendAsync(HttpMethod.Put, AppealRoutes.BroadInterestOf(bill), new BroadInterestRequest { Marked = marked, Statement = statement });
        return answer.StatusCode;
    }

    private static async Task<IReadOnlyList<string>> ListedAsync(TestBrowser browser, bool closed = false) =>
        (await browser.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, closed, null, limit: 200, broadInterest: true))).Items.Select(i => i.Bill.Number).ToList();

    [Fact]
    public async Task Described_bills_are_judged_once_and_the_marked_ones_are_kept_by_the_filter_and_say_why()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(moderator.Browser, AppealSteps.TaxBill);
        await DescribeAsync(moderator.Browser, AppealSteps.SecondBill);
        Server.Assistant.Interesting[AppealSteps.SecondBill] = Reason;
        var requests = Server.Assistant.Judged.Count;

        (await RunAsync(Server)).ShouldBe(new BroadInterestRunResult("done", Asked: 2, Judged: 2, Marked: 1));

        var sent = Server.Assistant.Judged.Skip(requests).ShouldHaveSingleItem("both bills in one request");
        var bill = sent.Bills.Single(b => b.BillNumber == AppealSteps.SecondBill);
        (bill.BillTitle, bill.PlainTitle, bill.Description).ShouldBe(("Vietinių rinkliavų įstatymo pataisa", "Keičiama tvarka", $"Projektas {AppealSteps.SecondBill} keičia tvarką."));
        (await RunAsync(Server)).ShouldBe(new BroadInterestRunResult("done"), "each bill once");
        (await Database.ScalarAsync<long>(
            "SELECT count(*) FROM audit.event WHERE action = 'bill.interest.judged' AND target = @t AND actor_user_id IS NULL AND actor_role = 'system' AND details->>'marked' = 'true'",
            ("t", "bill:" + AppealSteps.SecondBill))).ShouldBeGreaterThan(0);

        using var visitor = Server.NewBrowser();
        (await ListedAsync(visitor)).ShouldBe([AppealSteps.SecondBill]);
        (await visitor.RecordAsync(AppealSteps.SecondBill)).BroadInterest.ShouldBe(new BroadInterestResponse(Reason, "ai"));
        (await visitor.RecordAsync(AppealSteps.TaxBill)).BroadInterest.ShouldBeNull();

        var list = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai?aktualus=taip&rikiuoti=data"));
        list.ShouldContain($"id=\"bill-{AppealSteps.SecondBill}\"");
        list.ShouldNotContain($"id=\"bill-{AppealSteps.TaxBill}\"");
        list.ShouldContain("<a href=\"/projektai\" id=\"sort-aktyvumas\">", customMessage: "the marked bills are what the page opens with");
        var everything = await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null, limit: 200));
        everything.Items.Where(i => i.BroadInterest).Select(i => i.Bill.Number).ShouldBe([AppealSteps.SecondBill]);
        var whole = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai?rodyti=200&aktualus=visi"));
        RowOf(whole, $"bill-{AppealSteps.SecondBill}").ShouldContain(Tag, customMessage: "the row says it without the filter too");
        RowOf(whole, $"bill-{AppealSteps.TaxBill}").ShouldNotContain(Tag);
        var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + AppealSteps.SecondBill));
        page.ShouldContain("id=\"broad-interest\"");
        page.ShouldContain(Reason);
        page.ShouldContain("Įvertino DI");
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + AppealSteps.TaxBill)).ShouldNotContain("id=\"broad-interest\"");
    }

    [Fact]
    public async Task The_active_bills_open_with_the_marked_ones_and_say_how_many_there_are_in_all()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        using var visitor = Server.NewBrowser();
        await DescribeAsync(moderator.Browser, AppealSteps.TaxBill);
        await DescribeAsync(moderator.Browser, AppealSteps.SecondBill);
        var none = await PageAsync(visitor, "/projektai?rodyti=200");
        none.ShouldNotContain("id=\"interest-switch\"", customMessage: "with no bill marked the list is every bill");
        none.ShouldContain($"id=\"bill-{AppealSteps.TaxBill}\"");

        (await SetAsync(moderator.Browser, AppealSteps.SecondBill, true, Reason)).ShouldBe(HttpStatusCode.NoContent);
        var answer = await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null, broadInterest: true));
        var all = (await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null))).Total;
        (answer.Total, answer.BroadInterestTotal, answer.AllTotal).ShouldBe((1, 1, all));
        (await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, true, null))).AllTotal.ShouldBeNull("the closed tab has no switch");

        var opened = await PageAsync(visitor, "/projektai?rikiuoti=data");
        opened.ShouldContain($"id=\"bill-{AppealSteps.SecondBill}\"");
        opened.ShouldNotContain($"id=\"bill-{AppealSteps.TaxBill}\"");
        opened.ShouldContain("<b aria-current=\"page\" id=\"interest-marked\">Aktualūs daugeliui <span class=\"num\">1</span></b>");
        opened.ShouldContain($"<a href=\"/projektai?rikiuoti=data&aktualus=visi\" id=\"interest-all\">Visi <span class=\"num\">{all}</span></a>");
        opened.ShouldContain($"<a href=\"/projektai?rikiuoti=data&aktualus=visi\" id=\"to-all\">Visi aktyvūs projektai: {all} →</a>");
        opened.ShouldNotContain("id=\"broad-interest\"", customMessage: "the switch stands in the box's place");

        var every = await PageAsync(visitor, "/projektai?aktualus=visi&rodyti=200");
        every.ShouldContain($"id=\"bill-{AppealSteps.TaxBill}\"");
        every.ShouldContain("<a href=\"/projektai\" id=\"interest-marked\">");
        every.ShouldContain("<a href=\"/projektai?rikiuoti=data&aktualus=visi\" id=\"sort-data\">", customMessage: "the orders stay on every bill");
        every.ShouldNotContain("id=\"to-all\"");
    }

    [Fact]
    public async Task A_search_or_a_filter_looks_in_every_active_bill()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        using var visitor = Server.NewBrowser();
        await DescribeAsync(moderator.Browser, AppealSteps.SecondBill);
        (await SetAsync(moderator.Browser, AppealSteps.SecondBill, true, Reason)).ShouldBe(HttpStatusCode.NoContent);

        var found = await PageAsync(visitor, "/projektai?q=XVP-0");
        found.ShouldContain($"id=\"bill-{AppealSteps.TaxBill}\"");
        found.ShouldContain("<a href=\"/projektai?q=XVP-0&aktualus=taip\" id=\"interest-marked\">");
        var marked = await PageAsync(visitor, "/projektai?q=XVP-0&aktualus=taip");
        marked.ShouldNotContain($"id=\"bill-{AppealSteps.TaxBill}\"");
        marked.ShouldContain("<a href=\"/projektai?q=XVP-0\" id=\"interest-all\">");
        (await PageAsync(visitor, "/projektai?q=" + AppealSteps.TaxBill)).ShouldNotContain("id=\"interest-switch\"", customMessage: "nothing marked is found");

        var day = ReasonsToComeSteps.VilniusToday().AddDays(7);
        await Database.PlanAsync(AppealSteps.TaxBill, day, "adoption", position: 1);
        try
        {
            (await PageAsync(visitor, "/projektai?planuojami=taip")).ShouldContain($"id=\"bill-{AppealSteps.TaxBill}\"");
        }
        finally
        {
            await Database.UnplanAsync(AppealSteps.TaxBill);
            ForgetAgenda();
        }
    }

    [Fact]
    public async Task The_other_view_counts_a_search_with_the_filter_its_link_carries()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(moderator.Browser, AppealSteps.SecondBill);
        await DescribeAsync(moderator.Browser, AppealSteps.ThirdBill);
        (await SetAsync(moderator.Browser, AppealSteps.SecondBill, true, Reason)).ShouldBe(HttpStatusCode.NoContent);
        await Database.ExecuteAsync(
            "UPDATE appeals.bill_record SET status = 'closed', closed_at = now(), closed_reason = 'rejected' WHERE bill_number = ANY(@b)",
            ("b", new[] { AppealSteps.SecondBill, AppealSteps.ThirdBill }));

        using var visitor = Server.NewBrowser();
        (await ListedAsync(visitor, closed: true)).ShouldBe([AppealSteps.SecondBill]);
        var finished = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai/uzdaryti?q=XVP-0"));
        RowOf(finished, $"bill-{AppealSteps.SecondBill}").ShouldContain(Tag);
        RowOf(finished, $"bill-{AppealSteps.ThirdBill}").ShouldNotContain(Tag);
        (await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList("XVP-0", false, false, null, broadInterest: true))).OtherTotal.ShouldBe(1);
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai?q=XVP-0&aktualus=taip")).ShouldContain("href=\"/projektai/uzdaryti?q=XVP-0&aktualus=taip\"");
    }

    [Fact]
    public async Task A_moderator_marks_and_unmarks_with_a_reason_and_the_AI_does_not_judge_after()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        using var visitor = Server.NewBrowser();
        (await SetAsync(moderator.Browser, AppealSteps.TaxBill, true, Reason)).ShouldBe(HttpStatusCode.Conflict, "no description, nothing to stand beside");
        await DescribeAsync(moderator.Browser, AppealSteps.TaxBill);
        (await SetAsync(visitor, AppealSteps.TaxBill, true, Reason)).ShouldBe(HttpStatusCode.Unauthorized);
        var (member, _) = await Server.MemberAsync("Giedrė Slapta");
        using var _m = member;
        (await SetAsync(member, AppealSteps.TaxBill, true, Reason)).ShouldBe(HttpStatusCode.Forbidden);
        (await SetAsync(moderator.Browser, AppealSteps.TaxBill, true, " ")).ShouldBe(HttpStatusCode.BadRequest);

        (await SetAsync(moderator.Browser, AppealSteps.TaxBill, true, Reason)).ShouldBe(HttpStatusCode.NoContent);
        (await visitor.RecordAsync(AppealSteps.TaxBill)).BroadInterest.ShouldBe(new BroadInterestResponse(Reason, "moderator"));
        (await moderator.Browser.GetJsonAsync<ModerationBillResponse>(AppealRoutes.ModerationBillOf(AppealSteps.TaxBill))).BroadInterest.ShouldNotBeNull();
        (await SetAsync(moderator.Browser, AppealSteps.TaxBill, true, Reason)).ShouldBe(HttpStatusCode.Conflict, "marked already");

        (await SetAsync(moderator.Browser, AppealSteps.TaxBill, false, "Pakeitimas techninis.")).ShouldBe(HttpStatusCode.NoContent);
        (await visitor.RecordAsync(AppealSteps.TaxBill)).BroadInterest.ShouldBeNull();
        (await ListedAsync(visitor)).ShouldBeEmpty();
        Server.Assistant.Interesting[AppealSteps.TaxBill] = Reason;
        (await RunAsync(Server)).Asked.ShouldBe(0, "the moderator decided");
        (await Database.ScalarAsync<long>("SELECT count(DISTINCT action) FROM audit.event WHERE action IN ('moderation.record.interest', 'moderation.record.uninterest')")).ShouldBe(2);
    }

    [Fact]
    public async Task Removing_the_description_takes_the_AIs_mark_with_it_and_keeps_a_moderators()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(moderator.Browser, AppealSteps.SecondBill);
        await DescribeAsync(moderator.Browser, AppealSteps.TaxBill);
        (await SetAsync(moderator.Browser, AppealSteps.TaxBill, true, Reason)).ShouldBe(HttpStatusCode.NoContent);
        Server.Assistant.Interesting[AppealSteps.SecondBill] = Reason;
        (await RunAsync(Server)).Marked.ShouldBe(1);

        foreach (var bill in new[] { AppealSteps.SecondBill, AppealSteps.TaxBill })
        {
            using var removed = await moderator.Browser.SendAsync(HttpMethod.Post, AppealRoutes.RemoveDescriptionOf(bill), new StatementRequest { Statement = "Netikslus." });
            removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using var visitor = Server.NewBrowser();
        (await ListedAsync(visitor)).ShouldBeEmpty("a bill without a description is not kept: its page has no mark");
        await DescribeAsync(moderator.Browser, AppealSteps.SecondBill);
        await DescribeAsync(moderator.Browser, AppealSteps.TaxBill);
        (await ListedAsync(visitor)).ShouldBe([AppealSteps.TaxBill], "the moderator's decision held");
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET broad_interest_tried_at = now() - interval '25 hours' WHERE bill_number = @n", ("n", AppealSteps.SecondBill));
        (await RunAsync(Server)).ShouldBe(new BroadInterestRunResult("done", Asked: 1, Judged: 1, Marked: 1), "a new text is judged anew");
    }

    [Fact]
    public async Task The_agenda_keeps_only_the_marked_planned_bills_for_a_visitor_too()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(moderator.Browser, AppealSteps.SecondBill);
        (await SetAsync(moderator.Browser, AppealSteps.SecondBill, true, Reason)).ShouldBe(HttpStatusCode.NoContent);
        var day = ReasonsToComeSteps.VilniusToday().AddDays(7);
        await Database.PlanAsync(AppealSteps.SecondBill, day, "adoption", position: 1);
        await Database.PlanAsync(AppealSteps.TaxBill, day, "adoption", position: 2);
        try
        {
            ForgetAgenda();
            using var visitor = Server.NewBrowser();
            var items = (await visitor.GetJsonAsync<AgendaResponse>(AgendaRoutes.Agenda)).Days.Single(d => d.Date == day).Items;
            items.Single(i => i.Number == AppealSteps.SecondBill).BroadInterest.ShouldBeTrue();
            items.Single(i => i.Number == AppealSteps.TaxBill).BroadInterest.ShouldBeFalse();

            string Row(string number) => $"id=\"agenda-{day:yyyy-MM-dd}-{number}\"";
            var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/darbotvarke?aktualus=taip&rikiuoti=seimo"));
            page.ShouldContain("id=\"agenda-broad-interest\" name=\"aktualus\" value=\"taip\" checked");
            page.ShouldContain("id=\"agenda-filters-toggle\">Filtrai (1)</summary>");
            page.ShouldContain(Row(AppealSteps.SecondBill));
            page.ShouldNotContain(Row(AppealSteps.TaxBill));
            page.ShouldContain("<a href=\"/darbotvarke?aktualus=taip\" id=\"sort-aktyvumas\">", customMessage: "the orders keep the filter");
            var whole = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/darbotvarke"));
            RowOf(whole, $"agenda-{day:yyyy-MM-dd}-{AppealSteps.SecondBill}").ShouldContain(Tag);
            RowOf(whole, $"agenda-{day:yyyy-MM-dd}-{AppealSteps.TaxBill}").ShouldNotContain(Tag);

            (await SetAsync(moderator.Browser, AppealSteps.SecondBill, false, "Pakeitimas techninis.")).ShouldBe(HttpStatusCode.NoContent);
            ForgetAgenda();
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/darbotvarke?aktualus=taip&rikiuoti=aktyvumas")).ShouldContain("id=\"agenda-none\">Tarp planuojamų projektų tokių nėra.</p>");
        }
        finally
        {
            await Database.UnplanAsync(AppealSteps.SecondBill);
            await Database.UnplanAsync(AppealSteps.TaxBill);
            ForgetAgenda();
        }
    }

    [Fact]
    public async Task The_lists_of_votes_keep_only_the_votes_on_the_marked_bills()
    {
        const string history = ParliamentRoutes.Votes + "?kind=all&limit=300";
        var mpVotes = ParliamentRoutes.MpVotesBySlug("jonas-petraitis") + "?limit=300";
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        using var visitor = Server.NewBrowser();
        (await visitor.GetJsonAsync<VoteListResponse>(history + "&broadInterest=true")).Items.ShouldBeEmpty("no bill is marked");
        await DescribeAsync(moderator.Browser, AppealSteps.TaxBill);
        (await SetAsync(moderator.Browser, AppealSteps.TaxBill, true, Reason)).ShouldBe(HttpStatusCode.NoContent);

        var all = (await visitor.GetJsonAsync<VoteListResponse>(history)).Items.Count(i => i.Summary.Vote.Bill?.Number == AppealSteps.TaxBill);
        var kept = await visitor.GetJsonAsync<VoteListResponse>(history + "&broadInterest=true");
        kept.Items.ShouldNotBeEmpty();
        kept.Items.ShouldAllBe(i => i.Summary.Vote.Bill != null && i.Summary.Vote.Bill.Number == AppealSteps.TaxBill);
        kept.Total.ShouldBe(all);
        var theirs = await visitor.GetJsonAsync<MpVotesResponse>(mpVotes + "&broadInterest=true");
        theirs.Items.ShouldNotBeEmpty();
        theirs.Items.ShouldAllBe(v => v.Vote.Bill != null && v.Vote.Bill.Number == AppealSteps.TaxBill);

        (await visitor.GetJsonAsync<VoteListResponse>(history)).Items.Where(i => i.Summary.Vote.Bill is { BroadInterest: true })
            .ShouldAllBe(i => i.Summary.Vote.Bill!.Number == AppealSteps.TaxBill);
        kept.Items.ShouldAllBe(i => i.Summary.Vote.Bill!.BroadInterest);
        theirs.Items.ShouldAllBe(v => v.Vote.Bill!.BroadInterest);

        var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/balsavimai?aktualus=taip"));
        page.ShouldContain(Tag);
        page.ShouldContain("id=\"votes-broad-interest\" name=\"aktualus\" value=\"taip\" checked");
        page.ShouldContain("id=\"votes-filters-toggle\">Filtrai (1)</summary>");
        var mp = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/p/jonas-petraitis/balsavimai?aktualus=taip"));
        mp.ShouldContain("id=\"mp-votes-broad-interest\" name=\"aktualus\" value=\"taip\" checked");
        mp.ShouldContain(Tag);
        mp.ShouldContain("aktualus=taip\" id=\"mp-votes-", customMessage: "the ballot's links keep the filter");
    }

    private void ForgetAgenda() => Server.Services.GetRequiredService<IMemoryCache>().Remove(FrontPageAgenda.CacheKey);

    [Fact]
    public async Task Nothing_is_judged_without_a_provider_over_the_daily_number_or_switched_off()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        using var admin = await StaffMembers.SharedAsync(Server, Database, "administrator");
        await DescribeAsync(moderator.Browser, AppealSteps.TaxBill);
        await DescribeAsync(moderator.Browser, AppealSteps.SecondBill);
        (await RunAsync(Factory)).ShouldBe(new BroadInterestRunResult("no-provider"));
        try
        {
            await admin.Browser.SetSettingAsync("Ai:BroadInterestPerDay", 1);
            (await RunAsync(Server)).Asked.ShouldBe(1);
            (await RunAsync(Server)).Asked.ShouldBe(0, "today's number is used");
            await admin.Browser.SetSettingAsync("Ai:BroadInterestPerDay", 0);
            (await RunAsync(Server)).ShouldBe(new BroadInterestRunResult("off"));
        }
        finally
        {
            await admin.Browser.ResetSettingAsync("Ai:BroadInterestPerDay");
        }
    }
}
