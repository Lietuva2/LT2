using System.Net;
using System.Text.RegularExpressions;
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
/// "Aktualus" (design 8.13.4) over HTTP and the job, with a fake provider: described bills are judged once, from their
/// public texts only; the marked ones are kept by the filter in the API and on the page and say why; a moderator's decision
/// replaces the AI's and stays; nothing is judged without a provider or with the setting at 0.
/// </summary>
public sealed class BroadInterestTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Reason = "Keistųsi rinkliavos, kurias moka dauguma gyventojų.";
    private static readonly string[] Bills = [AppealSteps.TaxBill, AppealSteps.SecondBill, AppealSteps.ThirdBill];

    /// <summary>The rows' tag; the filter's box and its hint say "Aktualūs" and are not it.</summary>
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
        page.ShouldContain("Įvertino dirbtinis intelektas");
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

        var opened = await PageAsync(visitor, "/projektai?rikiuoti=data");
        opened.ShouldContain($"id=\"bill-{AppealSteps.SecondBill}\"");
        opened.ShouldNotContain($"id=\"bill-{AppealSteps.TaxBill}\"");
        opened.ShouldContain("<b aria-current=\"page\" id=\"interest-marked\">Aktualūs <span class=\"num\">1</span></b>");
        AppealPageTests.HintOf(opened, "page-what").Answer.ShouldContain("\nProjektai, kurie tikriausiai rūpės daugeliui", customMessage: "the page's \"i\" says what the part shown is (owner, 2026-12-29)");
        opened.ShouldContain($"<a href=\"/projektai?rikiuoti=data&aktualus=visi\" id=\"interest-all\">Visi <span class=\"num\">{all}</span></a>");
        opened.ShouldContain($"<a href=\"/projektai?rikiuoti=data&aktualus=visi\" id=\"to-all\">Visi svarstomi projektai: {all} →</a>");

        var every = await PageAsync(visitor, "/projektai?aktualus=visi&rodyti=200");
        every.ShouldContain($"id=\"bill-{AppealSteps.TaxBill}\"");
        every.ShouldContain("<a href=\"/projektai\" id=\"interest-marked\">");
        AppealPageTests.HintOf(every, "page-what").Answer.ShouldNotContain("\n", customMessage: "\"Visi\" needs no explanation, and the one of \"Aktualūs\" is not its own (owner, 2026-12-29)");
        every.ShouldContain("<a href=\"/projektai?rikiuoti=data&aktualus=visi\" id=\"sort-data\">", customMessage: "the orders stay on every bill");
        every.ShouldNotContain("id=\"to-all\"");

        var (member, _) = await Server.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(AppealSteps.TaxBill);
        var mine = await PageAsync(member, "/projektai?mano=taip&aktualus=taip");
        mine.ShouldContain($"id=\"bill-{AppealSteps.TaxBill}\"", customMessage: "the member's own, marked or not");
        mine.ShouldNotContain($"id=\"bill-{AppealSteps.SecondBill}\"");
        AppealPageTests.HintOf(mine, "page-what").Answer.ShouldContain("\nRodo tik jūsų sekamus projektus.");
        mine.ShouldContain("<a href=\"/projektai\" id=\"interest-marked\">Aktualūs <span class=\"num\">1</span></a>");
        mine.ShouldContain("<b aria-current=\"page\" id=\"interest-mine\">Mano <span class=\"num\">1</span></b>");
        mine.ShouldContain($"<a href=\"/projektai?aktualus=visi\" id=\"interest-all\">Visi <span class=\"num\">{all}</span></a>");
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
        marked.ShouldContain("<a href=\"/projektai?q=XVP-0\" id=\"to-all\">Rasti svarstomi projektai: ", customMessage: "the number is of what the search finds, not of every bill");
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
        var closed = await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, true, null));
        (closed.AllTotal, closed.BroadInterestTotal).ShouldBe((closed.Total, 1));
        var kept = await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, true, null, broadInterest: true));
        (kept.Total, kept.AllTotal, kept.BroadInterestTotal).ShouldBe((1, closed.Total, 1));
        var opened = await PageAsync(visitor, "/projektai/uzdaryti");
        opened.ShouldContain($"id=\"bill-{AppealSteps.SecondBill}\"");
        opened.ShouldNotContain($"id=\"bill-{AppealSteps.ThirdBill}\"");
        opened.ShouldContain($"<a href=\"/projektai/uzdaryti?aktualus=visi\" id=\"interest-all\">Visi <span class=\"num\">{closed.Total}</span></a>");
        opened.ShouldContain($"<a href=\"/projektai/uzdaryti?aktualus=visi\" id=\"to-all\">Visi baigti svarstyti projektai: {closed.Total} →</a>");
        (await PageAsync(visitor, "/projektai/uzdaryti?aktualus=visi&rodyti=200")).ShouldContain($"id=\"bill-{AppealSteps.ThirdBill}\"");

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
    public async Task The_agenda_opens_with_the_marked_planned_bills_and_says_how_many_each_day_holds()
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
            string Day(string html) => html[html.IndexOf($"id=\"day-{day:yyyy-MM-dd}\"", StringComparison.Ordinal)..html.IndexOf("</section>", html.IndexOf($"id=\"day-{day:yyyy-MM-dd}\"", StringComparison.Ordinal), StringComparison.Ordinal)];
            var page = await PageAsync(visitor, "/darbotvarke?rikiuoti=seimo");
            page.ShouldContain("<b aria-current=\"page\" id=\"interest-marked\">Aktualūs <span class=\"num\">1</span></b>");
            page.ShouldContain("<a href=\"/darbotvarke?rikiuoti=seimo&aktualus=visi\" id=\"interest-all\">");
            page.ShouldContain("<a href=\"/darbotvarke?rikiuoti=seimo&aktualus=visi\" id=\"to-all\">Visi Seimo posėdžių projektai: ");
            Day(page).ShouldContain($"<span class=\"num\">1 iš {items.Count} projektų</span>");
            page.ShouldContain(Row(AppealSteps.SecondBill));
            page.ShouldNotContain(Row(AppealSteps.TaxBill));
            page.ShouldContain("<a href=\"/darbotvarke\" id=\"sort-aktyvumas\">", customMessage: "the marked bills are what the page opens with");
            var whole = await PageAsync(visitor, "/darbotvarke?aktualus=visi");
            whole.ShouldContain("<a href=\"/darbotvarke\" id=\"interest-marked\">");
            AppealPageTests.HintOf(whole, "page-what").Answer.ShouldNotContain("\n");
            whole.ShouldContain("<a href=\"/darbotvarke?rikiuoti=seimo&aktualus=visi\" id=\"sort-seimo\">", customMessage: "the orders stay on every bill");
            whole.ShouldNotContain("id=\"to-all\"");
            RowOf(whole, $"agenda-{day:yyyy-MM-dd}-{AppealSteps.SecondBill}").ShouldContain(Tag);
            RowOf(whole, $"agenda-{day:yyyy-MM-dd}-{AppealSteps.TaxBill}").ShouldNotContain(Tag);

            (await SetAsync(moderator.Browser, AppealSteps.SecondBill, false, "Pakeitimas techninis.")).ShouldBe(HttpStatusCode.NoContent);
            ForgetAgenda();
            var none = await PageAsync(visitor, "/darbotvarke?rikiuoti=aktyvumas");
            none.ShouldNotContain("id=\"interest-switch\"", customMessage: "with no bill marked the agenda is every bill");
            none.ShouldContain(Row(AppealSteps.TaxBill));
            Day(await PageAsync(visitor, "/darbotvarke?aktualus=taip")).ShouldContain("Tarp šios dienos projektų daugeliui aktualių nepažymėta.", customMessage: "asked for by the address, a day stays and says so");
        }
        finally
        {
            await Database.UnplanAsync(AppealSteps.SecondBill);
            await Database.UnplanAsync(AppealSteps.TaxBill);
            ForgetAgenda();
        }
    }

    [Fact]
    public async Task The_committees_days_open_with_the_marked_bills_and_a_date_says_how_many_it_holds()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(moderator.Browser, AppealSteps.SecondBill);
        (await SetAsync(moderator.Browser, AppealSteps.SecondBill, true, Reason)).ShouldBe(HttpStatusCode.NoContent);
        var day = ReasonsToComeSteps.VilniusToday().AddDays(6);
        await Database.ExecuteAsync(
            """
            WITH entry AS (
                INSERT INTO parliament.committee_entry (id, body_id, day, source_url, body, entered_at, rows, added, changed, removed, created_bills)
                SELECT gen_random_uuid(), b.id, @d, 'https://www.lrs.lt/x', 'interest', now(), 2, 2, 0, 0, 0
                FROM parliament.body b WHERE b.slug = 'biudzeto-ir-finansu-komitetas' ORDER BY b.id LIMIT 1
                RETURNING id, body_id, day)
            INSERT INTO parliament.committee_item (id, body_id, day, bill_id, stage, position, source_url, entry_id, first_seen)
            SELECT gen_random_uuid(), e.body_id, e.day, b.id, 'consideration', 1, 'https://www.lrs.lt/x', e.id, now()
            FROM entry e JOIN parliament.bill b ON b.number = ANY(@b)
            """, ("d", day), ("b", new[] { AppealSteps.SecondBill, AppealSteps.TaxBill }));
        try
        {
            ForgetAgenda();
            using var visitor = Server.NewBrowser();
            static string Sheet(string page) => page[page.IndexOf("id=\"agenda-committees\"", StringComparison.Ordinal)..];
            string Link(string bill) => $"href=\"/seimas/{bill}\"";
            var opened = Sheet(await PageAsync(visitor, "/darbotvarke?komitetas=biudzeto-ir-finansu-komitetas"));
            opened.ShouldContain(Link(AppealSteps.SecondBill));
            opened.ShouldNotContain(Link(AppealSteps.TaxBill));
            opened.ShouldContain("<span class=\"num\">1 iš 2 projektų</span>");
            opened.ShouldContain("<a href=\"/darbotvarke?aktualus=visi&komitetas=biudzeto-ir-finansu-komitetas#agenda-committees\" id=\"committees-to-all\">Visi šio komiteto posėdžių projektai: 2 →</a>");
            var every = Sheet(await PageAsync(visitor, "/darbotvarke?aktualus=visi&komitetas=biudzeto-ir-finansu-komitetas"));
            every.ShouldContain(Link(AppealSteps.TaxBill));
            every.ShouldContain("<span class=\"num\">2 projektai</span>");
            every.ShouldContain("<input type=\"hidden\" name=\"aktualus\" value=\"visi\"", customMessage: "the committees' form stays on every bill");
        }
        finally
        {
            await Database.ExecuteAsync(
                "DELETE FROM parliament.committee_item WHERE entry_id IN (SELECT id FROM parliament.committee_entry WHERE body = 'interest'); DELETE FROM parliament.committee_entry WHERE body = 'interest'");
            ForgetAgenda();
        }
    }

    [Fact]
    public async Task The_lists_of_votes_open_with_the_votes_on_the_marked_bills()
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

        // The order proposals are described in (design 8.33.3) reads the same marks.
        await using (var scope = Server.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<Lt2.SharedKernel.IBroadInterestMarks>().MarkedAsync(CancellationToken.None)).ShouldBe([AppealSteps.TaxBill]);
        }

        var theirs = await visitor.GetJsonAsync<MpVotesResponse>(mpVotes + "&broadInterest=true");
        theirs.Items.ShouldNotBeEmpty();
        theirs.Items.ShouldAllBe(v => v.Vote.Bill != null && v.Vote.Bill.Number == AppealSteps.TaxBill);

        (await visitor.GetJsonAsync<VoteListResponse>(history)).Items.Where(i => i.Summary.Vote.Bill is { BroadInterest: true })
            .ShouldAllBe(i => i.Summary.Vote.Bill!.Number == AppealSteps.TaxBill);
        kept.Items.ShouldAllBe(i => i.Summary.Vote.Bill!.BroadInterest);
        theirs.Items.ShouldAllBe(v => v.Vote.Bill!.BroadInterest);

        var stages = await visitor.GetJsonAsync<VoteListResponse>(ParliamentRoutes.Votes + "?broadInterest=true");
        (stages.Total, stages.BroadInterestTotal).ShouldBe((stages.Total, stages.Total));
        stages.AllTotal.ShouldBe((await visitor.GetJsonAsync<VoteListResponse>(ParliamentRoutes.Votes)).Total);
        var page = await PageAsync(visitor, "/seimas/balsavimai");
        Regex.Count(page, "class=\"tl-item\"").ShouldBe(Regex.Count(page, Tag), "every row is on a marked bill");
        page.ShouldContain($"id=\"interest-marked\">Aktualūs <span class=\"num\">{stages.Total}</span></b>");
        page.ShouldContain($"<a href=\"/seimas/balsavimai?aktualus=visi\" id=\"interest-all\">Visi <span class=\"num\">{stages.AllTotal}</span></a>");
        page.ShouldContain($"<a href=\"/seimas/balsavimai?aktualus=visi\" id=\"to-all\">Visi projektų etapų balsavimai: {stages.AllTotal} →</a>", customMessage: "the history opens with the stage results, not every vote");
        (await PageAsync(visitor, "/seimas/balsavimai?kas=visi&aktualus=taip")).ShouldContain("id=\"to-all\">Visi balsavimai: ");
        (await PageAsync(visitor, "/seimas/balsavimai?q=XVP-0&aktualus=taip")).ShouldContain("id=\"to-all\">Rasti balsavimai: ");
        (await PageAsync(visitor, "/seimas/balsavimai?kas=visi")).ShouldContain("<a href=\"/seimas/balsavimai?kas=visi&aktualus=taip\" id=\"interest-marked\">", customMessage: "a filter looks in every vote");

        var against = await visitor.GetJsonAsync<MpVotesResponse>(mpVotes + "&broadInterest=true&choice=against");
        (against.Total, against.BroadInterestTotal).ShouldBe((against.Counts.Against, against.Counts.Against));
        against.AllTotal.ShouldBe((await visitor.GetJsonAsync<MpVotesResponse>(mpVotes)).Counts.Against);
        var mp = await PageAsync(visitor, "/p/jonas-petraitis/balsavimai?balsas=pries");
        mp.ShouldContain($"id=\"interest-marked\">Aktualūs <span class=\"num\">{against.Total}</span></b>");
        mp.ShouldContain("<a href=\"/p/jonas-petraitis/balsavimai?balsas=pries&aktualus=visi\" id=\"interest-all\">");
        (await PageAsync(visitor, "/p/jonas-petraitis/balsavimai?aktualus=visi")).ShouldContain("aktualus=visi\" id=\"mp-votes-", customMessage: "the ballot's links stay on every vote");
        (await PageAsync(visitor, "/p/jonas-petraitis")).ShouldContain("<a href=\"/p/jonas-petraitis/balsavimai?aktualus=visi\">Visi balsavimai</a>");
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
