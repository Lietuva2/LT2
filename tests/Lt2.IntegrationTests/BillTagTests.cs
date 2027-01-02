using System.Net;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Appeals;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Web.Services;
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
        Server.TextSource.Packages.Clear();
        await Database.ExecuteAsync("DELETE FROM parliament.agenda_item WHERE id IN (99403201, 99403202)");
        await CleanAsync();
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET tags = '{}', tags_by = NULL, tags_tried_at = NULL, related_bills = '{}', related_read_at = NULL, related_tried_at = NULL");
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
        (await FoundAsync(visitor, "rinkliavų")).ShouldBe([Second], "a word without # finds tags as well, by its stem");
        (await FoundAsync(visitor, "rinkliavos tvarka")).ShouldBe([Second], "one word in a tag, the other in the title");
        (await FoundAsync(visitor, "rinkliavos " + First)).ShouldBeEmpty("every word is needed");
        var list = await PageAsync(visitor, "/projektai?aktualus=visi&q=%23rinkliavos");
        list.ShouldContain("data-share=\"/projektai?q=%23rinkliavos\" data-share-title=\"Svarstomi projektai · #rinkliavos\"", customMessage: "the list of a tag can be shared (design 8.11.5)");
        list.ShouldContain($"id=\"bill-{Second}\"");
        list.ShouldContain($"id=\"tags-{Second}\"", customMessage: "the row says what the bill is about");
        list.ShouldContain($"aria-label=\"Rodyti visas projekto {Second} žymas\" hidden>…</button>", customMessage: "the script shows it where they do not fit");
    }

    /// <summary>Owner, 2027-01-02: a bill's tags stand in every list of bills, not only "Svarstomi" and "Baigti".</summary>
    [Fact]
    public async Task Every_list_of_bills_shows_their_tags()
    {
        const string tag = ">#mokesčiai</a>";
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(moderator.Browser, First);
        Server.Assistant.Tags[First] = "mokesčiai";
        (await RunAsync()).Tagged.ShouldBe(1);
        var day = ReasonsToComeSteps.VilniusToday().AddDays(7);
        var proposal = Guid.Parse("00000000-0000-4000-8000-000000009651");
        await Database.PlanAsync(First, day, "adoption", position: 1);
        await Database.PlanInCommitteeAsync(First, "biudzeto-ir-finansu-komitetas", day);
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
            SELECT @id, id, number, date '2026-11-01', 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/zymos1', false, 'Pavyzdinė asociacija' FROM parliament.bill WHERE number = @b;
            INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at)
            VALUES (@id, 'Didesnė riba', 'Kas keistųsi.', 'ai', now(), now());
            """, ("id", proposal), ("b", First));
        try
        {
            using var visitor = Server.NewBrowser();
            async Task<string> ReadAsync(string path)
            {
                Server.Services.GetRequiredService<IMemoryCache>().Remove(FrontPageAgenda.CacheKey);
                return await PageAsync(visitor, path);
            }

            string[] lists =
            [
                "/", "/darbotvarke?aktualus=visi", "/seimas/balsavimai?aktualus=visi&q=" + First, "/projektai/pasiulymai?rodyti=200", "/p/jonas-petraitis/balsavimai?aktualus=visi&q=" + First,
            ];
            foreach (var list in lists)
            {
                var page = await ReadAsync(list);
                page.ShouldContain(tag, customMessage: list);
                var ids = TagLineId().Matches(page).Select(m => m.Value).ToList();
                ids.ShouldBe(ids.Distinct(), list + ": a bill may stand twice on a page, its tags' ids may not");
            }

            var agenda = await ReadAsync("/darbotvarke?aktualus=visi");
            agenda[agenda.IndexOf("id=\"agenda-committees\"", StringComparison.Ordinal)..].ShouldContain(tag, customMessage: "the committees' days");

            // What the bill's page does not show, no list does.
            using var removed = await moderator.Browser.SendAsync(HttpMethod.Post, AppealRoutes.RemoveDescriptionOf(First), new StatementRequest { Statement = "Netikslus." });
            removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            foreach (var list in lists)
            {
                (await ReadAsync(list)).ShouldNotContain(tag, customMessage: list);
            }
        }
        finally
        {
            await Database.UnplanAsync(First);
            await Database.ClearCommitteesAsync();
            await Database.ExecuteAsync("DELETE FROM parliament.proposal_description WHERE proposal_id = @id; DELETE FROM parliament.bill_proposal WHERE id = @id", ("id", proposal));
            Server.Services.GetRequiredService<IMemoryCache>().Remove(FrontPageAgenda.CacheKey);
        }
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

    /// <summary>Design 8.13.5: a note ends with who wrote it; the provider gets the authors' keywords and nothing of that.</summary>
    [Fact]
    public async Task Who_wrote_a_bills_note_is_not_sent_to_the_provider_and_the_log_names_the_model_that_answered()
    {
        using var moderator = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(moderator.Browser, First, Second);
        (Server.Assistant.Tags[First], Server.Assistant.Tags[Second]) = ("mokesčiai", "mokesčiai");
        const string Heading = "15. Reikšminiai žodžiai, kurių reikia šiam projektui įtraukti į kompiuterinę paieškos sistemą: ";
        Server.TextSource.Notes[First] = new BillNote(Heading + "pajamų mokestis\nParengė: Vardenė Pavardenė, autorius@pavyzdys.test", []);
        Server.TextSource.Notes[Second] = new BillNote(Heading + "pajamų mokestis, Vardenė Pavardenė, autorius@pavyzdys.test", []);

        (await RunAsync()).Tagged.ShouldBe(2);

        var sent = Server.Assistant.Tagged.Last();
        sent.Bills.ToDictionary(b => b.BillNumber, b => b.Keywords).ShouldBe(new Dictionary<string, string?> { [First] = "pajamų mokestis", [Second] = null }, ignoreOrder: true);
        System.Text.Json.JsonSerializer.Serialize(sent, System.Text.Json.JsonSerializerOptions.Web).ShouldNotContain("avyzdys.test");
        (await Database.ScalarAsync<string>("SELECT details ->> 'model' FROM audit.event WHERE action = 'bill.tagged' AND target = @t ORDER BY id DESC LIMIT 1", ("t", "bill:" + First)))
            .ShouldBe(SummaryAssistant.Model, "the one that answered, not the one the setting names when it is stored");
    }

    /// <summary>One tag written two ways: when a bill whose tags do not show comes back, and where both writings are already kept.</summary>
    [Fact]
    public async Task A_tag_is_one_however_bills_write_it()
    {
        using var staff = await StaffMembers.SharedAsync(Server, Database, "moderator");
        var moderator = staff.Browser;
        await DescribeAsync(moderator, First, Second);
        (await PostAsync(moderator, TagStaffPage.OfBill(First), "bill-tags", "Bill.Tags", "šeima")).ShouldContain("Projekto žymos išsaugotos.");
        using (var removed = await moderator.PostAsync(AppealRoutes.RemoveDescriptionOf(First), new StatementRequest { Statement = "Bandymas." }))
        {
            removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await PostAsync(moderator, TagStaffPage.OfBill(Second), "bill-tags", "Bill.Tags", "seima")).ShouldContain("Projekto žymos išsaugotos.");
        using var visitor = Server.NewBrowser();
        (await TagsAsync(visitor, Second)).ShouldBe(["šeima"], "as the bill writes it that shows none now");

        await DescribeAsync(moderator, First);
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET tags = '{seima}' WHERE bill_number = @b", ("b", Second));
        await using (var scope = Server.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ITagModeration>().AllAsync(CancellationToken.None)).ShouldHaveSingleItem().Bills.ShouldBe(2);
        }

        Server.Services.GetRequiredService<IMemoryCache>().Remove(Lt2.Appeals.Application.SimilarBills.CacheKey);
        (await visitor.GetJsonAsync<List<SimilarBillResponse>>(AppealRoutes.SimilarOf(First))).ShouldHaveSingleItem().Number.ShouldBe(Second);
        (await PostAsync(moderator, TagStaffPage.OfTag("šeima"), "tag-rename", "Rename.To", "Šeimos")).ShouldContain("Projektų: 2.");
        (await TagsAsync(visitor, First)).ShouldBe(["šeimos"]);
        (await TagsAsync(visitor, Second)).ShouldBe(["šeimos"]);

        await Database.ExecuteAsync("UPDATE appeals.bill_record SET tags = '{seimos}' WHERE bill_number = @b", ("b", Second));
        (await PostAsync(moderator, TagStaffPage.OfTag("šeimos"), "tag-remove")).ShouldContain("Projektų: 2.");
        (await TagsAsync(visitor, First)).ShouldBeEmpty();
        (await TagsAsync(visitor, Second)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_tag_renamed_while_a_bills_description_goes_does_not_come_back_to_it(bool renamedFirst)
    {
        using var staff = await StaffMembers.SharedAsync(Server, Database, "moderator");
        var moderator = staff.Browser;
        await DescribeAsync(moderator, First, Second);
        (Server.Assistant.Tags[First], Server.Assistant.Tags[Second]) = ("mokestis", "mokestis");
        (await RunAsync()).Tagged.ShouldBe(2);

        const string Key = "lt2.bill-tags";
        await using var held = await Database.HoldLockAsync(Key);
        Task RenameAsync() => PostAsync(moderator, TagStaffPage.OfTag("mokestis"), "tag-rename", "Rename.To", "mokesčiai");
        async Task RemoveAsync()
        {
            using var removed = await moderator.PostAsync(AppealRoutes.RemoveDescriptionOf(First), new StatementRequest { Statement = "Bandymas." });
            removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var first = renamedFirst ? RenameAsync() : RemoveAsync();
        await Database.WaitingForLockAsync(Key, first);
        var second = renamedFirst ? RemoveAsync() : RenameAsync();
        await Database.WaitingForLockAsync(Key, second, 2);
        first.IsCompleted.ShouldBeFalse();
        second.IsCompleted.ShouldBeFalse("both wait for the tags");
        await held.ReleaseAsync();
        await first;
        await second;

        (await Database.ScalarAsync<bool>("SELECT tags = '{}' AND tags_by IS NULL AND description = '' FROM appeals.bill_record WHERE bill_number = @b", ("b", First))).ShouldBeTrue();
        using var visitor = Server.NewBrowser();
        (await TagsAsync(visitor, Second)).ShouldBe(["mokesčiai"]);
    }

    /// <summary>Design 8.13.5: a package that was not read with the tags is read later, whoever gave them, with no request to the provider.</summary>
    [Fact]
    public async Task The_packages_of_tagged_bills_are_read_apart_from_tagging_and_a_page_that_fails_is_asked_again_in_a_day()
    {
        using var staff = await StaffMembers.SharedAsync(Server, Database, "moderator");
        using var admin = await StaffMembers.SharedAsync(Server, Database, "administrator");
        await DescribeAsync(staff.Browser, First, Second);
        foreach (var bill in new[] { First, Second })
        {
            (await PostAsync(staff.Browser, TagStaffPage.OfBill(bill), "bill-tags", "Bill.Tags", "mokesčiai")).ShouldContain("Projekto žymos išsaugotos.");
        }

        Server.TextSource.Packages[First] = [Second];
        Task<string> RelatedAsync(string bill) =>
            Database.ScalarAsync<string>("SELECT array_to_string(related_bills, ',') || '|' || (related_read_at IS NOT NULL) FROM appeals.bill_record WHERE bill_number = @b", ("b", bill))!;
        var (requests, pages) = (Server.Assistant.Tagged.Count, Server.TextSource.PackagesAsked.Count);

        await using (await admin.Browser.WithSettingAsync("Ai:TagsPerDay", 0))
        {
            (await RunAsync()).Status.ShouldBe("off");
        }

        (await RelatedAsync(First)).ShouldBe(Second + "|true");
        (await RelatedAsync(Second)).ShouldBe("|false");
        Server.TextSource.PackagesAsked.Skip(pages).ShouldBe([First, Second], ignoreOrder: true);

        Server.TextSource.Packages[Second] = [];
        await RunAsync();
        Server.TextSource.PackagesAsked.Count.ShouldBe(pages + 2, "the one that failed waits a day, the other is read");
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET related_tried_at = now() - interval '25 hours' WHERE bill_number = @b", ("b", Second));
        await RunAsync();
        (await RelatedAsync(Second)).ShouldBe("|true", "a page that lists no other bill is read too");
        Server.TextSource.PackagesAsked.Count.ShouldBe(pages + 3);
        Server.Assistant.Tagged.Count.ShouldBe(requests);
    }

    /// <summary>Design 8.13.5: those under "Kelias Seime" are not named again.</summary>
    [Fact]
    public async Task Bills_considered_together_are_not_among_the_similar_ones()
    {
        using var staff = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(staff.Browser, First, Second, Third);
        (Server.Assistant.Tags[First], Server.Assistant.Tags[Second], Server.Assistant.Tags[Third]) = ("šeima", "šeima", "šeima");
        (await RunAsync()).Tagged.ShouldBe(3);
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.agenda_item (id, sitting_id, bill_id, number, title, stage, position, listed)
            SELECT i.id, (SELECT a.sitting_id FROM parliament.vote v JOIN parliament.agenda_item a ON a.id = v.agenda_item_id WHERE v.id = 99100101),
                   (SELECT id FROM parliament.bill WHERE number = i.bill), i.number, 'Kartu svarstoma', 'Svarstymas', NULL, true
            FROM (VALUES (99403201, '1 -  8. 1.', @a), (99403202, '1 -  8. 2.', @b)) AS i(id, number, bill)
            """,
            ("a", First), ("b", Second));

        using var visitor = Server.NewBrowser();
        (await visitor.GetJsonAsync<List<SimilarBillResponse>>(AppealRoutes.SimilarOf(First))).ShouldHaveSingleItem().Number.ShouldBe(Third);
        (await visitor.GetJsonAsync<List<SimilarBillResponse>>(AppealRoutes.SimilarOf(Third))).Select(b => b.Number).ShouldBe([First, Second], ignoreOrder: true);
        var page = await PageAsync(visitor, "/seimas/" + First);
        page.ShouldContain($"id=\"similar-{Third}\"");
        page.ShouldNotContain($"id=\"similar-{Second}\"");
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
        var similar = (await visitor.GetJsonAsync<List<SimilarBillResponse>>(AppealRoutes.SimilarOf(First))).ShouldHaveSingleItem();
        similar.ShouldBe(new SimilarBillResponse(Second, "Keičiama tvarka " + Second, false, similar.Tags));
        similar.Tags.ShouldBe(["šeima", "vaikai"], "every tag both have");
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
        feed.ShouldContain($"id=\"tags-similar-bill-{Second}\"", customMessage: "a bill has its tags on the line of its number");
        var why = feed[feed.IndexOf("Panašus į", StringComparison.Ordinal)..];
        (why.Contains(">#šeima</a>") && why.Contains(">#vaikai</a>")).ShouldBeTrue("the shared ones are all told");

        await member.FollowBillAsync(Second);
        (await PageAsync(member, "/veikla")).ShouldNotContain("similar-feed", Case.Sensitive, "both are followed, and the third is not like them");
    }

    /// <summary>Design 8.35.5: "Man neaktualu" is the member's own, holds until they take it back or follow the bill, and goes with the account.</summary>
    [Fact]
    public async Task A_suggestion_that_is_not_for_the_member_is_not_made_to_them_again()
    {
        using var staff = await StaffMembers.SharedAsync(Server, Database, "moderator");
        await DescribeAsync(staff.Browser, First, Second, Third);
        (Server.Assistant.Tags[First], Server.Assistant.Tags[Second], Server.Assistant.Tags[Third]) = ("šeima, vaikai", "šeima, vaikai", "šeima, vaikai");
        (await RunAsync()).Tagged.ShouldBe(3);
        var (member, email) = await Server.MemberAsync();
        using var _m = member;
        var (other, _) = await Server.MemberAsync();
        using var _o = other;
        await member.FollowBillAsync(First);
        await other.FollowBillAsync(First);

        async Task<List<string>> SuggestedAsync(TestBrowser to) => Ids().Matches(await PageAsync(to, "/veikla")).Select(m => m.Groups[1].Value).ToList();
        async Task<HttpStatusCode> MarkAsync(HttpMethod method, TestBrowser by, string bill)
        {
            using var marked = await by.SendAsync(method, ApiRoutes.Me.SimilarHiddenOf(bill));
            return marked.StatusCode;
        }

        (await SuggestedAsync(member)).ShouldBe([Second, Third], ignoreOrder: true);
        (await PageAsync(member, "/veikla")).ShouldContain($"id=\"hide-{Second}\"");

        (await MarkAsync(HttpMethod.Put, member, Second.ToLowerInvariant())).ShouldBe(HttpStatusCode.NoContent);
        (await MarkAsync(HttpMethod.Put, member, Second)).ShouldBe(HttpStatusCode.NoContent, "a second press changes nothing");
        (await SuggestedAsync(member)).ShouldBe([Third]);
        (await SuggestedAsync(other)).ShouldBe([Second, Third], ignoreOrder: true, "another member's are as they were");
        (await PageAsync(member, "/seimas/" + First)).ShouldContain($"id=\"similar-{Second}\"", customMessage: "the bill's page is the same for everyone");
        (await member.Client.GetStringAsync(ApiRoutes.Me.Export, TestContext.Current.CancellationToken)).ShouldContain("hiddenSuggestions");

        (await MarkAsync(HttpMethod.Delete, member, Second)).ShouldBe(HttpStatusCode.NoContent);
        (await SuggestedAsync(member)).ShouldBe([Second, Third], ignoreOrder: true, "taken back");

        // Followed after all, and no longer: suggested as before.
        (await MarkAsync(HttpMethod.Put, member, Second)).ShouldBe(HttpStatusCode.NoContent);
        await member.FollowBillAsync(Second);
        (await MarkAsync(HttpMethod.Delete, member, First)).ShouldBe(HttpStatusCode.NoContent, "there is nothing to take back");
        (await member.SendAsync(HttpMethod.Delete, Lt2.Api.Contracts.Follows.FollowRoutes.BillOf(Second))).Dispose();
        (await SuggestedAsync(member)).ShouldBe([Second, Third], ignoreOrder: true);

        (await MarkAsync(HttpMethod.Put, member, "XVP-9999")).ShouldBe(HttpStatusCode.NotFound);
        using var visitor = Server.NewBrowser();
        (await MarkAsync(HttpMethod.Put, visitor, Second)).ShouldBe(HttpStatusCode.Unauthorized);

        (await MarkAsync(HttpMethod.Put, member, Third)).ShouldBe(HttpStatusCode.NoContent);
        var user = await Database.UserIdAsync(email);
        Task<long> KeptAsync() => Database.ScalarAsync<long>("SELECT count(*) FROM notify.hidden_suggestion WHERE user_id = @u", ("u", user));
        (await KeptAsync()).ShouldBe(1);
        (await member.SendAsync(HttpMethod.Delete, ApiRoutes.Me.Root)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await KeptAsync()).ShouldBe(0);
    }

    [GeneratedRegex("(?<= id=\")tags-[^\"]+(?=\")")]
    private static partial Regex TagLineId();

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex Token();

    [GeneratedRegex("id=\"similar-bill-([^\"]+)\"")]
    private static partial Regex Ids();
}
