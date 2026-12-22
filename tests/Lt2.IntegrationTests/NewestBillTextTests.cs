using System.Net;
using System.Text;
using System.Text.Json;
using Lt2.Audit;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Parliament;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.Client;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.13.3, "The check job": the bill's text from e-seimas with the registration number of its portal page, which must be
/// the bill's, and the published act's from the register (stand-ins here: nothing leaves the process). Invented XVP-94xx only.
/// </summary>
public sealed class NewestBillTextTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string BillId = "00000000dddd11f1dddd000000009411";
    private const string Portal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/" + BillId;

    private readonly StandIn _site = new();

    public async ValueTask InitializeAsync()
    {
        await ForgetAsync();
        await Database.ExecuteAsync(
            "INSERT INTO parliament.bill (id, number, title, e_seimas_url) VALUES (gen_random_uuid(), 'XVP-9411', 'Išgalvoto įstatymo projektas', @u)", ("u", Portal));
    }

    public async ValueTask DisposeAsync() => await ForgetAsync();

    [Fact]
    public async Task The_bill_s_newest_text_is_read_with_its_registration_number_and_day()
    {
        await using var provider = Provider();
        var texts = provider.GetRequiredService<INewestBillTexts>();

        (texts.CanReadConsidered, texts.CanReadActs).ShouldBe((true, true));
        (await texts.ReadConsideredAsync("XVP-9411", CancellationToken.None))
            .ShouldBe(new NewestBillText("ĮSTATYMO PROJEKTAS\n1 straipsnis. Išgalvota.", "XVP-9411(2)", new DateOnly(2026, 12, 10)));
        (await ProblemsAsync()).ShouldBeNull();
    }

    [Theory]
    [InlineData("XVP-9412", "no-bill-number XVP-9412")]
    [InlineData(null, "no-bill-number -")]
    public async Task A_page_of_another_document_or_without_a_number_gives_no_text_and_is_noted(string? number, string noted)
    {
        _site.Number = number;
        await using var provider = Provider();
        (await provider.GetRequiredService<INewestBillTexts>().ReadConsideredAsync("XVP-9411", CancellationToken.None)).ShouldBeNull();
        (await ProblemsAsync()).ShouldBe(noted);
    }

    [Fact]
    public async Task A_site_that_does_not_answer_gives_no_text_and_is_noted_for_a_bill()
    {
        _site.Status = HttpStatusCode.ServiceUnavailable;
        await using var provider = Provider();
        var texts = provider.GetRequiredService<INewestBillTexts>();
        (await texts.ReadConsideredAsync("XVP-9411", CancellationToken.None)).ShouldBeNull();
        (await ProblemsAsync()).ShouldBe("fetch-failed HTTP 503");
        (await texts.ReadConsideredAsync("XVP-9499", CancellationToken.None)).ShouldBeNull("no address");
        (await texts.ReadActAsync("lt2test9411", CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task The_act_s_text_is_asked_for_by_its_id_and_given_without_empty_lines()
    {
        await using var provider = Provider();
        var texts = provider.GetRequiredService<INewestBillTexts>();

        (await texts.ReadActAsync("lt2test9411", CancellationToken.None))
            .ShouldBe(new NewestBillText("ĮSTATYMAS\n1 straipsnis. Išgalvota.", "XV-9411", new DateOnly(2026, 12, 11)));
        _site.Query.GetProperty("filter").GetString().ShouldBe("dokumento_id=lt2test9411");

        _site.Act = "lt2test9999";
        (await texts.ReadActAsync("lt2test9411", CancellationToken.None)).ShouldBeNull("another act's row");
        (await texts.ReadActAsync("x&priemusi_inst=y", CancellationToken.None)).ShouldBeNull("not an id");
    }

    private ServiceProvider Provider()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seimas:BaseAddress"] = "http://seimas-standin.test/sip/",
            ["ESeimas:BaseAddress"] = "https://e-seimas.lrs.lt/",
            ["ESeimas:TimeoutSeconds"] = "2",
            ["LegalActs:BaseAddress"] = "https://register-standin.test/",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Critical));
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(Database.WorkerConnectionString).Build());
        services.AddAuditModule();
        services.AddParliamentModule();
        services.AddParliamentImport(configuration);
        foreach (var name in new[] { AgendaDocumentReader.HttpClientName, LegalActsClient.HttpClientName })
        {
            services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => _site).SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        }

        return services.BuildServiceProvider();
    }

    private Task<string?> ProblemsAsync() =>
        Database.ScalarAsync<string?>("SELECT max(code || ' ' || coalesce(detail, '-')) FROM parliament.reading_problem WHERE source = 'bill-text' AND address = @u", ("u", Portal));

    private async Task ForgetAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.reading_problem WHERE address = @u", ("u", Portal));
        await Database.ExecuteAsync("DELETE FROM appeals.bill_card WHERE bill_number LIKE 'XVP-94%'");
        await Database.ExecuteAsync("DELETE FROM parliament.bill WHERE number LIKE 'XVP-94%'");
    }

    /// <summary>e-seimas (the bill's portal page and its text) and the register's query address.</summary>
    private sealed class StandIn : HttpMessageHandler
    {
        public string? Number { get; set; } = "XVP-9411(2)";

        public string Act { get; set; } = "lt2test9411";

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public JsonElement Query { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            if (url.StartsWith("https://register-standin.test/", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
            {
                Query = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement;
                var body = JsonSerializer.Serialize(new
                {
                    data = new[] { new { dokumento_id = Act, atv_dok_nr = "XV-9411", paskelbta_tar = "2026-12-11", tekstas_lt = "ĮSTATYMAS\r\n\r\n  1 straipsnis.\u00a0 Išgalvota.\n" } },
                });
                return new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            }

            var html = url == Portal
                ? "<html><body><table>" + (Number is null ? "" : $"<tr><td class=\"l\">Reg. Nr.:</td><td>{Number}</td></tr>") + "<tr><td>Reg. data:</td><td>2026-12-10</td></tr></table></body></html>"
                : url == $"https://e-seimas.lrs.lt/rs/legalact/TAP/{BillId}/"
                    ? "<html><body><p>ĮSTATYMO PROJEKTAS</p><p>1 straipsnis.\r\nIšgalvota.</p></body></html>"
                    : throw new InvalidOperationException("Unexpected request " + url);
            return new HttpResponseMessage(Status) { Content = new StringContent(html, Encoding.UTF8, "text/html") };
        }
    }
}
