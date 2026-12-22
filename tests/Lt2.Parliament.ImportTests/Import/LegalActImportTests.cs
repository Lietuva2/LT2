using System.Net;
using System.Text;
using Lt2.Parliament.ImportTests.Client;
using Lt2.Parliament.ImportTests.StandIn;

namespace Lt2.Parliament.ImportTests.Import;

/// <summary>
/// Design 7.2, "Acts the Seimas adopted": the Register of Legal Acts (data.gov.lt dataset 2613, through the data portal's
/// API) is read with the Seimas's open data when <c>LegalActs:BaseAddress</c> is set; its rows are kept whether or not a bill
/// matches them, rows without an adoption day or an e-tar.lt link are dropped, and a portal that cannot be reached does not
/// fail the run.
/// </summary>
[Collection(ImportDatabaseGroup.Name)]
public sealed class LegalActImportTests(ImportDatabase database) : IAsyncLifetime
{
    private const string Path = "teisesaktai_dokumentas";

    private static readonly Dictionary<string, string?> On = new() { ["LegalActs:BaseAddress"] = "http://seimas-standin.test/" };

    public async ValueTask InitializeAsync() => await database.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task<long> CountAsync() => database.ScalarAsync<long>("SELECT count(*) FROM parliament.legal_act");

    private Task<List<string>> ActsAsync() => database.RowsAsync("""
        SELECT number, kind, adopted_on, published_on, tar_code, in_force_on, in_force_note, repealed_on, url
        FROM parliament.legal_act ORDER BY number
        """);

    [Fact]
    public async Task Without_an_address_the_portal_is_not_asked()
    {
        await using var import = new ImportHarness(database);

        (await import.RunAsync()).Status.ShouldBe("succeeded");

        import.TakeRequests().ShouldNotContain(r => r.Contains(Path, StringComparison.Ordinal));
        (await CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task The_acts_with_an_adoption_day_and_an_e_tar_link_are_kept()
    {
        await using var import = new ImportHarness(database, settings: On);

        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("succeeded");
        outcome.Requests.ShouldBe(27, "the Seimas's 26 and one to the data portal");
        import.Logs.Errors.ShouldBeEmpty();
        (await ActsAsync()).ShouldBe(
        [
            "XV-9901 | Įstatymas | 09/17/2026 | 09/24/2026 | 2026-99901 | 01/01/2027 | Įstatymo 2 straipsnio 2 dalis įsigalioja 2026-09-25. | ∅ | https://e-tar.lt/portal/lt/legalAct/00000000000000000000000000009901",
            "XV-9902 | Nutarimas | 09/17/2026 | 09/17/2026 | 2026-99902 | 09/18/2026 | ∅ | 12/31/2026 | https://e-tar.lt/portal/lt/legalAct/00000000000000000000000000009902",
        ]);
        (await database.ScalarAsync<bool>("SELECT bool_and(synthetic) FROM parliament.raw_document")).ShouldBeTrue();
        (await database.ScalarAsync<long>(
            "SELECT count(*) FROM parliament.raw_document WHERE request = 'data.gov.lt/teises_aktai?nuo=2024-11-14'")).ShouldBe(1);
    }

    [Fact]
    public async Task The_answer_is_asked_again_after_six_hours_and_an_act_no_longer_listed_is_deleted()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses, On);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        import.TakeRequests();

        import.Clock.Advance(TimeSpan.FromHours(1));
        await import.RunAsync();
        import.TakeRequests().ShouldNotContain(r => r.Contains(Path, StringComparison.Ordinal), "not due within six hours");

        var json = Encoding.UTF8.GetString(responses.LegalActs!);
        responses.LegalActs = Encoding.UTF8.GetBytes(json
            .Replace("\"isigalioja\": \"2027-01-01\"", "\"isigalioja\": \"2027-02-01\"", StringComparison.Ordinal)
            .Replace("\"00000000000000000000000000009902\"", "\"000000000000000000000000000099ff\"", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(6));
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        import.TakeRequests().ShouldContain(r => r.Contains(Path, StringComparison.Ordinal));
        (await database.ScalarAsync<DateOnly>("SELECT in_force_on FROM parliament.legal_act WHERE number = 'XV-9901'")).ShouldBe(new DateOnly(2027, 2, 1));
        (await database.RowsAsync("SELECT id FROM parliament.legal_act WHERE number = 'XV-9902'")).ShouldBe(["000000000000000000000000000099ff"]);
        (await CountAsync()).ShouldBe(2);
    }

    /// <summary>Design 8.13.3: a description's check against the act counts from here, not from the publication day alone.</summary>
    [Fact]
    public async Task An_act_keeps_when_it_was_first_read_with_a_publication_day()
    {
        var responses = StandInFixture.Responses();
        var published = Encoding.UTF8.GetString(responses.LegalActs!);
        const string Day = "\"paskelbta_tar\": \"2026-09-24\"";
        published.ShouldContain(Day);
        responses.LegalActs = Encoding.UTF8.GetBytes(published.Replace(Day, "\"paskelbta_tar\": null", StringComparison.Ordinal));
        await using var import = new ImportHarness(database, responses, On);
        Task<List<string>> ReadAsync() => database.RowsAsync(
            "SELECT number, published_read_at IS NOT NULL FROM parliament.legal_act ORDER BY number");
        Task<DateTime> ReadAtAsync() => database.ScalarAsync<DateTime>("SELECT published_read_at FROM parliament.legal_act WHERE number = 'XV-9901'");

        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await ReadAsync()).ShouldBe(["XV-9901 | False", "XV-9902 | True"], "not yet published, so not yet read as published");

        responses.LegalActs = Encoding.UTF8.GetBytes(published);
        import.Clock.Advance(TimeSpan.FromHours(6));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        var first = await ReadAtAsync();
        first.ShouldBe(import.Clock.GetUtcNow().UtcDateTime, TimeSpan.FromMinutes(1));

        responses.LegalActs = Encoding.UTF8.GetBytes(published.Replace("\"isigalioja\": \"2027-01-01\"", "\"isigalioja\": \"2027-02-01\"", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(6));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await ReadAtAsync()).ShouldBe(first, "a later change of the act does not move it");
    }

