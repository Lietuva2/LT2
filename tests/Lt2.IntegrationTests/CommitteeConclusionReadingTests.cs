using System.Net;
using System.Text;
using Lt2.Audit;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Parliament;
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

    private readonly Text _text = new();

    public async ValueTask InitializeAsync()
    {
        await ForgetAsync();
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
                "SELECT count(*) FROM audit.event WHERE action = 'committee-conclusion.entered' AND target = 'bill:XVP-9301' AND actor_user_id IS NULL"))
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
        await Database.ExecuteAsync("DELETE FROM parliament.reading_problem WHERE address = @u", ("u", Portal));
        await Database.ExecuteAsync("DELETE FROM appeals.bill_card WHERE bill_number LIKE 'XVP-93%'");
        await Database.ExecuteAsync("DELETE FROM parliament.bill WHERE number LIKE 'XVP-93%'");
    }

    /// <summary>e-seimas's text of the conclusion, or the status it answers with.</summary>
    private sealed class Text : HttpMessageHandler
    {
        public string Html { get; set; } = "";

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public int Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            request.RequestUri!.ToString().ShouldBe($"https://e-seimas.lrs.lt/rs/legalact/TAK/{Id}/");
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Html, Encoding.UTF8, "text/html") });
        }
    }
}
