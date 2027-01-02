using System.Net;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Appeals;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using BillListResponse = Lt2.Api.Contracts.Appeals.BillListResponse;

namespace Lt2.IntegrationTests;

/// <summary>
/// The bills' tags (design 8.13.5) with a fake provider: described bills are tagged once, from public texts and the tags in use; they show on the bill's page and
/// "#" finds by them; a moderator renames, merges, removes and sets them on a page of their own; and the bills like the followed ones stand under the
/// member's news (8.35.5), for nobody else.
/// </summary>
public sealed partial class BillTagTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string First = AppealSteps.TaxBill;
    private const string Second = AppealSteps.SecondBill;
    private const string Third = AppealSteps.ThirdBill;
    private static readonly string[] Bills = [First, Second, Third];

    private SummaryFactory Server => SummaryFactory.Shared(Database);

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();

        // Records other classes left described are not this class's.
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET tags_by = 'ai' WHERE tags_by IS NULL");
    }

    public async ValueTask DisposeAsync()
    {
        Server.Assistant.Tags.Clear();
        Server.TextSource.Notes.Clear();
        await CleanAsync();
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET tags = '{}', tags_by = NULL, tags_tried_at = NULL, related_bills = '{}'");
        GC.SuppressFinalize(this);
    }

    private async Task CleanAsync()
    {
        foreach (var bill in Bills)
        {
            await Database.UnfollowBillAsync(bill);
            await Database.FreeBillAsync(bill);
        }

        await Database.ExecuteAsync("DELETE FROM appeals.tag_rename");
        Server.Services.GetRequiredService<IMemoryCache>().Remove(Lt2.Appeals.Application.SimilarBills.CacheKey);
    }

    private async Task<TagRunResult> RunAsync()
    {
        await using var scope = Server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITagRun>().RunAsync(CancellationToken.None);
    }

    private static async Task DescribeAsync(TestBrowser moderator, params string[] bills)
    {
        foreach (var bill in bills)
        {
            using var described = await moderator.SendAsync(
                HttpMethod.Put, AppealRoutes.BillDescriptionOf(bill), new ModeratorDescriptionRequest { Description = $"Projektas {bill} keičia tvarką.", PlainTitle = "Keičiama tvarka " + bill, Statement = "Bandymas." });
            described.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }
    }

    private static async Task<IReadOnlyList<string>> TagsAsync(TestBrowser browser, string bill) => (await browser.RecordAsync(bill)).Tags;

    private static async Task<IReadOnlyList<string>> FoundAsync(TestBrowser browser, string query) =>
        (await browser.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(query, false, false, null, limit: 200))).Items.Select(i => i.Bill.Number).Order().ToList();

    private static async Task<string> PageAsync(TestBrowser browser, string path) => WebUtility.HtmlDecode(await browser.Client.GetStringAsync(path));

    /// <summary>Posts one form of the moderators' page as the browser does, with the token the page gave, and returns the page it answers with.</summary>
    private static async Task<string> PostAsync(TestBrowser browser, string path, string form, string? field = null, string? value = null)
    {
        var token = Token().Match(await browser.Client.GetStringAsync(path)).Groups[1].Value;
        var fields = new Dictionary<string, string> { ["_handler"] = form, ["__RequestVerificationToken"] = token };
        if (field is not null)
        {
            fields[field] = value ?? "";
        }

        using var posted = await browser.Client.PostAsync(path, new FormUrlEncodedContent(fields));
        return WebUtility.HtmlDecode(await posted.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Described_bills_are_tagged_once_from_public_texts_and_found_by_their_tags()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(moderator.Browser, First);
        Server.Assistant.Tags[First] = "Mokesčiai, gyventojų pajamos";
        Server.TextSource.Notes[First] = new BillNote(
            "Reikšminiai žodžiai, kurių reikia šiam projektui įtraukti į kompiuterinę paieškos sistemą: pajamų mokestis. 16. Kiti", [Second]);

        (await RunAsync()).ShouldBe(new TagRunResult("done", 1, 1));

        var sent = Server.Assistant.Tagged.Last().Bills.ShouldHaveSingleItem();
        (sent.BillNumber, sent.Keywords).ShouldBe((First, "pajamų mokestis"));
        (await RunAsync()).ShouldBe(new TagRunResult("done"), "each bill once");

        // The next one is shown the tags in use, and another writing of one is that one.
        await DescribeAsync(moderator.Browser, Second);
        Server.Assistant.Tags[Second] = "mokesciai, rinkliavos";
        (await RunAsync()).Tagged.ShouldBe(1);
        Server.Assistant.Tagged.Last().InUse.ShouldBe(["gyventojų_pajamos", "mokesčiai"], ignoreOrder: true);

        using var visitor = Server.NewBrowser();
        (await TagsAsync(visitor, First)).ShouldBe(["mokesčiai", "gyventojų_pajamos"]);
        (await TagsAsync(visitor, Second)).ShouldBe(["mokesčiai", "rinkliavos"]);
        var page = await PageAsync(visitor, "/seimas/" + First);
        page.ShouldContain(">#mokesčiai</a>");
        page.ShouldContain("href=\"/projektai?aktualus=visi&q=%23mokes%C4%8Diai\"");

        (await FoundAsync(visitor, "#mokesciai")).ShouldBe([First, Second]);
        (await FoundAsync(visitor, "#rinkl")).ShouldBe([Second], "the beginning of a tag");
        (await FoundAsync(visitor, "#mokesčiai #rinkliavos")).ShouldBe([Second]);
        (await FoundAsync(visitor, "#mokesčiai " + First)).ShouldBe([First], "with other words");
        (await FoundAsync(visitor, "#nėra")).ShouldBeEmpty();
        var list = await PageAsync(visitor, "/projektai?aktualus=visi&q=%23rinkliavos");
        list.ShouldContain($"id=\"bill-{Second}\"");
        list.ShouldContain($"id=\"tags-{Second}\"", customMessage: "the row says what the bill is about");
        list.ShouldContain($"aria-label=\"Rodyti visas projekto {Second} žymas\" hidden>…</button>", customMessage: "the script shows it where they do not fit");
    }

    [Fact]
    public async Task A_moderator_renames_merges_removes_and_sets_tags_and_the_AI_keeps_to_it()
    {
        using var staff = await StaffMembers.SharedAsync(Server, Database, "moderator");
        var moderator = staff.Browser;
        await DescribeAsync(moderator, First, Second, Third);
        (Server.Assistant.Tags[First], Server.Assistant.Tags[Second]) = ("mokesčiai, baudos", "mokestis");
        (await RunAsync()).ShouldBe(new TagRunResult("done", 3, 2), "the provider said nothing of one");

        (await PageAsync(moderator, TagStaffPage.Path)).ShouldContain(">#mokestis</a>");
        (await PostAsync(moderator, TagStaffPage.OfTag("mokestis"), "tag-rename", "Rename.To", "Mokesčiai")).ShouldContain("Žyma #mokestis pakeista į #Mokesčiai. Projektų: 1.");
        (await PostAsync(moderator, TagStaffPage.OfTag("baudos"), "tag-remove")).ShouldContain("Žyma #baudos pašalinta. Projektų: 1.");
        (await PostAsync(moderator, TagStaffPage.OfTag("mokesčiai"), "tag-rename", "Rename.To", "")).ShouldContain("id=\"tags-error\"", customMessage: "nothing typed removes nothing");
        using var visitor = Server.NewBrowser();
        (await TagsAsync(visitor, First)).ShouldBe(["mokesčiai"]);
        (await TagsAsync(visitor, Second)).ShouldBe(["mokesčiai"]);

        // A day later the AI names the old ones: they are what the moderator made of them.
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET tags_tried_at = now() - interval '2 days' WHERE bill_number = @b", ("b", Third));
        Server.Assistant.Tags[Third] = "mokestis, baudos, atliekos";
        (await RunAsync()).Tagged.ShouldBe(1);
        (await TagsAsync(visitor, Third)).ShouldBe(["mokesčiai", "atliekos"]);

        // One bill's own tags, and not more than five.
        var edit = TagStaffPage.OfBill(Third);
        (await PageAsync(moderator, edit)).ShouldContain("value=\"mokesčiai, atliekos\"");
        (await PostAsync(moderator, edit, "bill-tags", "Bill.Tags", "atliekos, aplinka, a1, b2, c3, d4")).ShouldContain("id=\"tags-error\"");
        (await PostAsync(moderator, edit, "bill-tags", "Bill.Tags", "#Atliekos, aplinkos apsauga")).ShouldContain("Projekto žymos išsaugotos.");
        (await TagsAsync(visitor, Third)).ShouldBe(["atliekos", "aplinkos_apsauga"]);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'bill.tags.set' AND target = @t", ("t", "bill:" + Third))).ShouldBeGreaterThan(0);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'bill.tag.renamed' AND target = 'tag:mokestis'")).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Only_a_moderator_in_a_staff_session_sees_or_uses_the_tags_page()
    {
        using var staff = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(staff.Browser, First);
        Server.Assistant.Tags[First] = "mokesčiai";
        await RunAsync();
        var (member, _) = await Server.MemberAsync();
        using var _m = member;

        var page = await PageAsync(member, TagStaffPage.OfTag("mokesčiai"));
        page.ShouldContain("id=\"tags-refused\"");
        page.ShouldNotContain("tag-rename-form");
        await PostAsync(member, TagStaffPage.OfTag("mokesčiai"), "tag-remove");

        (await TagsAsync(member, First)).ShouldBe(["mokesčiai"]);
    }

    /// <summary>Design 8.35.5.</summary>
    [Fact]
    public async Task Bills_like_the_followed_ones_stand_under_the_members_news()
    {
        using var staff = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(staff.Browser, First, Second, Third);
        (Server.Assistant.Tags[First], Server.Assistant.Tags[Second], Server.Assistant.Tags[Third]) = ("šeima, vaikai", "šeima, vaikai", "atliekos");
        (await RunAsync()).Tagged.ShouldBe(3);
        using var visitor = Server.NewBrowser();
        (await visitor.GetJsonAsync<List<SimilarBillResponse>>(AppealRoutes.SimilarOf(First))).ShouldBe([new SimilarBillResponse(Second, "Keičiama tvarka " + Second, false, "šeima")]);
        (await PageAsync(visitor, "/seimas/" + First)).ShouldContain($"id=\"similar-{Second}\"", customMessage: "the bill's page shows them to everyone");
        (await PageAsync(visitor, "/seimas/" + Third)).ShouldNotContain("similar-bills");

        var (member, _) = await Server.MemberAsync();
        using var _m = member;
        (await PageAsync(member, "/veikla")).ShouldNotContain("similar-feed", Case.Sensitive, "nothing is followed");

        await member.FollowBillAsync(First);
        var html = await PageAsync(member, "/veikla");

        html.ShouldContain("Panašūs projektai");
        var feed = html[html.IndexOf("id=\"similar-feed\"", StringComparison.Ordinal)..];
        feed = feed[..(feed.IndexOf("id=\"active-", StringComparison.Ordinal) is var end and > 0 ? end : feed.Length)];
        Ids().Matches(feed).Select(m => m.Groups[1].Value).ShouldBe([Second]);
        feed.ShouldContain($"href=\"/seimas/{First}\">Keičiama tvarka {First}</a>");
        feed.ShouldContain($"id=\"follow-{Second}\"");

        await member.FollowBillAsync(Second);
        (await PageAsync(member, "/veikla")).ShouldNotContain("similar-feed", Case.Sensitive, "both are followed, and the third is not like them");
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex Token();

    [GeneratedRegex("id=\"similar-bill-([^\"]+)\"")]
    private static partial Regex Ids();
}
