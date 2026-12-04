using System.Net;
using System.Net.Http.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.32.2 and 8.32.3 over HTTP: a moderator or an administrator in a staff-passkey session previews a committee day's
/// lines (nothing stored) and saves them as that committee day's whole list (unknown bills are created, the committee becomes
/// each bill's main committee, a bill missing from the list leaves the day, other committees and days are untouched), audited;
/// and enters a main committee's conclusion, replaced when sent again. Invented numbers XVP-92xx only, removed after each test.
/// </summary>
public sealed class CommitteeEntryTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Budget = "biudzeto-ir-finansu-komitetas";
    private const string Social = "socialiniu-reikalu-ir-darbo-komitetas";
    private const string Page = "https://www.lrs.lt/sip/portal.show?p_r=35763&p_k=1&p_a=sale_kom_darbotvarke&p_kom=412";
    private const string Conclusion = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/00000000aaaa11f1aaaa000000000920";

    /// <summary>A day of its own, within the 31 days ahead.</summary>
    private static DateOnly Day => ReasonsToComeSteps.VilniusToday().AddDays(20);

    public async ValueTask InitializeAsync() => await ForgetAsync();

    public async ValueTask DisposeAsync() => await ForgetAsync();

    [Fact]
    public async Task A_committee_day_is_previewed_then_saved_creating_bills_and_making_the_committee_their_main_one()
    {
        using var moderator = await ModeratorAsync();
        var since = await Database.ScalarAsync<DateTime>("SELECT clock_timestamp()");
        const string lines = "XVP-9201 | svarstymas | Išgalvoto įstatymo projektas\nXVP-9202(2) | pateikimas | Kitas išgalvotas projektas";

        var preview = await PreviewAsync(moderator.Browser, Budget, Day, Page, lines);
        preview.Saved.ShouldBeFalse();
        preview.Committee.ShouldBe(new CommitteeRefResponse(Budget, "Biudžeto ir finansų komitetas"));
        (preview.Added, preview.Created).ShouldBe((2, 2));
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_item")).ShouldBe(0, "a preview stores nothing");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.bill WHERE number LIKE 'XVP-92%'")).ShouldBe(0);

        var saved = await SaveAsync(moderator.Browser, Budget, Day, Page, lines);
        saved.Saved.ShouldBeTrue();
        saved.Bills.Select(b => (b.Number, b.Stage, b.Created)).ShouldBe([("XVP-9201", BillStages.Consideration, true), ("XVP-9202", BillStages.Presentation, true)]);
        (await Database.ScalarAsync<string>(
                """
                SELECT string_agg(b.number || ' ' || i.position || ' ' || coalesce(i.stage, '-') || ' ' || (b.lead_committee_id = i.body_id), ' | ' ORDER BY i.position)
                FROM parliament.committee_item i JOIN parliament.bill b ON b.id = i.bill_id WHERE i.day = @d AND i.gone_at IS NULL
                """,
                ("d", Day)))
            .ShouldBe("XVP-9201 1 consideration true | XVP-9202 2 presentation true");
        (await Database.ScalarAsync<string>("SELECT rows || ' ' || added || ' ' || created_bills || ' ' || (body = @body) FROM parliament.committee_entry", ("body", lines)))
            .ShouldBe("2 2 2 true", "kept as sent");

        // Listed under the form.
        var work = await GetAsync<CommitteeWorkResponse>(moderator.Browser, ParliamentRoutes.CommitteeWork);
        work.Committees.Select(c => c.Slug).ShouldBe([Budget, Social]);
        var day = work.Days.Single(d => d.Day == Day);
        (day.Committee.Slug, day.SourceUrl).ShouldBe((Budget, Page));
        day.Bills.ShouldBe(["XVP-9201", "XVP-9202"]);
        day.LastSaved.ShouldNotBeNull();

        // The public import log lists the day under what was entered that day, with the committee, never who (design 7.2).
        using (var visitor = NewBrowser())
        {
            var log = await visitor.GetJsonAsync<Lt2.Api.Contracts.Meta.ImportLogResponse>(ParliamentRoutes.ImportLogOf(null));
            var entry = log.Entries.Single(e => e.Kind == "committee-agenda-entered" && e.Day == Day);
            entry.Committee.ShouldBe(new CommitteeRefResponse(Budget, "Biudžeto ir finansų komitetas"));
            (entry.Agenda!.Rows, entry.Agenda.Added, entry.Agenda.CreatedBills).ShouldBe((2, 2, 2));
            var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimo-duomenys"));
            html.ShouldContain("Įvestos komitetų darbotvarkės");
            html.ShouldContain($"<a href=\"/komitetai/{Budget}\">Biudžeto ir finansų komitetas</a>, {Lt2.Web.Client.Display.Day(Day)}: projektų: 2");
        }

        // A bill only on a committee's agenda, created by the entry, is an active bill: /projektai lists it under its main committee.
        using (var visitor = NewBrowser())
        {
            var listed = await visitor.GetJsonAsync<Lt2.Api.Contracts.Appeals.BillListResponse>(
                AppealRoutes.AppealsList(null, false, false, null, limit: 200, committee: Budget));
            listed.Items.Select(i => i.Bill.Number).ShouldContain("XVP-9201");
        }

        // Another committee's day, then the first committee's day again: a missing bill leaves only that committee's day, and
        // the latest entry decides the main committee.
        await SaveAsync(moderator.Browser, Social, Day, Page, "XVP-9202 | svarstymas | Kitas išgalvotas projektas");
        var again = await SaveAsync(moderator.Browser, Budget, Day, Page, "XVP-9201 | priėmimas | Išgalvoto įstatymo projektas");
        (again.StageChanged, again.Removed).ShouldBe((1, 1));
        again.RemovedNumbers.ShouldBe(["XVP-9202"]);
        (await Database.ScalarAsync<string>(
                """
                SELECT string_agg(b.number || ' ' || o.slug || ' ' || coalesce(i.stage, '-'), ' | ' ORDER BY b.number, o.slug)
                FROM parliament.committee_item i JOIN parliament.bill b ON b.id = i.bill_id JOIN parliament.body o ON o.id = i.body_id
                WHERE i.gone_at IS NULL
                """))
            .ShouldBe($"XVP-9201 {Budget} adoption | XVP-9202 {Social} consideration");
        (await Database.ScalarAsync<string>("SELECT o.slug FROM parliament.bill b JOIN parliament.body o ON o.id = b.lead_committee_id WHERE b.number = 'XVP-9202'"))
            .ShouldBe(Social);

        // An empty list takes every bill off that committee's day.
        (await SaveAsync(moderator.Browser, Social, Day, Page, "")).Removed.ShouldBe(1);

        // Audited: the committee, the day, the page and the counts.
        (await Database.ScalarAsync<string>(
                "SELECT string_agg(action || ' ' || (details->>'rows') || ' ' || (details->>'createdBills'), ' | ' ORDER BY occurred_at) FROM audit.event WHERE target = @t AND occurred_at >= @since",
                ("t", $"committee:{Budget}:{Day:yyyy-MM-dd}"), ("since", since)))
            .ShouldBe("committee-agenda.entered 2 2 | committee-agenda.entered 1 0");
    }

    [Fact]
    public async Task Refused_committee_day_address_and_lines_store_nothing()
    {
        using var moderator = await ModeratorAsync();
        var today = ReasonsToComeSteps.VilniusToday();
        foreach (var (committee, day, source, lines, code) in new[]
                 {
                     ("kulturos-komitetas", Day, Page, "XVP-9203 | svarstymas | Projektas", "committee-entry.committee"),
                     (Budget, today.AddDays(-8), Page, "XVP-9203 | svarstymas | Projektas", "committee-entry.day"),
                     (Budget, today.AddDays(32), Page, "XVP-9203 | svarstymas | Projektas", "committee-entry.day"),
                     (Budget, Day, "https://lrs.lt.test/darbotvarke", "XVP-9203 | svarstymas | Projektas", "committee-entry.source"),
                 })
        {
            using var preview = await moderator.Browser.PostAsync(
                ParliamentRoutes.CommitteeEntryPreview, new CommitteeEntryPreviewRequest { Committee = committee, Day = day, SourceUrl = source, Lines = lines });
            await preview.ShouldBeProblemAsync(HttpStatusCode.BadRequest, code);
        }

        using (var save = await moderator.Browser.SendAsync(
                   HttpMethod.Put, ParliamentRoutes.CommitteeEntryDayOf(Budget, Day), new CommitteeEntryRequest { SourceUrl = Page, Lines = "XVP-9203 svarstymas" }))
        {
            await save.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "committee-entry.lines");
        }

        // Seven days back is accepted.
        (await PreviewAsync(moderator.Browser, Budget, today.AddDays(-7), Page, "XVP-9203 | svarstymas | Projektas")).Bills.Count.ShouldBe(1);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_entry")).ShouldBe(0);
    }

    [Fact]
    public async Task A_conclusion_is_stored_replaced_when_sent_again_and_makes_the_committee_the_bills_main_one()
    {
        using var moderator = await ModeratorAsync();
        await SaveAsync(moderator.Browser, Social, Day, Page, "XVP-9204 | svarstymas | Išgalvoto įstatymo projektas");
        var day = ReasonsToComeSteps.VilniusToday().AddDays(-2);
        var request = new CommitteeConclusionRequest
        {
            BillNumber = "XVP-9204", Committee = Budget, Day = day, Decision = CommitteeDecisions.Approve, Consensus = true, SourceUrl = Conclusion,
        };

        var first = await SaveConclusionAsync(moderator.Browser, request);
        (first.BillNumber, first.BillTitle, first.Committee.Slug, first.Decision, first.Consensus).ShouldBe(("XVP-9204", "Išgalvoto įstatymo projektas", Budget, "approve", true));
        var again = await SaveConclusionAsync(moderator.Browser, request with { Decision = CommitteeDecisions.Return, Consensus = false, For = 5, Against = 2, Abstain = 1 });
        (again.For, again.Against, again.Abstain).ShouldBe((5, 2, 1));
        (await Database.ScalarAsync<string>(
                "SELECT string_agg(decision || ' ' || consensus || ' ' || votes_for || ' ' || votes_against || ' ' || votes_abstain, ' | ') FROM parliament.committee_conclusion"))
            .ShouldBe("return false 5 2 1", "one per bill, committee and day");
        (await Database.ScalarAsync<string>("SELECT o.slug FROM parliament.bill b JOIN parliament.body o ON o.id = b.lead_committee_id WHERE b.number = 'XVP-9204'"))
            .ShouldBe(Budget, "the latest conclusion decides the main committee");
        (await GetAsync<CommitteeWorkResponse>(moderator.Browser, ParliamentRoutes.CommitteeWork)).Conclusions.ShouldContain(c => c.BillNumber == "XVP-9204" && c.Decision == "return");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'committee-conclusion.entered' AND target = 'bill:XVP-9204'")).ShouldBe(2);

        // The result and the decision are refused by the API's validator first; the module checks them too (CommitteeEntryRulesTests).
        foreach (var (bad, code) in new (CommitteeConclusionRequest, string)[]
                 {
                     (request with { BillNumber = "XVP-9299" }, "committee-conclusion.bill"),
                     (request with { Day = ReasonsToComeSteps.VilniusToday().AddDays(1) }, "committee-conclusion.day"),
                     (request with { Consensus = false, For = 3 }, "validation"),
                     (request with { Consensus = false, For = 31, Against = 0, Abstain = 0 }, "validation"),
                     (request with { Decision = "postpone" }, "validation"),
                     (request with { SourceUrl = Page }, "committee-conclusion.source"),
                     (request with { Committee = "kulturos-komitetas" }, "committee-entry.committee"),
                 })
        {
            using var response = await moderator.Browser.SendAsync(HttpMethod.Put, ParliamentRoutes.CommitteeConclusion, bad);
            await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, code);
        }
    }

    [Fact]
    public async Task Only_staff_in_a_staff_passkey_session_enter_committees_and_the_tab_has_its_form()
    {
        using var moderator = await ModeratorAsync();
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        const string line = "XVP-9205 | svarstymas | Projektas";
        foreach (var (who, browser) in new[] { ("member", member), ("visitor", NewBrowser()) })
        {
            using var read = await browser.Client.GetAsync(ParliamentRoutes.CommitteeWork);
            read.StatusCode.ShouldBeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized], who);
            using var preview = await browser.PostAsync(ParliamentRoutes.CommitteeEntryPreview, new CommitteeEntryPreviewRequest { Committee = Budget, Day = Day, SourceUrl = Page, Lines = line });
            preview.StatusCode.ShouldBeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized], who);
            using var save = await browser.SendAsync(HttpMethod.Put, ParliamentRoutes.CommitteeEntryDayOf(Budget, Day), new CommitteeEntryRequest { SourceUrl = Page, Lines = line });
            save.StatusCode.ShouldBeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized], who);
            using var conclusion = await browser.SendAsync(HttpMethod.Put, ParliamentRoutes.CommitteeConclusion, new CommitteeConclusionRequest
            {
                BillNumber = "XVP-0412", Committee = Budget, Day = ReasonsToComeSteps.VilniusToday(), Decision = "approve", Consensus = true, SourceUrl = Conclusion,
            });
            conclusion.StatusCode.ShouldBeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized], who);
        }

        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_entry")).ShouldBe(0);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_conclusion")).ShouldBe(0);

        var page = WebUtility.HtmlDecode(await moderator.Browser.Client.GetStringAsync(ParliamentRoutes.CommitteeEntryPage));
        foreach (var id in new[]
                 {
                     "committee-entry-committee", "committee-entry-day", "committee-entry-source", "committee-entry-lines", "committee-entry-preview",
                     "committee-entry-save", "committee-conclusion-bill", "committee-conclusion-decision", "committee-conclusion-consensus",
                     "committee-conclusion-source", "committee-conclusion-save", "committee-days", "committee-conclusions",
                 })
        {
            page.ShouldContain($"id=\"{id}\"");
        }

        page.ShouldNotContain("type=\"date\"");
        WebUtility.HtmlDecode(await moderator.Browser.Client.GetStringAsync("/moderavimas")).ShouldContain($"href=\"{ParliamentRoutes.CommitteeEntryPage}\" id=\"committee-entry-link\"");
    }

    private static async Task<CommitteeEntryResponse> PreviewAsync(TestBrowser browser, string committee, DateOnly day, string source, string lines)
    {
        using var response = await browser.PostAsync(
            ParliamentRoutes.CommitteeEntryPreview, new CommitteeEntryPreviewRequest { Committee = committee, Day = day, SourceUrl = source, Lines = lines });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CommitteeEntryResponse>())!;
    }

    private static async Task<CommitteeEntryResponse> SaveAsync(TestBrowser browser, string committee, DateOnly day, string source, string lines)
    {
        using var response = await browser.SendAsync(HttpMethod.Put, ParliamentRoutes.CommitteeEntryDayOf(committee, day), new CommitteeEntryRequest { SourceUrl = source, Lines = lines });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CommitteeEntryResponse>())!;
    }

    private static async Task<CommitteeConclusionResponse> SaveConclusionAsync(TestBrowser browser, CommitteeConclusionRequest request)
    {
        using var response = await browser.SendAsync(HttpMethod.Put, ParliamentRoutes.CommitteeConclusion, request);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CommitteeConclusionResponse>())!;
    }

    private static async Task<T> GetAsync<T>(TestBrowser browser, string url)
    {
        using var response = await browser.Client.GetAsync(url);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"{url}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Removes what the tests made: the committee rows, entries and conclusions, and the bills XVP-92xx.</summary>
    private async Task ForgetAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.committee_conclusion");
        await Database.ExecuteAsync("DELETE FROM parliament.committee_item");
        await Database.ExecuteAsync("DELETE FROM parliament.committee_entry");
        await Database.ExecuteAsync("DELETE FROM appeals.bill_card WHERE bill_number LIKE 'XVP-92%'");
        await Database.ExecuteAsync("DELETE FROM parliament.bill WHERE number LIKE 'XVP-92%'");
    }
}
