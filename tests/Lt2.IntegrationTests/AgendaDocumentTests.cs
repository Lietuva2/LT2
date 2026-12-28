using System.Net;
using System.Text;
using Lt2.Audit;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.4, "Reading the draft agenda": the worker finds the upcoming days' draft agenda documents through e-seimas's search
/// and reads each entered day's document (a stand-in handler here: nothing calls e-seimas), and saves the day by the system
/// after the skill's checks; an unchanged document saves nothing, a check that fails or a document of another day changes
/// nothing. Invented numbers XVP-92xx only, removed after each
/// test.
/// </summary>
public sealed class AgendaDocumentTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Id = "89bd6dc1aaaa11f1aaaa000000009218";
    private const string Portal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + Id;
    private const string FoundId = "89bd6dc1aaaa11f1aaaa000000009219";

    /// <summary>A day of its own, far enough ahead that no other test plans on it, and within the 31 days.</summary>
    private static DateOnly Day => ReasonsToComeSteps.VilniusToday().AddDays(26);

    /// <summary>A second day of its own, never entered, that only the search finds.</summary>
    private static DateOnly FoundDay => ReasonsToComeSteps.VilniusToday().AddDays(27);

    /// <summary>A day further ahead than a day can be entered (31 days), until the clock moves on.</summary>
    private static DateOnly LateDay => ReasonsToComeSteps.VilniusToday().AddDays(33);

    private readonly Clock _clock = new();

    /// <summary>How many of the next saves fail as a stopped worker or a fault would.</summary>
    private int _failSaves;

    private readonly Document _document = new();

    public async ValueTask InitializeAsync() => await ForgetAsync();

    public async ValueTask DisposeAsync() => await ForgetAsync();

    [Fact]
    public async Task An_entered_days_document_is_read_and_saved_by_the_system_and_read_again_only_when_it_changes()
    {
        await EnterAsync("XVP-9201 | pateikimas | Pirmas išgalvotas projektas\nXVP-9202 | pateikimas | Antras išgalvotas projektas");
        var since = DateTimeOffset.UtcNow;
        _document.Html = Html(Day, ("XVP-9201", "Pirmas išgalvotas projektas", "Svarstymas"), ("XVP-9202", "Antras išgalvotas projektas", "Pateikimas"),
            ("XVP-9203(2)", "Trečias išgalvotas projektas", "Pateikimas, svarstymas, priėmimas"));

        var outcome = (await RunAsync()).ShouldHaveSingleItem();
        (outcome.Address, outcome.Day, outcome.Status, outcome.Problem).ShouldBe((Portal, (DateOnly?)Day, AgendaDocumentStatuses.Saved, (string?)null));
        _document.Asked.ShouldBe([
            "GET https://e-seimas.lrs.lt/portal/documentSearch/lt",
            "POST https://e-seimas.lrs.lt/portal/documentSearch/lt?buildNumber=b1",
            $"GET https://e-seimas.lrs.lt/rs/legalact/TAK/{Id}/",
        ]);
        (await Database.ScalarAsync<string>(
                "SELECT string_agg(bill_number || ' ' || coalesce(stage, '-') || ' ' || coalesce(confirmed_by::text, 'system'), ' | ' ORDER BY bill_number) FROM parliament.planned_item WHERE planned_date = @d AND gone_at IS NULL",
                ("d", Day)))
            .ShouldBe("XVP-9201 consideration system | XVP-9202 presentation system | XVP-9203 adoption system");
        (await Database.ScalarAsync<string>(
                "SELECT source_url || ' ' || rows || ' ' || added || ' ' || changed || ' ' || coalesce(entered_by::text, 'system') FROM parliament.agenda_entry WHERE planned_date = @d ORDER BY entered_at DESC LIMIT 1",
                ("d", Day)))
            .ShouldBe($"{Portal} 3 1 1 system");
        (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM audit.event WHERE action = 'agenda.entered' AND target = @t AND actor_user_id IS NULL AND actor_role IS NULL AND occurred_at >= @s",
                ("t", "agenda:" + Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)), ("s", since)))
            .ShouldBe(1, "audited by the system");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.agenda_snapshot WHERE url = @u", ("u", $"https://e-seimas.lrs.lt/rs/legalact/TAK/{Id}/")))
            .ShouldBe(1, "the text is kept raw");

        // The same text again: nothing is saved.
        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(AgendaDocumentStatuses.Unchanged);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.agenda_entry WHERE planned_date = @d", ("d", Day))).ShouldBe(2);
    }

    [Fact]
    public async Task A_document_that_would_take_most_of_the_day_off_it_is_held_and_changes_nothing()
    {
        await EnterAsync("XVP-9201 | pateikimas | Pirmas\nXVP-9202 | pateikimas | Antras\nXVP-9203 | pateikimas | Trečias");
        _document.Html = Html(Day, ("XVP-9201", "Pirmas", "Pateikimas"), ("XVP-9204", "Ketvirtas", "Pateikimas"));

        var outcome = (await RunAsync()).ShouldHaveSingleItem();
        (outcome.Status, outcome.Problem, outcome.Detail).ShouldBe((AgendaDocumentStatuses.Held, (string?)"too-many-removed", (string?)"2/3"));
        (await Database.ScalarAsync<string>("SELECT source || ' ' || code || ' ' || detail || ' ' || day || ' ' || times FROM parliament.reading_problem WHERE address = @u", ("u", Portal)))
            .ShouldBe($"agenda-document too-many-removed 2/3 {Day:yyyy-MM-dd} 1", "noted for /seimo-duomenys");
        (await Database.ScalarAsync<string>(
                "SELECT string_agg(bill_number, ' ' ORDER BY bill_number) FROM parliament.planned_item WHERE planned_date = @d AND gone_at IS NULL", ("d", Day)))
            .ShouldBe("XVP-9201 XVP-9202 XVP-9203");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.bill WHERE number = 'XVP-9204'")).ShouldBe(0);
    }

    [Fact]
    public async Task A_document_naming_another_day_changes_nothing()
    {
        await EnterAsync("XVP-9201 | pateikimas | Pirmas");
        _document.Html = Html(Day.AddDays(2), ("XVP-9201", "Pirmas", "Priėmimas"));

        var outcome = (await RunAsync()).ShouldHaveSingleItem();
        (outcome.Status, outcome.Problem, outcome.Day, outcome.Detail).ShouldBe(
            (AgendaDocumentStatuses.Failed, (string?)"other-day", (DateOnly?)Day, (string?)Day.AddDays(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        (await Database.ScalarAsync<string>("SELECT stage FROM parliament.planned_item WHERE planned_date = @d AND gone_at IS NULL", ("d", Day))).ShouldBe("presentation");
    }

    [Fact]
    public async Task A_day_only_the_search_finds_is_read_and_saved_and_the_search_keeps_its_session()
    {
        _document.Found.Add((FoundId, FoundDay));
        _document.Found.Add(("89bd6dc1aaaa11f1aaaa000000009217", ReasonsToComeSteps.VilniusToday().AddDays(-3)));
        _document.Texts[FoundId] = Html(FoundDay, ("XVP-9205", "Penktas išgalvotas projektas", "Pateikimas"));

        var outcome = (await RunAsync()).ShouldHaveSingleItem("a past day the search lists is not read");
        (outcome.Address, outcome.Day, outcome.Status).ShouldBe(("https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + FoundId, (DateOnly?)FoundDay, AgendaDocumentStatuses.Saved));
        _document.SearchCookie.ShouldBe("JSESSIONID=s1; TS014614ed=t1");
        _document.SearchFields.ShouldContain("searchCompositeComponent:contentForm:searchParamPane:j_id_2z:paramTitle=posėdžių darbotvarkė");
        _document.SearchFields.ShouldContain("searchCompositeComponent:contentForm:searchParamPane:j_id_2z:sortDropdown_input=clsDHSSort.181");
        _document.SearchFields.ShouldContain("jakarta.faces.ViewState=v1");
        (await Database.ScalarAsync<string>(
                "SELECT string_agg(bill_number || ' ' || coalesce(stage, '-'), ' | ') FROM parliament.planned_item WHERE planned_date = @d AND gone_at IS NULL", ("d", FoundDay)))
            .ShouldBe("XVP-9205 presentation");
    }

    [Fact]
    public async Task A_failed_search_is_reported_and_the_entered_days_are_still_read()
    {
        await EnterAsync("XVP-9201 | pateikimas | Pirmas");
        _document.Html = Html(Day, ("XVP-9201", "Pirmas", "Svarstymas"));
        _document.SearchPage = "<html><body>Puslapis laikinai nepasiekiamas</body></html>";

        var outcomes = await RunAsync();
        outcomes.Select(o => (o.Address, o.Status, o.Problem, o.Detail)).ShouldBe([
            ("https://e-seimas.lrs.lt/portal/documentSearch/lt", AgendaDocumentStatuses.Failed, (string?)"search-failed", (string?)"no-form"),
            (Portal, AgendaDocumentStatuses.Saved, null, null),
        ]);

        // The same failure again the same day is counted, not listed twice.
        await RunAsync();
        (await Database.ScalarAsync<string>(
                "SELECT string_agg(code || ' ' || detail || ' ' || times, ' | ') FROM parliament.reading_problem WHERE address = @u AND first_at >= @s",
                ("u", "https://e-seimas.lrs.lt/portal/documentSearch/lt"), ("s", DateTimeOffset.UtcNow.AddMinutes(-5))))
            .ShouldBe("search-failed no-form 2");
    }

    [Fact]
    public async Task A_save_that_failed_is_tried_again_at_the_next_read_of_the_same_document_and_then_nothing_changes()
    {
        await EnterAsync("XVP-9201 | pateikimas | Pirmas\nXVP-9202 | pateikimas | Antras");
        _document.Html = Html(Day, ("XVP-9201", "Pirmas", "Svarstymas"), ("XVP-9202", "Antras", "Pateikimas"));
        _failSaves = 1;

        await Should.ThrowAsync<InvalidOperationException>(RunAsync());
        (await Database.ScalarAsync<string>("SELECT stage FROM parliament.planned_item WHERE planned_date = @d AND bill_number = 'XVP-9201' AND gone_at IS NULL", ("d", Day)))
            .ShouldBe("presentation", "the failed save changed nothing");

        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(AgendaDocumentStatuses.Saved, "the same text is saved at the next read");
        (await Database.ScalarAsync<string>("SELECT stage FROM parliament.planned_item WHERE planned_date = @d AND bill_number = 'XVP-9201' AND gone_at IS NULL", ("d", Day)))
            .ShouldBe("consideration");

        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(AgendaDocumentStatuses.Unchanged);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.agenda_entry WHERE planned_date = @d", ("d", Day))).ShouldBe(2);
    }

    [Fact]
    public async Task A_day_published_before_it_can_be_entered_is_saved_once_it_can_though_its_document_is_the_same()
    {
        _document.Found.Add((FoundId, LateDay));
        _document.Texts[FoundId] = Html(LateDay, ("XVP-9206", "Šeštas išgalvotas projektas", "Pateikimas"));

        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(AgendaDocumentStatuses.OutOfRange);

        _clock.Shift = TimeSpan.FromDays(5);
        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(AgendaDocumentStatuses.Saved);
        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(AgendaDocumentStatuses.Unchanged);
        (await Database.ScalarAsync<string>("SELECT string_agg(bill_number, ' ') FROM parliament.planned_item WHERE planned_date = @d AND gone_at IS NULL", ("d", LateDay)))
            .ShouldBe("XVP-9206");
    }

    [Fact]
    public async Task A_held_day_is_read_and_held_again_at_the_next_read_not_taken_for_unchanged()
    {
        await EnterAsync("XVP-9201 | pateikimas | Pirmas\nXVP-9202 | pateikimas | Antras\nXVP-9203 | pateikimas | Trečias");
        _document.Html = Html(Day, ("XVP-9201", "Pirmas", "Pateikimas"), ("XVP-9204", "Ketvirtas", "Pateikimas"));

        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(AgendaDocumentStatuses.Held);
        (await RunAsync()).ShouldHaveSingleItem().Status.ShouldBe(AgendaDocumentStatuses.Held);
        (await Database.ScalarAsync<int>("SELECT times FROM parliament.reading_problem WHERE address = @u", ("u", Portal))).ShouldBe(2);
    }

    [Fact]
    public async Task Nothing_is_read_while_the_address_is_not_set()
    {
        await EnterAsync("XVP-9201 | pateikimas | Pirmas");

        (await RunAsync(baseAddress: null)).ShouldBeEmpty();
        _document.Asked.ShouldBeEmpty();
    }

    /// <summary>Design 8.4: a kept text not read again for 90 days is deleted, also while e-seimas is not read.</summary>
    [Fact]
    public async Task Kept_texts_not_read_for_ninety_days_are_deleted_and_nothing_else()
    {
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.agenda_snapshot (id, url, sha256, body, synthetic, fetched_at, last_fetched_at, failure, rows) VALUES
              (gen_random_uuid(), @u, 'aged', '\x'::bytea, true, now() - interval '1 year', now() - interval '90 days 1 minute', NULL, 0),
              (gen_random_uuid(), @u, 'kept', '\x'::bytea, true, now() - interval '1 year', now() - interval '89 days', NULL, 0)
            """,
            ("u", $"https://e-seimas.lrs.lt/rs/legalact/TAK/{Id}/"));

        (await RunAsync(baseAddress: null)).ShouldBeEmpty();

        (await Database.ScalarAsync<string>(
                "SELECT string_agg(sha256, ' ') FROM parliament.agenda_snapshot WHERE url LIKE @u", ("u", $"%{Id}%")))
            .ShouldBe("kept");
    }

    private static string Html(DateOnly day, params (string Number, string Title, string Stage)[] rows)
    {
        var html = new StringBuilder(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"<html><body><p>Lietuvos Respublikos Seimo {day.Year} m. {Months[day.Month - 1]} {day.Day} d. (antradienio) posėdžių darbotvarkė</p><table>"));
        foreach (var (number, title, stage) in rows)
        {
            html.Append(System.Globalization.CultureInfo.InvariantCulture, $"<tr><td>10.00</td><td>{number}</td><td>{title} teikėjas – Jonas Petraitis</td><td>{stage}</td></tr>");
        }

        return html.Append("</table></body></html>").ToString();
    }

    /// <summary>A moderator's entry of the day naming the document, as the skill or the form makes it.</summary>
    private async Task EnterAsync(string lines)
    {
        await using var provider = Services("https://e-seimas.lrs.lt/");
        await using var scope = provider.CreateAsyncScope();
        var saved = await scope.ServiceProvider.GetRequiredService<IAgendaEntries>()
            .SaveAsync(Day, Portal, lines, new StaffActor(Guid.CreateVersion7(), "moderator", null), CancellationToken.None);
        saved.IsSuccess.ShouldBeTrue();
    }

    private async Task<IReadOnlyList<AgendaDocumentOutcome>> RunAsync(string? baseAddress = "https://e-seimas.lrs.lt/")
    {
        await using var provider = Services(baseAddress);
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAgendaDocuments>().RunAsync(CancellationToken.None);
    }

    /// <summary>The worker's parliament services, e-seimas answered by <see cref="_document"/>.</summary>
    private ServiceProvider Services(string? baseAddress)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seimas:BaseAddress"] = "http://seimas-standin.test/sip/",
            ["ESeimas:BaseAddress"] = baseAddress,
            ["ESeimas:TimeoutSeconds"] = "2",
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(Database.WorkerConnectionString).Build());
        services.AddAuditModule();
        services.AddParliamentModule();
        services.AddParliamentImport(configuration);
        var real = services.Single(d => d.ServiceType == typeof(IAgendaEntries));
        services.Remove(real);
        services.AddScoped<IAgendaEntries>(sp => new FailingEntries((IAgendaEntries)ActivatorUtilities.CreateInstance(sp, real.ImplementationType!), this));
        services.AddHttpClient(Lt2.Parliament.Import.Agenda.AgendaDocumentReader.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => _document)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        return services.BuildServiceProvider();
    }

    private async Task ForgetAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.agenda_entry WHERE planned_date IN (@d, @f, @l)", ("d", Day), ("f", FoundDay), ("l", LateDay));
        await Database.ExecuteAsync("DELETE FROM parliament.agenda_snapshot WHERE url LIKE @u", ("u", "%89bd6dc1aaaa11f1aaaa00000000921%"));
        await Database.ExecuteAsync("DELETE FROM parliament.reading_problem WHERE address LIKE @u OR address LIKE '%/portal/documentSearch/lt'", ("u", "%89bd6dc1aaaa11f1aaaa00000000921%"));
        await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number LIKE 'XVP-92%'");
        await Database.ExecuteAsync("DELETE FROM appeals.bill_card WHERE bill_number LIKE 'XVP-92%'");
        await Database.ExecuteAsync("DELETE FROM parliament.bill WHERE number LIKE 'XVP-92%'");
    }

    /// <summary>
    /// e-seimas as the reader meets it: the search page (a form in the recorded layout, setting session cookies), the search's
    /// partial answer listing <see cref="Found"/>, and each document's text.
    /// </summary>
    private sealed class Document : HttpMessageHandler
    {
        private const string Prefix = "searchCompositeComponent:contentForm:searchParamPane:j_id_2z:";

        public Dictionary<string, string> Texts { get; } = [];

        public string Html { set => Texts[Id] = value; }

        public List<(string Id, DateOnly Day)> Found { get; } = [];

        public string SearchPage { get; set; } =
            "<html><body><form id=\"searchCompositeComponent:contentForm\" method=\"post\" action=\"/portal/documentSearch/lt?buildNumber=b1\">"
            + "<input type=\"hidden\" name=\"searchCompositeComponent:contentForm_SUBMIT\" value=\"1\" />"
            + "<input type=\"hidden\" name=\"jakarta.faces.ViewState\" value=\"v1\" />"
            + $"<input name=\"{Prefix}paramTitle\" type=\"text\" />"
            + $"<input name=\"{Prefix}titleSearchOptionSelect\" type=\"radio\" value=\"ALL_WORDS\" checked=\"checked\" />"
            + $"<input name=\"{Prefix}titleSearchOptionSelect\" type=\"radio\" value=\"PHRASE\" />"
            + $"<select name=\"{Prefix}sortDropdown_input\"><option value=\"\">Visi</option><option value=\"clsDHSSort.181\">Darbotvarkė</option></select>"
            + "<button name=\"searchCompositeComponent:contentForm:searchParamPane:searchButton\" type=\"submit\">Ieškoti</button>"
            + "</form></body></html>";

        public List<string> Asked { get; } = [];

        public string? SearchCookie { get; private set; }

        public List<string> SearchFields { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!.ToString();
            lock (Asked)
            {
                Asked.Add($"{request.Method} {uri}");
            }

            if (request.Method == HttpMethod.Post)
            {
                SearchCookie = request.Headers.TryGetValues("Cookie", out var cookie) ? string.Join("; ", cookie) : null;
                var form = await request.Content!.ReadAsStringAsync(cancellationToken);
                SearchFields.AddRange(form.Split('&').Select(f => string.Join('=', f.Split('=').Select(WebUtility.UrlDecode))));
                var rows = string.Concat(Found.Select(f => string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"<tr data-ri=\"0\" data-rk=\"{f.Id}\"><td>Seimas</td><td>Darbotvarkė</td><td><a href=\"/portal/legalAct/lt?documentId={f.Id}&amp;category=TAK\">Lietuvos Respublikos Seimo {f.Day.Year} m. {Months[f.Day.Month - 1]} {f.Day.Day} d. (antradienio) <b>posėdžių</b> <b>darbotvarkė</b></a></td></tr>")));
                return Answer($"<partial-response><changes><update id=\"searchCompositeComponent:contentForm\"><![CDATA[<table><tbody id=\"searchCompositeComponent:contentForm:resultsTable_data\">{rows}</tbody></table>]]></update></changes></partial-response>", "text/xml");
            }

            if (uri.EndsWith("/portal/documentSearch/lt", StringComparison.Ordinal))
            {
                var page = Answer(SearchPage, "text/html");
                page.Headers.Add("Set-Cookie", ["JSESSIONID=s1; Path=/portal; Secure; HttpOnly", "TS014614ed=t1; Path=/"]);
                return page;
            }

            var id = uri.TrimEnd('/').Split('/')[^1];
            return Texts.TryGetValue(id, out var text) ? Answer(text, "text/html") : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Answer(string body, string type) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, type) };
    }

    /// <summary>The clock, moved on by <see cref="Shift"/>.</summary>
    private sealed class Clock : TimeProvider
    {
        public TimeSpan Shift { get; set; }

        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Shift;
    }

    /// <summary>The module's entries, whose save fails while the test asks (as a stopped worker or a fault would).</summary>
    private sealed class FailingEntries(IAgendaEntries inner, AgendaDocumentTests test) : IAgendaEntries
    {
        public Task<IReadOnlyList<EnteredDay>> DaysAsync(CancellationToken cancellationToken) => inner.DaysAsync(cancellationToken);

        public Task<Result<AgendaEntryOutcome>> PreviewAsync(DateOnly day, string sourceUrl, string lines, CancellationToken cancellationToken) =>
            inner.PreviewAsync(day, sourceUrl, lines, cancellationToken);

        public Task<Result<AgendaEntryOutcome>> SaveAsync(DateOnly day, string sourceUrl, string lines, StaffActor? staff, CancellationToken cancellationToken)
        {
            if (test._failSaves > 0)
            {
                test._failSaves--;
                throw new InvalidOperationException("the save failed");
            }

            return inner.SaveAsync(day, sourceUrl, lines, staff, cancellationToken);
        }
    }

    private static readonly string[] Months = ["sausio", "vasario", "kovo", "balandžio", "gegužės", "birželio", "liepos", "rugpjūčio", "rugsėjo", "spalio", "lapkričio", "gruodžio"];
}