    [Fact]
    public async Task An_answer_holding_fewer_rows_than_its_total_is_not_applied_and_fails_the_run()
    {
        var responses = StandInFixture.Responses();
        responses.LegalActs = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(responses.LegalActs!)
            .Replace("\"total\": 4", "\"total\": 5", StringComparison.Ordinal));
        await using var import = new ImportHarness(database, responses, On);

        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("failed");
        outcome.Error.ShouldNotBeNull().ShouldContain("fewer rows than its total");
        (await CountAsync()).ShouldBe(0);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.bill")).ShouldBe(3, "the Seimas's answers are in");
    }

    /// <summary>Without a total that can be read, nothing says the answer is whole: the acts it does not hold are kept.</summary>
    [Theory]
    [InlineData("\"total\": \"4\"")]
    [InlineData("\"total\": null")]
    [InlineData("\"count\": 4")]
    public async Task An_answer_without_a_readable_total_deletes_no_act_and_fails_the_run(string total)
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses, On);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await CountAsync()).ShouldBe(2);

        var json = Encoding.UTF8.GetString(responses.LegalActs!);
        json.ShouldContain("\"total\": 4");
        responses.LegalActs = Encoding.UTF8.GetBytes(json
            .Replace("\"total\": 4", total, StringComparison.Ordinal)
            .Replace("\"00000000000000000000000000009902\"", "\"\"", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(6));
        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("failed");
        outcome.Error.ShouldNotBeNull().ShouldContain("total");
        (await CountAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task When_the_portal_cannot_be_reached_the_run_still_succeeds_and_asks_again_next_time()
    {
        var body = StandInFixture.Responses().LegalActs!;
        var portal = new SeimasClientTests.ScriptedHandler(n => n <= 3
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        await using var import = new ImportHarness(database, settings: On, legalActsHandler: portal);

        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await CountAsync()).ShouldBe(0);

        import.Clock.Advance(TimeSpan.FromMinutes(20));
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        portal.Requests.Count.ShouldBe(4, "three attempts, then the next run's");
        (await CountAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task The_portal_is_asked_with_a_post_naming_the_Seimas_the_term_start_and_the_columns()
    {
        string? sent = null;
        var body = StandInFixture.Responses().LegalActs!;
        var portal = new SeimasClientTests.ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) })
        {
            Inspect = request =>
            {
                request.Method.ShouldBe(HttpMethod.Post);
                request.RequestUri!.AbsolutePath.ShouldBe("/v1/data/organizations/188605295/tables/teisesaktai_dokumentas/query");
                sent = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            },
        };
        await using var import = new ImportHarness(database, settings: On, legalActsHandler: portal);

        (await import.RunAsync()).Status.ShouldBe("succeeded");

        sent.ShouldNotBeNull();
        sent.ShouldContain("\"filter\":\"priemusi_inst=Lietuvos Respublikos Seimas\\u0026priimtas._ge=2024-11-14\"");
        sent.ShouldContain("\"select\":\"dokumento_id,atv_dok_nr,rusis,pavadinimas,priimtas,paskelbta_tar,tar_kodas,isigalioja,isigal_sal,negalioja,nuoroda\"");
        sent.ShouldContain("\"limit\":20000");
    }
}
