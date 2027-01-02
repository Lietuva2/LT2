using System.Net;
using System.Text;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Audit;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Parliament;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 7.2, "How a bill ended": the worker reads the e-seimas page of a bill whose last vote may have ended it, and of every
/// other open bill weekly (a stand-in handler here: nothing calls e-seimas), and stores the outcome its status names; a page it cannot read is noted for
/// /seimo-duomenys. Invented XVP-94xx only, removed after each test.
/// </summary>
public sealed class BillStatusReadingTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Id = "00000000dddd11f1dddd000000009401";
    private const string Portal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/" + Id;
    private const string NewestId = "00000000dddd11f1dddd000000009402";
    private const string NewestPortal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/" + NewestId;
    private const long Vote = 99199800;

    private static DateOnly Day => ReasonsToComeSteps.VilniusToday().AddDays(-1);

    private readonly Page _page = new();

    public async ValueTask InitializeAsync()
    {
        await ForgetAsync();
        await Database.ExecuteAsync("INSERT INTO parliament.bill (id, number, title, e_seimas_url) VALUES (gen_random_uuid(), 'XVP-9401', 'Išgalvoto įstatymo projektas', @u)", ("u", Portal));

        // Every other bill counts as read long after now: only the invented one is asked for.
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill_outcome (bill_id, checked_at, attempts)
            SELECT b.id, '2100-01-01', 0 FROM parliament.bill b
            WHERE b.number <> 'XVP-9401' AND NOT EXISTS (SELECT 1 FROM parliament.bill_outcome o WHERE o.bill_id = b.id)
            """);
    }

    public async ValueTask DisposeAsync() => await ForgetAsync();

    private static string Status(string status, string lastEvent, string note) =>
        "<html><body><table><tr><td class=\"ui-panelgrid-cell\">Būsena:</td><td class=\"ui-panelgrid-cell\">" + status + "<img id=\"mainForm:chronologyOverlayLink\" />"
        + "<div id=\"mainForm:chronologyOverlay\"><div class=\"ui-overlaypanel-content\"><div>2026-09-04<span>Projektas užregistruotas registre</span><span>(XVP-9401)</span><br />"
        + $"{Day:yyyy-MM-dd}<span>{lastEvent}</span><span>({note})</span><br /></div></div></div></td></tr></table></body></html>";

    private Task PutVoteAsync(string wording) => Database.ExecuteAsync(
        """
        INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, kind, is_consensus, has_result)
        SELECT @id, v.agenda_item_id, b.id, @held, @w, 'Other', false, false FROM parliament.vote v, parliament.bill b WHERE v.id = 99100102 AND b.number = 'XVP-9401';
        INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE id = @id;
        """, ("id", Vote), ("held", Lt2.SharedKernel.VilniusTime.StartOf(Day).AddHours(1)), ("w", wording));

    private Task<string?> StoredAsync() => Database.ScalarAsync<string>(
        "SELECT coalesce(o.outcome, '-') || ' ' || coalesce(o.decided_on::text, '-') || ' ' || coalesce(o.act_number, '-') || ' ' || (o.checked_at IS NOT NULL) || ' ' || o.attempts FROM parliament.bill_outcome o JOIN parliament.bill b ON b.id = o.bill_id WHERE b.number = 'XVP-9401'");

    [Fact]
    public async Task A_rejected_bills_page_is_read_until_it_names_the_outcome()
    {
        await PutVoteAsync("Pritarta bendru sutarimu – pagrindinio komiteto pasiūlymui atmesti projektą Nr. XVP-9401");
        _page.Html = Status("Registruotas", "Projektas užregistruotas registre", "XVP-9401(2)");

        (await RunAsync()).ShouldBe([new BillStatusOutcome("XVP-9401", "Registruotas", null, null, null)]);
        (await StoredAsync()).ShouldBe("- - - true 0");
        (await RunAsync()).ShouldBeEmpty("not again within six hours");

        await Database.ExecuteAsync("UPDATE parliament.bill_outcome SET checked_at = now() - interval '6 hours' WHERE bill_id = (SELECT id FROM parliament.bill WHERE number = 'XVP-9401')");
        _page.Html = Status("Atmestas", "Projektas atmestas", "XVP-9401(2)");
        (await RunAsync()).ShouldBe([new BillStatusOutcome("XVP-9401", "Atmestas", "rejected", null, null)]);
        (await StoredAsync()).ShouldBe($"rejected {Day:yyyy-MM-dd} - true 0");
        (await Database.ScalarAsync<string>("SELECT registered_on::text FROM parliament.bill WHERE number = 'XVP-9401'")).ShouldBe("2026-09-04", "the same page names the day it was registered");

        await Database.ExecuteAsync("UPDATE parliament.bill_outcome SET checked_at = now() - interval '2 days' WHERE bill_id = (SELECT id FROM parliament.bill WHERE number = 'XVP-9401')");
        (await RunAsync()).ShouldBeEmpty("the outcome is known");
        _page.Asked.ShouldBe(2);
    }

    [Fact]
    public async Task An_adoption_worded_as_no_decision_becomes_the_adoption_and_the_vote_page_says_why()
    {
        await PutVoteAsync("Sprendimas nepriimtas – dėl šio įstatymo priėmimo");
        _page.Html = Status("Priimtas teisės aktas", "Priimtas teisės aktas", "XV-9941");

        (await RunAsync()).ShouldHaveSingleItem().Outcome.ShouldBe("adopted");

        (await StoredAsync()).ShouldBe($"adopted {Day:yyyy-MM-dd} XV-9941 true 0");
        (await Database.ScalarAsync<string>("SELECT kind || ' ' || stage || ' ' || adopted_by_status FROM parliament.vote WHERE id = @id", ("id", Vote)))
            .ShouldBe("StageResult Adoption true");
        using var visitor = NewBrowser();
        var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/balsavimai/{Vote}"));
        page.ShouldContain("id=\"vote-outcome-note\"");
        page.ShouldContain("„e-seimas“ skelbia, kad tą dieną teisės aktas priimtas");
        page.ShouldNotContain("nepriimtas</h2>");
    }

    [Fact]
    public async Task An_open_bill_whose_votes_ended_nothing_is_asked_for_weekly_and_a_withdrawal_is_found()
    {
        await PutVoteAsync("Pritarta – dėl pritarimo po svarstymo");
        _page.Html = Status("Registruotas", "Projektas užregistruotas registre", "XVP-9401(2)");
        (await RunAsync()).ShouldHaveSingleItem().Outcome.ShouldBeNull();

        await CheckedAgoAsync("6 days");
        (await RunAsync()).ShouldBeEmpty("not again within a week");

        await CheckedAgoAsync("7 days");
        _page.Html = Status("Atsiimtas", "Projektas atsiimtas", "XVP-9401");
        (await RunAsync()).ShouldBe([new BillStatusOutcome("XVP-9401", "Atsiimtas", "withdrawn", null, null)]);
        (await StoredAsync()).ShouldBe($"withdrawn {Day:yyyy-MM-dd} - true 0");

        await CheckedAgoAsync("8 days");
        (await RunAsync()).ShouldBeEmpty("the outcome is known");
        _page.Asked.ShouldBe(2);
    }

    [Fact]
    public async Task An_older_texts_page_leads_to_the_newest_one_and_its_address_is_the_bills_once_the_bill_has_ended()
    {
        _page.Html = Status("Senas variantas (kai užregistruotas kitas variantas)", "Projektas užregistruotas registre", "XVP-9401(2)");
        _page.Newest = Status("Registruotas", "Projektas užregistruotas registre", "XVP-9401(2)");

        (await RunAsync()).ShouldBe([new BillStatusOutcome("XVP-9401", "Registruotas", null, null, null)]);
        (await AddressAsync()).ShouldBe(Portal, "an open bill keeps its address");

        await CheckedAgoAsync("7 days");
        _page.Newest = Status("Atmestas", "Projektas atmestas", "XVP-9401(2)");
        (await RunAsync()).ShouldHaveSingleItem().Outcome.ShouldBe("rejected");
        (await AddressAsync()).ShouldBe(NewestPortal, "the page that names the end is the source");
        (await StoredAsync()).ShouldBe($"rejected {Day:yyyy-MM-dd} - true 0");
    }

    [Fact]
    public async Task An_older_text_whose_newer_one_is_not_found_changes_nothing()
    {
        _page.Html = Status("Senas variantas (kai užregistruotas kitas variantas)", "Projektas užregistruotas registre", "XVP-9401(2)");

        (await RunAsync()).ShouldHaveSingleItem().Outcome.ShouldBeNull();

        (await AddressAsync()).ShouldBe(Portal);
        (await StoredAsync()).ShouldBe("- - - true 0");
    }

    [Fact]
    public async Task A_page_that_cannot_be_read_is_noted_and_after_five_failures_in_a_row_left()
    {
        await PutVoteAsync("Pritarta – už pasiūlymą jį atmesti");
        _page.Html = "<html><body>Paslauga laikinai neveikia</body></html>";
        (await RunAsync()).ShouldHaveSingleItem().Problem.ShouldBe("no-status");
        (await Database.ScalarAsync<string>("SELECT source || ' ' || code FROM parliament.reading_problem WHERE address = @u", ("u", Portal))).ShouldBe("bill-status no-status");
        using (var visitor = NewBrowser())
        {
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimo-duomenys")).ShouldContain("Projekto būsena");
        }

        await Database.ExecuteAsync("DELETE FROM parliament.bill_outcome WHERE bill_id = (SELECT id FROM parliament.bill WHERE number = 'XVP-9401')");
        _page.Status = HttpStatusCode.NotFound;
        for (var i = 0; i < 5; i++)
        {
            var outcome = (await RunAsync()).ShouldHaveSingleItem();
            (outcome.Problem, outcome.Detail).ShouldBe(("fetch-failed", "HTTP 404"));
        }

        (await RunAsync()).ShouldBeEmpty();
        (await StoredAsync()).ShouldBe("- - - false 5");
    }

    [Fact]
    public async Task The_day_of_registration_is_read_once_and_stands_beside_the_bills_number()
    {
        // Every other bill counts as tried just now: only the invented one is asked for.
        await Database.ExecuteAsync("UPDATE parliament.bill SET registration_sought_at = now() WHERE registered_on IS NULL AND number <> 'XVP-9401'");
        try
        {
            _page.Html = "<html><body>Paslauga laikinai neveikia</body></html>";
            (await RegistrationsAsync()).ShouldBe(0);
            (await RegistrationsAsync()).ShouldBe(0);
            _page.Asked.ShouldBe(1, "a page that named none is not asked for again within a week");
            using (var visitor = NewBrowser())
            {
                (await visitor.Client.GetStringAsync("/seimas/XVP-9401")).ShouldNotContain("id=\"registered\"");
            }

            await Database.ExecuteAsync("UPDATE parliament.bill SET registration_sought_at = now() - interval '8 days' WHERE number = 'XVP-9401'");
            _page.Html = Status("Registruotas", "Projektas užregistruotas registre", "XVP-9401(2)");
            (await RegistrationsAsync()).ShouldBe(1);
            (await RegistrationsAsync()).ShouldBe(0);
            _page.Asked.ShouldBe(2);
            using (var visitor = NewBrowser())
            {
                WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/XVP-9401")).ShouldContain("id=\"registered\">Registruotas 2026-09-04</span>");
                (await visitor.Client.GetStringAsync("/api/v1/bills/XVP-9401")).ShouldContain("\"registeredOn\":\"2026-09-04\"");
            }
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.bill SET registration_sought_at = NULL");
        }
    }

    [Fact]
    public async Task Who_initiated_a_bill_is_read_once_from_the_page_of_its_first_text()
    {
        // Every other bill counts as tried just now: only the invented one is asked for.
        await Database.ExecuteAsync("UPDATE parliament.bill SET initiators_sought_at = now() WHERE initiators_read_at IS NULL AND number <> 'XVP-9401'");
        try
        {
            _page.Html = "<html><body>Paslauga laikinai neveikia</body></html>";
            (await InitiatorsAsync()).ShouldBe(0);
            (await InitiatorsAsync()).ShouldBe(0);
            _page.Asked.ShouldBe(1, "a page that named nobody is not asked for again within a week, as for the registration");

            await Database.ExecuteAsync("UPDATE parliament.bill SET initiators_sought_at = now() - interval '8 days' WHERE number = 'XVP-9401'");
            _page.Html = "<table><tr><td class=\"ui-panelgrid-cell\">Parengė:</td><td class=\"ui-panelgrid-cell\">Lietuvos Respublikos Seimas, Seimo narys Marius Ąžuolaitis, Jonas Petraitis, Vardenis Pavardenis</td></tr></table>";
            (await InitiatorsAsync()).ShouldBe(1);
            (await InitiatorsAsync()).ShouldBe(0);
            _page.Asked.ShouldBe(2);
            (await Database.ScalarAsync<string>(
                """
                SELECT string_agg(i.position || ' ' || p.last_name, ', ' ORDER BY i.position) FROM parliament.bill_initiator i
                JOIN parliament.person p ON p.id = i.person_id JOIN parliament.bill b ON b.id = i.bill_id WHERE b.number = 'XVP-9401'
                """)).ShouldBe("1 Ąžuolaitis, 2 Petraitis");

            await Database.ExecuteAsync(
                "UPDATE parliament.bill SET initiators_read_at = NULL, initiators_sought_at = NULL WHERE number = 'XVP-9401'; DELETE FROM parliament.bill_initiator WHERE bill_id = (SELECT id FROM parliament.bill WHERE number = 'XVP-9401')");
            _page.Html = "<table><tr><td>Reg. Nr.:</td><td>XVP-9401</td></tr><tr><td>Parengė:</td><td>Lietuvos Respublikos aplinkos ministerija, Lietuvos Respublikos Vyriausybė</td></tr></table>";
            (await InitiatorsAsync()).ShouldBe(1);
            using var visitor = NewBrowser();
            (await visitor.GetJsonAsync<BillResponse>(ParliamentRoutes.Bills + "/XVP-9401")).Initiators
                .ShouldBe([new BillInitiatorResponse("Vyriausybė", null), new BillInitiatorResponse("Aplinkos ministerija", null)]);
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.bill SET initiators_sought_at = NULL WHERE number <> 'XVP-9401'");
        }
    }

    private Task CheckedAgoAsync(string interval) => Database.ExecuteAsync(
        "UPDATE parliament.bill_outcome SET checked_at = now() - @i::interval WHERE bill_id = (SELECT id FROM parliament.bill WHERE number = 'XVP-9401')", ("i", interval));

    private Task<string?> AddressAsync() => Database.ScalarAsync<string>("SELECT e_seimas_url FROM parliament.bill WHERE number = 'XVP-9401'");

    private Task<int> InitiatorsAsync() => WithReaderAsync(r => r.InitiatorsAsync(CancellationToken.None));

    private Task<IReadOnlyList<BillStatusOutcome>> RunAsync() => WithReaderAsync(r => r.RunAsync(CancellationToken.None));

    private Task<int> RegistrationsAsync() => WithReaderAsync(r => r.RegistrationsAsync(CancellationToken.None));

    private async Task<T> WithReaderAsync<T>(Func<IBillStatuses, Task<T>> run)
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
            .ConfigurePrimaryHttpMessageHandler(() => _page)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        return await run(scope.ServiceProvider.GetRequiredService<IBillStatuses>());
    }

    private async Task ForgetAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.bill_outcome WHERE checked_at = '2100-01-01'");
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @id", ("id", Vote));
        await Database.ExecuteAsync("DELETE FROM parliament.reading_problem WHERE address = @u", ("u", Portal));
        await Database.ExecuteAsync("DELETE FROM appeals.bill_card WHERE bill_number LIKE 'XVP-94%'");
        await Database.ExecuteAsync("DELETE FROM parliament.bill WHERE number LIKE 'XVP-94%'");
    }

    /// <summary>The bill's e-seimas page, or the status it answers with; with <see cref="Newest"/>, the search by number finds its newest text.</summary>
    private sealed class Page : HttpMessageHandler
    {
        private const string Search = "https://e-seimas.lrs.lt/portal/documentSearch/lt";

        private const string SearchPage =
            "<form id=\"searchCompositeComponent:contentForm\" method=\"post\" action=\"/portal/documentSearch/lt?buildNumber=b1\">"
            + "<input type=\"hidden\" name=\"jakarta.faces.ViewState\" value=\"v1\" /><input name=\"f:paramAdoptionNo\" type=\"text\" /><input name=\"f:paramTitle\" type=\"text\" />"
            + "<select name=\"f:sortDropdown_input\"><option value=\"\">Visi</option></select><button name=\"f:searchParamPane:searchButton\" type=\"submit\">Ieškoti</button></form>";

        private static string Row(string id, string number) =>
            $"<tr data-ri=\"0\" data-rk=\"{id}\"><td>1</td><td>Įstatymo projektas</td><td><a href=\"/portal/legalAct/lt?documentId={id}&amp;category=TAP\">Projektas</a></td><td> {number} </td></tr>";

        public string Html { get; set; } = "";

        public string? Newest { get; set; }

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public int Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            var html = request.RequestUri!.ToString() switch
            {
                Portal => Html,
                NewestPortal when Newest is { } newest => newest,
                Search => SearchPage,
                Search + "?buildNumber=b1" => "<partial-response><tbody id=\"searchCompositeComponent:contentForm:resultsTable_data\">"
                    + Row(Id, "XVP-9401") + (Newest is null ? "" : Row(NewestId, "XVP-9401(2)")) + "</tbody></partial-response>",
                var other => throw new InvalidOperationException("Unexpected request " + other),
            };
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(html, Encoding.UTF8, "text/html") });
        }
    }
}
