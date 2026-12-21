using System.Net;
using System.Net.Http.Json;
using BillListResponse = Lt2.Api.Contracts.Appeals.BillListResponse;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Agenda;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Web.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.32.4 over HTTP: where members see the committees' work. A bill with an entered committee day carries "Komitete
/// planuojama …" in its row; its page names its main committee, the day with its sitting's time and the latest conclusion;
/// <c>/projektai</c> filters by the main committee and by a committee day within 14 days; the agenda has the sheet "Komitetų
/// posėdžiai"; a committee's page lists its sittings with their bills and its conclusions.
/// </summary>
public sealed class CommitteePageTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Budget = "biudzeto-ir-finansu-komitetas";
    private const string Social = "socialiniu-reikalu-ir-darbo-komitetas";
    private const string Page = "https://www.lrs.lt/sip/portal.show?p_r=35763&p_kom=412";
    private const string Conclusion = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/00000000aaaa11f1aaaa000000000930";

    private static DateOnly Day => ReasonsToComeSteps.VilniusToday().AddDays(3);

    public async ValueTask InitializeAsync() => await ForgetAsync();

    public async ValueTask DisposeAsync() => await ForgetAsync();

    [Fact]
    public async Task A_committee_day_shows_on_the_row_the_bills_page_the_list_the_agenda_and_the_committees_page()
    {
        using var moderator = await ModeratorAsync();
        // The committee's sitting that day from the open data: 10:00 Vilnius, a room, closed.
        var starts = new DateTimeOffset(Day.Year, Day.Month, Day.Day, 10, 0, 0, TimeZoneInfo.FindSystemTimeZoneById("Europe/Vilnius").GetUtcOffset(Day.ToDateTime(new TimeOnly(10, 0))));
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.committee_sitting (id, seimas_id, body_id, starts_at, ends_at, room, title, closed, remote, extraordinary, first_seen)
            SELECT gen_random_uuid(), (random() * 1e12)::bigint, id, @s, NULL, 'Seimo I rūmai, 315 kab.', 'Biudžeto ir finansų komiteto uždaras posėdis', true, false, false, now()
            FROM parliament.body WHERE slug = @slug
            """,
            ("s", starts.ToUniversalTime()), ("slug", Budget));
        await SaveDayAsync(moderator.Browser, Budget, Day, $"{AppealSteps.TaxBill} | svarstymas | Gyventojų pajamų mokesčio įstatymo pataisa");
        await SaveConclusionAsync(moderator.Browser, new CommitteeConclusionRequest
        {
            BillNumber = AppealSteps.TaxBill, Committee = Budget, Day = ReasonsToComeSteps.VilniusToday().AddDays(-1), Decision = CommitteeDecisions.Approve,
            Consensus = false, For = 7, Against = 0, Abstain = 2, SourceUrl = Conclusion,
        });
        Factory.Services.GetRequiredService<IMemoryCache>().Remove(FrontPageAgenda.CacheKey);
        using var visitor = NewBrowser();

        // The bill's API answer and page.
        var bill = await visitor.GetJsonAsync<BillResponse>(ParliamentRoutes.BillByNumber(AppealSteps.TaxBill));
        var committee = bill.Committee.ShouldNotBeNull();
        committee.Lead.ShouldBe(new CommitteeRefResponse(Budget, "Biudžeto ir finansų komitetas"));
        (committee.Next!.Day, committee.Next.StartsAt, committee.Next.SourceUrl).ShouldBe((Day, starts, Page));
        (committee.Conclusion!.Decision, committee.Conclusion.For, committee.Conclusion.Abstain).ShouldBe(("approve", 7, 2));
        var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + AppealSteps.TaxBill));
        html.ShouldContain($"href=\"/komitetai/{Budget}\">Biudžeto ir finansų komitetas</a>");
        html.ShouldContain("id=\"committee-next\"");
        html.ShouldContain("10:00");
        html.ShouldContain($"href=\"{Page}\"");
        html.ShouldContain("pritarti · už 7, prieš 0, susilaikė 2");
        html.ShouldContain("href=\"/metodika#committees\"");

        // The list: the row's tag and the two filters.
        var row = (await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null, limit: 200))).Items.Single(i => i.Bill.Number == AppealSteps.TaxBill);
        row.Committee.ShouldNotBeNull().Day.ShouldBe(Day);
        (await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null, limit: 200, committee: Budget))).Items
            .Select(i => i.Bill.Number).ShouldBe([AppealSteps.TaxBill]);
        (await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null, limit: 200, committee: Social))).Items.ShouldBeEmpty();
        (await visitor.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null, limit: 200, inCommittee: true))).Items
            .Select(i => i.Bill.Number).ShouldBe([AppealSteps.TaxBill]);
        var list = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai?komitetas=" + Budget + "&komitete=taip"));
        list.ShouldContain($"id=\"committee-plan-{AppealSteps.TaxBill}\"");
        list.ShouldContain("Komitete planuojama");
        list.ShouldContain($"<option value=\"{Budget}\" selected");
        list.ShouldContain("id=\"in-committee\" name=\"komitete\" value=\"taip\" checked");

        // The agenda's sheet.
        var agenda = await visitor.GetJsonAsync<AgendaResponse>(AgendaRoutes.Agenda);
        var day = agenda.CommitteeDays.Single(d => d.Committee.Slug == Budget && d.Day == Day);
        (day.Sitting!.StartsAt, day.Sitting.Closed, day.SourceUrl).ShouldBe((starts, true, Page));
        day.Bills.Select(b => b.Number).ShouldBe([AppealSteps.TaxBill]);
        // Owner, 2026-12-04: the agenda's rows, with the bill's numbers and no committee tag (the day is that).
        var committeeRow = day.Bills.Single();
        committeeRow.Record.ShouldNotBeNull();
        committeeRow.Committee.ShouldBeNull();
        var agendaPage = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/darbotvarke"));
        agendaPage.ShouldContain("id=\"agenda-committees\"");
        // Owner, 2026-12-04: its heading row stays under the tab row, as the Seimas days' "Seimo posėdžiai" does.
        agendaPage.ShouldContain("<div class=\"row list-head\"><h2 id=\"h-committee-days\">Komitetų posėdžiai</h2></div>");
        agendaPage.ShouldContain($"id=\"committee-days-{Budget}-{Day:yyyy-MM-dd}\"");
        var place = $"committee-{Budget}-{Day:yyyy-MM-dd}-{AppealSteps.TaxBill}";
        agendaPage.ShouldContain($"<li class=\"tl-item\" id=\"{place}\">");
        agendaPage.ShouldContain($"id=\"home-for-{place}\"");
        // The sheet's filter (design 8.32.4): one committee's days by ?komitetas=, a form that works without JavaScript.
        var budgetOnly = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/darbotvarke?komitetas=" + Budget));
        budgetOnly.ShouldContain($"id=\"committee-days-{Budget}-{Day:yyyy-MM-dd}\"");
        var socialOnly = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/darbotvarke?komitetas=" + Social));
        socialOnly.ShouldContain("id=\"committee-filter\"");
        socialOnly.ShouldContain("id=\"committee-days-none\"");
        socialOnly.ShouldNotContain($"id=\"committee-days-{Budget}-");

        // The committee's page: the sitting with its bill and marks, the conclusion.
        var body = await visitor.GetJsonAsync<BodyResponse>(ParliamentRoutes.CommitteeBySlug(Budget));
        body.Sittings.ShouldContain(d => d.Day == Day && d.Bills.Count == 1);
        body.Conclusions.Single().BillNumber.ShouldBe(AppealSteps.TaxBill);
        var committeePage = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/komitetai/" + Budget));
        committeePage.ShouldContain("id=\"committee-sittings\"");
        committeePage.ShouldContain("Seimo I rūmai, 315 kab.");
        committeePage.ShouldContain("uždaras");
        committeePage.ShouldContain($"<li class=\"tl-item\" id=\"{place}\">");
        committeePage.ShouldContain("id=\"committee-conclusions\"");
        // Owner, 2026-12-04: one committee a date, so its agenda document's link stands under the date, as a Seimas day's.
        committeePage.ShouldContain($"href=\"{Page}\" id=\"committee-days-{Day:yyyy-MM-dd}-source\"");
        (await visitor.GetJsonAsync<BodyResponse>(ParliamentRoutes.CommitteeBySlug(Social))).Conclusions.ShouldBeEmpty();
    }

    private static async Task SaveDayAsync(TestBrowser browser, string committee, DateOnly day, string lines)
    {
        using var response = await browser.SendAsync(HttpMethod.Put, ParliamentRoutes.CommitteeEntryDayOf(committee, day), new CommitteeEntryRequest { SourceUrl = Page, Lines = lines });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static async Task SaveConclusionAsync(TestBrowser browser, CommitteeConclusionRequest request)
    {
        using var response = await browser.SendAsync(HttpMethod.Put, ParliamentRoutes.CommitteeConclusion, request);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Removes the committees' rows and the main committees they set.</summary>
    private async Task ForgetAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.committee_conclusion");
        await Database.ExecuteAsync("DELETE FROM parliament.committee_item");
        await Database.ExecuteAsync("DELETE FROM parliament.committee_entry");
        await Database.ExecuteAsync("DELETE FROM parliament.committee_sitting WHERE first_seen > now() - interval '1 day' AND title LIKE '%uždaras posėdis'");
        await Database.ExecuteAsync("UPDATE parliament.bill SET lead_committee_id = NULL");
    }
}
