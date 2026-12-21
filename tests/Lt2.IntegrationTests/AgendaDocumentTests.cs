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
/// Design 8.4, "Reading the draft agenda": the worker reads each entered day's draft agenda document on e-seimas (a stand-in
/// handler here: nothing calls e-seimas) and saves the day by the system after the skill's checks; an unchanged document saves
/// nothing, a check that fails or a document of another day changes nothing. Invented numbers XVP-92xx only, removed after each
/// test.
/// </summary>
public sealed class AgendaDocumentTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Id = "89bd6dc1aaaa11f1aaaa000000009218";
    private const string Portal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + Id;

    /// <summary>A day of its own, far enough ahead that no other test plans on it, and within the 31 days.</summary>
    private static DateOnly Day => ReasonsToComeSteps.VilniusToday().AddDays(26);

    private readonly Document _document = new();

    public async ValueTask InitializeAsync() => await ForgetAsync();

    public async ValueTask DisposeAsync() => await ForgetAsync();

    [Fact]
    public async Task An_entered_days_document_is_read_and_saved_by_the_system_and_read_again_only_when_it_changes()
    {
        await EnterAsync("XVP-9201 | pateikimas | Pirmas išgalvotas projektas\nXVP-9202 | pateikimas | Antras išgalvotas projektas");
        _document.Html = Html(Day, ("XVP-9201", "Pirmas išgalvotas projektas", "Svarstymas"), ("XVP-9202", "Antras išgalvotas projektas", "Pateikimas"),
            ("XVP-9203(2)", "Trečias išgalvotas projektas", "Pateikimas, svarstymas, priėmimas"));

        var outcome = (await RunAsync()).ShouldHaveSingleItem();
        (outcome.Address, outcome.Day, outcome.Status, outcome.Problem).ShouldBe((Portal, (DateOnly?)Day, AgendaDocumentStatuses.Saved, (string?)null));
        _document.Asked.ShouldBe([$"https://e-seimas.lrs.lt/rs/legalact/TAK/{Id}/"]);
        (await Database.ScalarAsync<string>(
                "SELECT string_agg(bill_number || ' ' || coalesce(stage, '-') || ' ' || coalesce(confirmed_by::text, 'system'), ' | ' ORDER BY bill_number) FROM parliament.planned_item WHERE planned_date = @d AND gone_at IS NULL",
                ("d", Day)))
            .ShouldBe("XVP-9201 consideration system | XVP-9202 presentation system | XVP-9203 adoption system");
        (await Database.ScalarAsync<string>(
                "SELECT source_url || ' ' || rows || ' ' || added || ' ' || changed || ' ' || coalesce(entered_by::text, 'system') FROM parliament.agenda_entry WHERE planned_date = @d ORDER BY entered_at DESC LIMIT 1",
                ("d", Day)))
            .ShouldBe($"{Portal} 3 1 1 system");
        (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM audit.event WHERE action = 'agenda.entered' AND target = @t AND actor_user_id IS NULL AND actor_role IS NULL",
                ("t", "agenda:" + Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))))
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
        (outcome.Status, outcome.Problem).ShouldBe((AgendaDocumentStatuses.Held, (string?)"too-many-removed"));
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
        outcome.Status.ShouldBe(AgendaDocumentStatuses.Failed);
        (await Database.ScalarAsync<string>("SELECT stage FROM parliament.planned_item WHERE planned_date = @d AND gone_at IS NULL", ("d", Day))).ShouldBe("presentation");
    }

    [Fact]
    public async Task Nothing_is_read_while_the_address_is_not_set()
    {
        await EnterAsync("XVP-9201 | pateikimas | Pirmas");

        (await RunAsync(baseAddress: null)).ShouldBeEmpty();
        _document.Asked.ShouldBeEmpty();
    }

    private static string Html(DateOnly day, params (string Number, string Title, string Stage)[] rows)
    {
        var months = new[] { "sausio", "vasario", "kovo", "balandžio", "gegužės", "birželio", "liepos", "rugpjūčio", "rugsėjo", "spalio", "lapkričio", "gruodžio" };
        var html = new StringBuilder(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"<html><body><p>Lietuvos Respublikos Seimo {day.Year} m. {months[day.Month - 1]} {day.Day} d. (antradienio) posėdžių darbotvarkė</p><table>"));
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
            ["AgendaDocuments:BaseAddress"] = baseAddress,
            ["AgendaDocuments:TimeoutSeconds"] = "2",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(Database.WorkerConnectionString).Build());
        services.AddAuditModule();
        services.AddParliamentModule();
        services.AddParliamentImport(configuration);
        services.AddHttpClient(Lt2.Parliament.Import.Agenda.AgendaDocumentReader.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => _document)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        return services.BuildServiceProvider();
    }

    private async Task ForgetAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.agenda_entry WHERE planned_date = @d", ("d", Day));
        await Database.ExecuteAsync("DELETE FROM parliament.agenda_snapshot WHERE url LIKE @u", ("u", $"%{Id}%"));
        await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number LIKE 'XVP-92%'");
        await Database.ExecuteAsync("DELETE FROM appeals.bill_card WHERE bill_number LIKE 'XVP-92%'");
        await Database.ExecuteAsync("DELETE FROM parliament.bill WHERE number LIKE 'XVP-92%'");
    }

    private sealed class Document : HttpMessageHandler
    {
        public string Html { get; set; } = "";

        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(request.RequestUri!.ToString());
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Html, Encoding.UTF8, "text/html") });
        }
    }
}
