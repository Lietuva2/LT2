using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Appeals;
using Lt2.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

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
        list.ShouldContain("<input type=\"checkbox\" id=\"broad-interest\" name=\"aktualus\" value=\"taip\" checked />");
        list.ShouldContain("<a href=\"/projektai?aktualus=taip\" id=\"sort-aktyvumas\">", customMessage: "the orders keep the filter");
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai")).ShouldContain($"id=\"bill-{AppealSteps.TaxBill}\"");
        var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + AppealSteps.SecondBill));
        page.ShouldContain("id=\"broad-interest\"");
        page.ShouldContain(Reason);
        page.ShouldContain("Įvertino DI");
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + AppealSteps.TaxBill)).ShouldNotContain("id=\"broad-interest\"");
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
