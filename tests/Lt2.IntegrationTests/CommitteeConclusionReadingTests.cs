using System.Net;
using System.Net.Http.Json;
using System.Text;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Audit;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Parliament;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.32.3, "Reading the conclusions": the worker reads each main committee's conclusion the import found on e-seimas
/// (a stand-in handler here: nothing calls e-seimas) and saves it as the bill's conclusion by the system; one it cannot read
/// or match is noted for /seimo-duomenys and changes nothing; a fetch that fails is tried again. Invented XVP-93xx only,
/// removed after each test.
/// </summary>
public sealed class CommitteeConclusionReadingTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Id = "00000000bbbb11f1bbbb000000009301";
    private const string Portal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + Id;

    private static DateOnly Day => ReasonsToComeSteps.VilniusToday().AddDays(-3);

    private const string Search = "https://e-seimas.lrs.lt/portal/documentSearch/lt";

    private readonly Text _text = new();

    public async ValueTask InitializeAsync()
    {
        await ForgetAsync();
        // The other bills' conclusions are not looked up here (design 8.33.2).
        await Database.ExecuteAsync("UPDATE parliament.bill SET conclusions_sought_at = now()");
        await Database.ExecuteAsync("INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), 'XVP-9301', 'Išgalvoto įstatymo projektas')");
        await Database.ExecuteAsync(
            "INSERT INTO parliament.conclusion_document (id, bill_number, found_at, status, attempts) VALUES (@i, 'XVP-9301', now(), 'pending', 0)", ("i", Id));
    }

    public async ValueTask DisposeAsync() => await ForgetAsync();

    private static string Conclusion(string committee, string number, string decision, string vote) =>
        $"<html><body><p>LIETUVOS RESPUBLIKOS SEIMO {committee}</p><p>PAGRINDINIO KOMITETO IŠVADA</p>"
        + $"<p>DĖL IŠGALVOTO ĮSTATYMO PROJEKTO NR. {number}</p><p>{Day:yyyy-MM-dd} Nr. 108-P-12</p>"
        + $"<p>7.2. Sprendimas: {decision}</p><p>8. Balsavimo rezultatai: {vote}</p></body></html>";

    [Fact]
    public async Task A_conclusion_is_read_once_and_saved_by_the_system_as_the_bills_conclusion()
    {
        var since = DateTimeOffset.UtcNow; // the audit log keeps what the other tests of this class saved
        _text.Html = Conclusion("biudžeto ir finansų komitetas", "XVP-9301(2)", "grąžinti iniciatoriams tobulinti", "už – 5, prieš – 2, susilaikė – 1");

        var outcome = (await RunAsync()).ShouldHaveSingleItem();
        (outcome.Status, outcome.Day).ShouldBe((ConclusionDocumentStatuses.Saved, (DateOnly?)Day));
        (await Database.ScalarAsync<string>(
                """
                SELECT o.slug || ' ' || c.day || ' ' || c.decision || ' ' || c.consensus || ' ' || c.votes_for || '/' || c.votes_against || '/' || c.votes_abstain
                    || ' ' || c.source_url || ' ' || coalesce(c.entered_by::text, 'system')
                FROM parliament.committee_conclusion c JOIN parliament.body o ON o.id = c.body_id JOIN parliament.bill b ON b.id = c.bill_id
                WHERE b.number = 'XVP-9301'
                """))
            .ShouldBe($"biudzeto-ir-finansu-komitetas {Day:yyyy-MM-dd} return false 5/2/1 {Portal} system");
        (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM audit.event WHERE action = 'committee-conclusion.entered' AND target = 'bill:XVP-9301' AND actor_user_id IS NULL AND occurred_at >= @s", ("s", since)))
            .ShouldBe(1, "audited by the system");
        (await Database.ScalarAsync<bool>("SELECT body IS NOT NULL FROM parliament.conclusion_document WHERE id = @i", ("i", Id))).ShouldBeTrue("its text kept raw");

        (await RunAsync()).ShouldBeEmpty("read once");
        _text.Asked.ShouldBe(1);
    }

    [Fact]
    public async Task A_conclusion_of_a_committee_the_site_does_not_have_is_noted_and_changes_nothing()
    {
        _text.Html = Conclusion("išgalvotų reikalų komitetas", "XVP-9301", "pritarti", "bendru sutarimu");

        var outcome = (await RunAsync()).ShouldHaveSingleItem();
        (outcome.Status, outcome.Problem, outcome.Detail).ShouldBe((ConclusionDocumentStatuses.Failed, (string?)ReadingProblems.NoCommittee, (string?)"išgalvotų reikalų komitetas"));
        (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM parliament.committee_conclusion c JOIN parliament.bill b ON b.id = c.bill_id WHERE b.number = 'XVP-9301'")).ShouldBe(0);
        (await Database.ScalarAsync<string>("SELECT source || ' ' || code || ' ' || detail FROM parliament.reading_problem WHERE address = @u", ("u", Portal)))
            .ShouldBe("committee-conclusion no-committee išgalvotų reikalų komitetas");
        (await RunAsync()).ShouldBeEmpty("not tried again");
    }

    [Fact]
    public async Task A_conclusion_naming_another_bill_is_noted_and_changes_nothing()
    {
        _text.Html = Conclusion("Biudžeto ir finansų komitetas", "XVP-0412", "pritarti", "bendru sutarimu");

        (await RunAsync()).ShouldHaveSingleItem().Problem.ShouldBe(ReadingProblems.OtherBill);
        (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM parliament.committee_conclusion c JOIN parliament.bill b ON b.id = c.bill_id WHERE b.number = 'XVP-9301'")).ShouldBe(0);
    }

    [Fact]
    public async Task A_fetch_that_fails_is_tried_again_and_after_five_fails_for_good()
    {
        _text.Status = HttpStatusCode.NotFound;

        for (var i = 1; i < 5; i++)
        {
            var outcome = (await RunAsync()).ShouldHaveSingleItem();
            (outcome.Status, outcome.Problem, outcome.Detail).ShouldBe((ConclusionDocumentStatuses.Pending, (string?)ReadingProblems.FetchFailed, (string?)"HTTP 404"));
        }

        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(ConclusionDocumentStatuses.Failed);
        (await RunAsync()).ShouldBeEmpty();
        (await Database.ScalarAsync<int>("SELECT times FROM parliament.reading_problem WHERE address = @u", ("u", Portal))).ShouldBe(5, "one line, counted");
    }

    /// <summary>
    /// Design 8.33.2 (owner, 2026-12-23): the conclusions of a bill with an MP's proposal are looked up by its number once, their lines on the
    /// proposals are kept with them, and the bill's page and the API give the committee's opinion beside the proposal, which stays open.
    /// </summary>
    [Fact]
    public async Task An_older_conclusion_is_found_by_the_bills_number_and_its_opinion_stands_beside_the_proposal()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.conclusion_document WHERE id = @i", ("i", Id));
        var proposal = Guid.NewGuid();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn)
            SELECT @p, id, 'XVP-9301', @d, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/pasiulymas9301', false FROM parliament.bill WHERE number = 'XVP-9301';
            INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id) VALUES (@p, 1, 'Jonas Petraitis', NULL);
            """, ("p", proposal), ("d", Day.AddDays(-5)));
        _text.Found = Id;
        _text.Html = Conclusion("Biudžeto ir finansų komitetas", "XVP-9301", "pritarti", "bendru sutarimu").Replace(
            "<p>7.2.",
            "<table><tr><td rowspan=2>Eil. Nr.</td><td rowspan=2>Pasiūlymo teikėjas, data</td><td colspan=3>Siūloma keisti</td><td rowspan=2>Pasiūlymo turinys</td><td rowspan=2>Komiteto nuomonė</td></tr>"
            + $"<tr><td>str.</td><td>str. d.</td><td>p.</td></tr><tr><td>1.</td><td>Seimo narys J.Petraitis, {Day.AddDays(-6):yyyy-MM-dd}</td><td>5</td><td></td><td></td><td>…</td><td>Nepritarti.</td></tr></table><p>7.2.",
            StringComparison.Ordinal);

        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(ConclusionDocumentStatuses.Saved);
        _text.SearchForm.ShouldContain("f%3AparamAdoptionNo=XVP-9301");
        (_text.Searches, _text.Asked).ShouldBe((1, 1));
        using var visitor = NewBrowser();
        var shown = (await visitor.GetJsonAsync<BillProposalsResponse>(ParliamentRoutes.BillProposalsByNumber("XVP-9301"))).Items.ShouldHaveSingleItem();
        shown.Opinion.ShouldNotBeNull().ShouldSatisfyAllConditions(
            o => o.Url.ShouldBe(Portal), o => o.Parts.ShouldBe([new ProposalOpinionPartResponse("rejected", null)]));
        shown.Decisions.ShouldBeEmpty("an opinion decides nothing");
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/XVP-9301")).ShouldContain("Pagrindinio komiteto nuomonė</a>: nepritarti");

        (await RunAsync()).ShouldBeEmpty();
        (_text.Searches, _text.Asked).ShouldBe((1, 1), "looked up and read once");

        // Read by an older reading: read again from the kept text, asking e-seimas nothing.
        await Database.ExecuteAsync("UPDATE parliament.conclusion_document SET opinions_version = 0 WHERE id = @i", ("i", Id));
        await Database.ExecuteAsync("DELETE FROM parliament.conclusion_opinion WHERE document_id = @i", ("i", Id));
        (await RunAsync()).ShouldBeEmpty("the conclusion itself was saved before");
        (await Database.ScalarAsync<string>("SELECT makers || '|' || part || '|' || opinion FROM parliament.conclusion_opinion WHERE document_id = @i", ("i", Id)))
            .ShouldBe("Seimo narys J.Petraitis|5 straipsnis|rejected");
        _text.Asked.ShouldBe(1);
    }

    /// <summary>One only on proposals made since the committee's conclusion decides on the bill nothing: its lines are kept, and it is no fault.</summary>
    [Fact]
    public async Task An_additional_conclusion_only_on_proposals_is_kept_and_not_noted_as_unread()
    {
        _text.Html = Conclusion("Biudžeto ir finansų komitetas", "XVP-9301", "pritarti", "bendru sutarimu").Replace("KOMITETO IŠVADA", "KOMITETO PAPILDOMA IŠVADA", StringComparison.Ordinal);
        _text.Html = _text.Html[.._text.Html.IndexOf("<p>7.", StringComparison.Ordinal)]
            + "<table><tr><td>Pasiūlymo teikėjas, data</td><td>Siūloma keisti</td><td>Komiteto sprendimas</td><td>Argumentai</td></tr>"
            + $"<tr><td>Seimo narė Ona Jonaitienė, {Day:yyyy-MM-dd}</td><td>4</td><td>Nepritarti.</td><td>Balsavimo rezultatai: už – 1, prieš – 0, susilaikė – 9.</td></tr></table></body></html>";

        (await RunAsync()).ShouldHaveSingleItem().ShouldSatisfyAllConditions(o => o.Status.ShouldBe(ConclusionDocumentStatuses.Skipped), o => o.Problem.ShouldBeNull());
        (await Database.ScalarAsync<string>("SELECT opinion FROM parliament.conclusion_opinion WHERE document_id = @i", ("i", Id))).ShouldBe("rejected");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_conclusion c JOIN parliament.bill b ON b.id = c.bill_id WHERE b.number = 'XVP-9301'")).ShouldBe(0);
    }

    /// <summary>A better reading takes up the conclusions an older one could not read, from their kept texts.</summary>
    [Fact]
    public async Task One_that_could_not_be_read_is_read_again_from_its_kept_text_when_the_reading_changes()
    {
        await Database.ExecuteAsync("UPDATE parliament.conclusion_document SET bill_number = 'XVP-9302' WHERE id = @i", ("i", Id));
        _text.Html = Conclusion("Biudžeto ir finansų komitetas", "XVP-9301", "pritarti", "bendru sutarimu");
        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(ConclusionDocumentStatuses.Failed);
        (await RunAsync()).ShouldBeEmpty();

        await Database.ExecuteAsync("UPDATE parliament.conclusion_document SET bill_number = 'XVP-9301', opinions_version = 0 WHERE id = @i", ("i", Id));
        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(ConclusionDocumentStatuses.Saved);
        _text.Asked.ShouldBe(1);
    }

    [Fact]
    public async Task A_failed_search_is_noted_and_tried_again_at_the_next_run()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.conclusion_document WHERE id = @i", ("i", Id));
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn)
            SELECT '00000000-0000-4000-8000-000000009301', id, 'XVP-9301', @d, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/pasiulymas9301', false FROM parliament.bill WHERE number = 'XVP-9301';
            INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id) VALUES ('00000000-0000-4000-8000-000000009301', 1, 'Jonas Petraitis', NULL);
            """, ("d", Day));

        (await RunAsync()).ShouldBeEmpty();
        (await Database.ScalarAsync<string>("SELECT code || ' ' || detail FROM parliament.reading_problem WHERE address = @u", ("u", Search))).ShouldBe("search-failed no-results");
        await RunAsync();
        _text.Searches.ShouldBe(2);
    }

    /// <summary>
    /// Design 8.33.3 (owner, 2026-12-23): a moderator has one bill's conclusions looked up and read now, over HTTP, whatever became of
    /// the bill; within the hour nothing is asked again; one the worker gave up on is read; and it is audited.
    /// </summary>
    [Fact]
    public async Task A_moderator_has_a_bills_conclusions_looked_up_and_read_now()
    {
        var since = DateTimeOffset.UtcNow;
        await using var host = new WebHost(Database, _text);
        using var moderator = await StaffMembers.ActiveAsync(host, Database, "moderator");
        var path = ParliamentRoutes.BillConclusionsOf("XVP-9301");
        await Database.ExecuteAsync("DELETE FROM parliament.conclusion_document WHERE id = @i", ("i", Id));
        await Database.ExecuteAsync("UPDATE parliament.bill SET conclusions_sought_at = now() - interval '2 hours' WHERE number = 'XVP-9301'");
        (_text.Found, _text.Status) = (Id, HttpStatusCode.NotFound);
        _text.Html = Conclusion("Biudžeto ir finansų komitetas", "XVP-9301", "pritarti", "bendru sutarimu");

        await (await moderator.Browser.SendAsync(HttpMethod.Post, path)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "conclusions.not-fetched");
        await Database.ExecuteAsync("UPDATE parliament.conclusion_document SET status = 'failed', attempts = 5 WHERE id = @i", ("i", Id));
        _text.Status = HttpStatusCode.OK;
        for (var i = 0; i < 2; i++)
        {
            var response = await moderator.Browser.SendAsync(HttpMethod.Post, path);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await response.Content.ReadFromJsonAsync<BillConclusionsResponse>(TestContext.Current.CancellationToken)).ShouldBe(new BillConclusionsResponse(1, 1));
        }

        (_text.Searches, _text.Asked).ShouldBe((1, 2), "searched once within the hour, and read once it was given");
        (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM parliament.committee_conclusion c JOIN parliament.bill b ON b.id = c.bill_id WHERE b.number = 'XVP-9301' AND c.decision = 'approve'")).ShouldBe(1);
        (await Database.ScalarAsync<string>("SELECT string_agg(details::text, ';' ORDER BY occurred_at) FROM audit.event WHERE action = 'moderation.conclusions.look-up' AND target = 'bill:XVP-9301' AND actor_user_id IS NOT NULL AND occurred_at >= @s", ("s", since)))
            .ShouldBe("""{"read": 0, "found": 1};{"read": 1, "found": 1};{"read": 1, "found": 1}""");
        await (await moderator.Browser.SendAsync(HttpMethod.Post, ParliamentRoutes.BillConclusionsOf("XVP-9399"))).ShouldBeProblemAsync(HttpStatusCode.NotFound, "bill.not-found");
    }

    /// <summary>The worker and a moderator do not read the same bill's conclusions at once: whoever comes second leaves them.</summary>
    [Fact]
    public async Task One_run_at_a_time_reads_a_bills_conclusions()
    {
        await using var host = new WebHost(Database, _text);
        using var moderator = await StaffMembers.ActiveAsync(host, Database, "moderator");
        _text.Html = Conclusion("Biudžeto ir finansų komitetas", "XVP-9301", "pritarti", "bendru sutarimu");
        await using (var other = new NpgsqlConnection(Database.WorkerConnectionString))
        {
            await other.OpenAsync(TestContext.Current.CancellationToken);
            await using var take = new NpgsqlCommand("SELECT pg_advisory_lock(hashtextextended('parliament.conclusions:XVP-9301', 0))", other);
            await take.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

            await (await moderator.Browser.SendAsync(HttpMethod.Post, ParliamentRoutes.BillConclusionsOf("XVP-9301"))).ShouldBeProblemAsync(HttpStatusCode.Conflict, "conclusions.busy");
            (await RunAsync()).ShouldBeEmpty();
            _text.Asked.ShouldBe(0);
            await using var give = new NpgsqlCommand("SELECT pg_advisory_unlock(hashtextextended('parliament.conclusions:XVP-9301', 0))", other);
            await give.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(ConclusionDocumentStatuses.Saved);
    }

    [Fact]
    public async Task Only_a_moderator_has_conclusions_looked_up_and_without_e_seimas_it_is_refused()
    {
        var path = ParliamentRoutes.BillConclusionsOf("XVP-9301");
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        (await member.SendAsync(HttpMethod.Post, path)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await (await (await ModeratorAsync()).Browser.SendAsync(HttpMethod.Post, path)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "conclusions.off");
        _text.Asked.ShouldBe(0);
    }

    /// <summary>The web application that reads e-seimas, a stand-in.</summary>
    private sealed class WebHost(DatabaseFixture database, Text text) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("ESeimas:BaseAddress", "https://e-seimas.lrs.lt/");
            builder.ConfigureTestServices(services => services.AddHttpClient(Lt2.Parliament.Import.Agenda.AgendaDocumentReader.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => text)
                .SetHandlerLifetime(Timeout.InfiniteTimeSpan));
        }
    }

    private async Task<IReadOnlyList<ConclusionOutcome>> RunAsync()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seimas:BaseAddress"] = "http://seimas-standin.test/sip/",
            ["ESeimas:BaseAddress"] = "https://e-seimas.lrs.lt/",
            ["ESeimas:TimeoutSeconds"] = "2",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Critical));
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(Database.WorkerConnectionString).Build());
        services.AddAuditModule();
        services.AddParliamentModule();
        services.AddParliamentImport(configuration);
        services.AddHttpClient(Lt2.Parliament.Import.Agenda.AgendaDocumentReader.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => _text)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommitteeConclusions>().RunAsync(CancellationToken.None);
    }

    private async Task ForgetAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.committee_conclusion WHERE bill_id IN (SELECT id FROM parliament.bill WHERE number LIKE 'XVP-93%')");
        await Database.ExecuteAsync("DELETE FROM parliament.conclusion_document WHERE bill_number LIKE 'XVP-93%'");
        await Database.ExecuteAsync("DELETE FROM parliament.reading_problem WHERE address IN (@u, @s)", ("u", Portal), ("s", Search));
        await Database.ExecuteAsync("DELETE FROM appeals.bill_card WHERE bill_number LIKE 'XVP-93%'");
        await Database.ExecuteAsync("DELETE FROM parliament.bill_proposal WHERE bill_id IN (SELECT id FROM parliament.bill WHERE number LIKE 'XVP-93%')");
        await Database.ExecuteAsync("DELETE FROM parliament.bill WHERE number LIKE 'XVP-93%'");
    }

    /// <summary>e-seimas's text of the conclusion, or the status it answers with.</summary>
    private sealed class Text : HttpMessageHandler
    {
        public string Html { get; set; } = "";

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public int Asked { get; private set; }

        /// <summary>The conclusion the search by number lists; null: its answer has no results table.</summary>
        public string? Found { get; set; }

        public int Searches { get; private set; }

        public string SearchForm { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.ToString().StartsWith(Search, StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Get)
                {
                    return Page("<form id=\"searchCompositeComponent:contentForm\" method=\"post\" action=\"/portal/documentSearch/lt?buildNumber=b1\">"
                        + "<input type=\"hidden\" name=\"jakarta.faces.ViewState\" value=\"v1\" /><input name=\"f:paramAdoptionNo\" type=\"text\" /><input name=\"f:paramTitle\" type=\"text\" />"
                        + "<select name=\"f:sortDropdown_input\"><option value=\"\">Visi</option></select><button name=\"f:searchParamPane:searchButton\" type=\"submit\">Ieškoti</button></form>");
                }

                Searches++;
                SearchForm = await request.Content!.ReadAsStringAsync(cancellationToken);
                return Page(Found is null ? "<partial-response></partial-response>"
                    : $"<tbody id=\"searchCompositeComponent:contentForm:resultsTable_data\"><tr data-ri=\"0\" data-rk=\"{Found}\"><td>1</td><td>Pagrindinio komiteto išvada</td>"
                      + $"<td><a href=\"/portal/legalAct/lt?documentId={Found}&amp;category=TAK\">Išvada</a></td><td>XVP-9301</td></tr></tbody>");
            }

            Asked++;
            request.RequestUri!.ToString().ShouldBe($"https://e-seimas.lrs.lt/rs/legalact/TAK/{Id}/");
            return Page(Html, Status);
        }

        private static HttpResponseMessage Page(string html, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(html, Encoding.UTF8, "text/html") };
    }
}
