using System.Net;
using System.Text;
using Lt2.Audit;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.13, "Reading the official texts": a bill's explanatory note and text read from e-seimas (a stand-in handler here:
/// nothing calls e-seimas), the note first, each with its portal address; a list or text that cannot be read is noted for
/// /seimo-duomenys and left out; a bill without an e-seimas address is looked up by its number. Invented XVP-94xx only, removed after each
/// test.
/// </summary>
public sealed class BillTextReadingTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string BillId = "00000000cccc11f1cccc000000009401";
    private const string NoteId = "00000000cccc11f1cccc000000009402";
    private const string ComparisonId = "00000000cccc11f1cccc000000009405";
    private const string BillPortal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/" + BillId;
    private const string OtherId = "00000000cccc11f1cccc000000009404";
    private const string OtherPortal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/" + OtherId;
    private const string NotePortal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + NoteId;

    private readonly ESeimas _eSeimas = new();

    public async ValueTask InitializeAsync()
    {
        await ForgetAsync();
        await Database.ExecuteAsync(
            "INSERT INTO parliament.bill (id, number, title, e_seimas_url) VALUES (gen_random_uuid(), 'XVP-9401', 'Išgalvoto įstatymo projektas', @u)", ("u", BillPortal));
        await Database.ExecuteAsync("INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), 'XVP-9402', 'Projektas be adreso')");
    }

    public async ValueTask DisposeAsync() => await ForgetAsync();

    [Fact]
    public async Task The_explanatory_note_and_the_bill_s_text_are_read_note_first_with_their_addresses()
    {
        var source = Source();

        source.CanRead.ShouldBeTrue();
        var (address, documents) = await source.ReadAsync("XVP-9401", CancellationToken.None);
        address.ShouldBe(BillPortal);
        documents.Select(d => $"{d.Kind} | {d.Address} | {d.Text}").ToList().ShouldBe([
            $"explanatory-note | {NotePortal} | AIŠKINAMASIS RAŠTAS\nProjekto tikslas – išgalvotas.",
            $"bill-text | {BillPortal} | ĮSTATYMO PROJEKTAS\n1 straipsnis. Išgalvota.",
        ]);
        _eSeimas.Cookie.ShouldBe("JSESSIONID=s1; TS01=t1", "the tab is opened in the portal page's session");
        _eSeimas.Form.ShouldContain("jakarta.faces.ViewState=vs%2B1");
        _eSeimas.Form.ShouldContain("mainForm%3AaccordionRight_newTab=mainForm%3AaccordionRight%3AtabRelatedDocuments");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.reading_problem WHERE source = 'bill-text' AND address LIKE '%cccc11f1cccc%'")).ShouldBe(0);
    }

    [Fact]
    public async Task A_related_list_that_cannot_be_read_is_noted_and_the_bill_s_text_is_still_read()
    {
        _eSeimas.Answer = "<html><body>Just a moment...</body></html>";

        var documents = (await Source().ReadAsync("XVP-9401", CancellationToken.None)).Documents;

        documents.ShouldHaveSingleItem().Kind.ShouldBe(BillDocumentKinds.BillText);
        (await Database.ScalarAsync<string>("SELECT code || ' ' || detail FROM parliament.reading_problem WHERE source = 'bill-text' AND address = @u", ("u", BillPortal)))
            .ShouldBe("no-related no-list");
    }

    [Fact]
    public async Task A_bill_without_an_explanatory_note_gives_its_text_and_notes_nothing()
    {
        _eSeimas.Answer = Answer("<div><span style=\"font-weight: bold\">1. </span>Teisės departamento išvada XVP-9401 2026-04-16"
            + "<a href=\"/portal/legalAct/lt?documentId=00000000cccc11f1cccc000000009403&amp;category=TAK\">IŠVADA</a></div>");

        (await Source().ReadAsync("XVP-9401", CancellationToken.None)).Documents.ShouldHaveSingleItem().Kind.ShouldBe(BillDocumentKinds.BillText);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.reading_problem WHERE source = 'bill-text' AND address LIKE '%cccc11f1cccc%'")).ShouldBe(0);
    }

    /// <summary>A new version often comes without an explanatory note: the one of the nearest earlier version that has it is read, as such, after the bill's text.</summary>
    [Fact]
    public async Task A_version_without_an_explanatory_note_gives_the_earlier_version_s_as_a_kind_of_its_own()
    {
        const string First = "00000000cccc11f1cccc000000009407";
        var withNote = _eSeimas.Answer;
        _eSeimas.Answer = EarlierVersion(OtherId);
        _eSeimas.Earlier[OtherId] = EarlierVersion(First);
        _eSeimas.Earlier[First] = withNote;

        var (address, documents) = await Source().ReadAsync("XVP-9401", CancellationToken.None);

        address.ShouldBe(BillPortal, "the description is of this version");
        documents.Select(d => $"{d.Kind} | {d.Address}").ShouldBe([$"bill-text | {BillPortal}", $"explanatory-note-earlier | {NotePortal}"]);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.reading_problem WHERE source = 'bill-text' AND address LIKE '%cccc11f1cccc%'")).ShouldBe(0);

        _eSeimas.Earlier[OtherId] = "<html><body>Just a moment...</body></html>";
        (await Source().ReadAsync("XVP-9401", CancellationToken.None)).Documents.ShouldHaveSingleItem().Kind.ShouldBe(BillDocumentKinds.BillText);
        (await Database.ScalarAsync<string>("SELECT code || ' ' || detail FROM parliament.reading_problem WHERE source = 'bill-text' AND address = @u", ("u", OtherPortal)))
            .ShouldBe("no-related no-list");
    }

    [Fact]
    public async Task Versions_that_name_each_other_end_the_search_for_a_note()
    {
        _eSeimas.Answer = EarlierVersion(OtherId);
        _eSeimas.Earlier[OtherId] = EarlierVersion(BillId);

        (await Source().ReadAsync("XVP-9401", CancellationToken.None)).Documents.ShouldHaveSingleItem().Kind.ShouldBe(BillDocumentKinds.BillText);
    }

    private static string EarlierVersion(string id) => Answer(
        $"<div><span style=\"font-weight: bold\">1. </span>Įstatymo projektas <a href=\"/portal/legalAct/lt?documentId={id}&amp;category=TAP\" class=\"actualEditionLink\">PROJEKTAS</a></div>",
        "Ankstesnis projekto variantas (1)");

    [Fact]
    public async Task The_comparison_version_is_read_apart_with_its_marks_and_noted_when_it_cannot_be()
    {
        var source = Source();
        (await source.ReadComparisonAsync("XVP-9401", BillPortal, CancellationToken.None)).ShouldBeNull("none is listed");
        (await source.ReadComparisonAsync("XVP-9402", null, CancellationToken.None)).ShouldBeNull("no address");
        (await ProblemsAsync()).ShouldBe(0);

        _eSeimas.Answer = Answer("<div><span style=\"font-weight: bold\">1. </span>Lyginamasis variantas XVP-9401 2026-04-03"
            + $"<a href=\"/portal/legalAct/lt?documentId={ComparisonId}&amp;category=TAK\">LYGINAMASIS VARIANTAS</a></div>");
        var portal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + ComparisonId;
        var comparison = new BillDocument(BillDocumentKinds.Comparison, "Tarifas yra [-20-] [+15+] procentų.", portal);
        (await source.ReadComparisonAsync("XVP-9401", BillPortal, CancellationToken.None)).ShouldBe(comparison);
        await Database.ExecuteAsync("UPDATE parliament.bill SET e_seimas_url = @u WHERE number = 'XVP-9401'", ("u", OtherPortal));
        (await source.ReadComparisonAsync("XVP-9401", BillPortal, CancellationToken.None)).ShouldBe(comparison, "of the version the other texts were read for");
        await Database.ExecuteAsync("UPDATE parliament.bill SET e_seimas_url = @u WHERE number = 'XVP-9401'", ("u", BillPortal));
        (await source.ReadAsync("XVP-9401", CancellationToken.None)).Documents.ShouldHaveSingleItem().Kind
            .ShouldBe(BillDocumentKinds.BillText, "the first try does not have it");
        (await ProblemsAsync()).ShouldBe(0);

        _eSeimas.TextStatus = HttpStatusCode.ServiceUnavailable;
        (await source.ReadComparisonAsync("XVP-9401", BillPortal, CancellationToken.None)).ShouldBeNull();
        (await Database.ScalarAsync<string>("SELECT code || ' ' || detail FROM parliament.reading_problem WHERE source = 'bill-text' AND address = @u", ("u", portal)))
            .ShouldBe("fetch-failed HTTP 503");

        _eSeimas.Answer = "<html><body>Just a moment...</body></html>";
        (await source.ReadComparisonAsync("XVP-9401", BillPortal, CancellationToken.None)).ShouldBeNull();
        (await Database.ScalarAsync<string>("SELECT code || ' ' || detail FROM parliament.reading_problem WHERE source = 'bill-text' AND address = @u", ("u", BillPortal)))
            .ShouldBe("no-related no-list");

        Task<long> ProblemsAsync() =>
            Database.ScalarAsync<long>("SELECT count(*) FROM parliament.reading_problem WHERE source = 'bill-text' AND address LIKE '%cccc11f1cccc%'");
    }

    /// <summary>A list cut before a newer comparison version would give the older one, whose changes are not the bill's: none is read, and it is noted.</summary>
    [Fact]
    public async Task A_related_list_cut_after_an_older_comparison_version_gives_none()
    {
        string Row(int place, string id, string day) => $"<div><span style=\"font-weight: bold\">{place}. </span>Lyginamasis variantas XVP-9401 {day}"
            + $"<a href=\"/portal/legalAct/lt?documentId={id}&amp;category=TAK\">LYGINAMASIS VARIANTAS</a></div>";
        var older = Row(1, "00000000cccc11f1cccc000000009406", "2026-04-03");
        var whole = Answer(older + Row(2, ComparisonId, "2026-05-10"));

        _eSeimas.Answer = whole[..(whole.IndexOf(older, StringComparison.Ordinal) + older.Length)];
        (await Source().ReadComparisonAsync("XVP-9401", BillPortal, CancellationToken.None)).ShouldBeNull();
        (await Database.ScalarAsync<string>("SELECT code || ' ' || detail FROM parliament.reading_problem WHERE source = 'bill-text' AND address = @u", ("u", BillPortal)))
            .ShouldBe("no-related no-list");

        _eSeimas.Answer = whole;
        (await Source().ReadComparisonAsync("XVP-9401", BillPortal, CancellationToken.None)).ShouldNotBeNull().Address.ShouldEndWith(ComparisonId);
    }

    /// <summary>The import can give a bill its first address while the search looks for one: that one is the bill's, and its documents are read.</summary>
    [Fact]
    public async Task An_address_the_import_gives_during_the_search_is_the_one_read()
    {
        _eSeimas.Found = [(OtherId, "XVP-9402")];
        _eSeimas.WhileSearching = () => Database.ExecuteAsync("UPDATE parliament.bill SET e_seimas_url = @u WHERE number = 'XVP-9402'", ("u", BillPortal));

        var (address, documents) = await Source().ReadAsync("XVP-9402", CancellationToken.None);

        address.ShouldBe(BillPortal);
        documents.Select(d => d.Address).ShouldBe([NotePortal, BillPortal]);
        (await Database.ScalarAsync<string>("SELECT e_seimas_url FROM parliament.bill WHERE number = 'XVP-9402'")).ShouldBe(BillPortal);
    }

    [Fact]
    public async Task Texts_that_cannot_be_fetched_are_noted_and_give_nothing()
    {
        _eSeimas.TextStatus = HttpStatusCode.ServiceUnavailable;

        var reading = await Source().ReadAsync("XVP-9401", CancellationToken.None);
        (reading.Address, reading.Documents.Count).ShouldBe((BillPortal, 0));

        (await Database.ScalarAsync<string>(
                "SELECT string_agg(address || ' ' || code || ' ' || detail, ' | ' ORDER BY address) FROM parliament.reading_problem WHERE source = 'bill-text' AND address LIKE '%cccc11f1cccc%'"))
            .ShouldBe($"{NotePortal} fetch-failed HTTP 503 | {BillPortal} fetch-failed HTTP 503");
    }

    [Fact]
    public async Task A_bill_without_an_address_is_found_by_its_number_its_address_stored_and_its_texts_read()
    {
        _eSeimas.Found = [(BillId, "XVP-9402")];
        var source = Source();

        var (address, documents) = await source.ReadAsync("XVP-9402", CancellationToken.None);

        address.ShouldBe(BillPortal);
        documents.Select(d => d.Address).ShouldBe([NotePortal, BillPortal]);
        _eSeimas.SearchForm.ShouldContain("f%3AparamAdoptionNo=XVP-9402");
        _eSeimas.Searches.ShouldBe(1);
        (await Database.ScalarAsync<string>("SELECT e_seimas_url FROM parliament.bill WHERE number = 'XVP-9402'")).ShouldBe(BillPortal);

        (await source.ReadAsync("XVP-9402", CancellationToken.None)).Documents.Count.ShouldBe(2);
        _eSeimas.Searches.ShouldBe(1, "the stored address is used from then on");
    }

    [Fact]
    public async Task A_bill_the_search_does_not_list_gives_nothing_and_a_number_no_bill_has_is_not_searched_for()
    {
        _eSeimas.Found = [(BillId, "XVP-94021")];

        (await Source().ReadAsync("XVP-9402", CancellationToken.None)).ShouldBe(BillReading.Nothing);
        (await SearchProblemsAsync()).ShouldBe(0, "not found is not a failure");

        var asked = _eSeimas.Asked;
        (await Source().ReadAsync("XVP-9499", CancellationToken.None)).ShouldBe(BillReading.Nothing);
        _eSeimas.Asked.ShouldBe(asked);
    }

    [Fact]
    public async Task A_search_that_cannot_be_read_is_noted_and_stores_no_address()
    {
        _eSeimas.Found = null;

        (await Source().ReadAsync("XVP-9402", CancellationToken.None)).ShouldBe(BillReading.Nothing);

        (await SearchProblemsAsync()).ShouldBe(1);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.bill WHERE number = 'XVP-9402' AND e_seimas_url IS NULL")).ShouldBe(1);
    }

    /// <summary>Design 8.13.5: the package is known by the document an address names, not by the letters of the address.</summary>
    [Theory]
    [InlineData(OtherPortal)]
    [InlineData(OtherPortal + "/")]
    [InlineData(OtherPortal + "?jfwid=a1b2")]
    [InlineData(OtherPortal + "#tekstas")]
    public async Task A_package_is_read_however_the_other_bills_address_is_written(string address)
    {
        await Database.ExecuteAsync("UPDATE parliament.bill SET e_seimas_url = @u WHERE number = 'XVP-9402'", ("u", address));
        _eSeimas.Answer = Answer("<div><span style=\"font-weight: bold\">1. </span>Susijęs projektas XVP-9402 2026-04-03"
            + $"<a href=\"/portal/legalAct/lt?documentId={OtherId}&amp;category=TAP\" class=\"actualEditionLink\">PROJEKTAS</a></div>");

        (await Source().ReadPackageAsync("XVP-9401", CancellationToken.None)).ShouldBe(["XVP-9402"]);
        (await Source().ReadNoteAsync("XVP-9401", CancellationToken.None))!.Related.ShouldBe(["XVP-9402"]);
    }

    [Fact]
    public async Task A_package_that_cannot_be_read_is_not_an_empty_one()
    {
        (await Source().ReadPackageAsync("XVP-9401", CancellationToken.None)).ShouldBe([]);

        _eSeimas.Answer = "<html>Sistemos klaida</html>";
        (await Source().ReadPackageAsync("XVP-9401", CancellationToken.None)).ShouldBeNull();
        (await Source().ReadPackageAsync("XVP-9402", CancellationToken.None)).ShouldBeNull("its address is not known");
    }

    [Theory]
    [InlineData("</tr>")] // after the first revision's row
    [InlineData("XVP-9402(2)")] // inside the second's
    public async Task A_search_answer_cut_before_the_latest_revision_is_a_failed_search_and_the_whole_one_gives_that_revision(string cutAt)
    {
        _eSeimas.Found = [(OtherId, "XVP-9402"), (BillId, "XVP-9402(2)")];
        _eSeimas.CutAt = cutAt;

        (await Source().ReadAsync("XVP-9402", CancellationToken.None)).ShouldBe(BillReading.Nothing);

        (await SearchProblemsAsync()).ShouldBe(1);

        _eSeimas.CutAt = null;
        (await Source().ReadAsync("XVP-9402", CancellationToken.None)).Address.ShouldBe(BillPortal);
        (await Database.ScalarAsync<string>("SELECT e_seimas_url FROM parliament.bill WHERE number = 'XVP-9402'")).ShouldBe(BillPortal);
    }

    private Task<long> SearchProblemsAsync() =>
        Database.ScalarAsync<long>("SELECT count(*) FROM parliament.reading_problem WHERE source = 'bill-text' AND code = 'search-failed' AND detail = 'no-results'");

    [Fact]
    public void Without_an_e_seimas_address_nothing_reads_and_the_reader_takes_the_unavailable_source_s_place()
    {
        Source(eSeimas: null).CanRead.ShouldBeFalse();

        // The Appeals module adds its "unavailable" source with TryAdd, before or after the reader (design 8.13).
        var before = new ServiceCollection();
        before.TryAddSingleton<IBillTextSource, Unavailable>();
        Provider(before, "https://e-seimas.lrs.lt/").GetRequiredService<IBillTextSource>().ShouldNotBeOfType<Unavailable>();
        var after = new ServiceCollection();
        using (Provider(after, "https://e-seimas.lrs.lt/"))
        {
            after.TryAddSingleton<IBillTextSource, Unavailable>();
        }

        after.Where(d => d.ServiceType == typeof(IBillTextSource)).ShouldHaveSingleItem().ImplementationType.ShouldNotBe(typeof(Unavailable));
    }

    private IBillTextSource Source(string? eSeimas = "https://e-seimas.lrs.lt/") =>
        Provider(new ServiceCollection(), eSeimas).GetRequiredService<IBillTextSource>();

    private ServiceProvider Provider(ServiceCollection services, string? eSeimas)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ESeimas:BaseAddress"] = eSeimas,
            ["ESeimas:TimeoutSeconds"] = "2",
        }).Build();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Critical));
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(Database.WorkerConnectionString).Build());
        services.AddAuditModule();
        services.AddParliamentModule();
        services.AddParliamentBillTexts(configuration);
        services.AddHttpClient(Lt2.Parliament.Import.Agenda.AgendaDocumentReader.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => _eSeimas)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        return services.BuildServiceProvider();
    }

    private static string Answer(string rows, string heading = "Projektą lydintis dokumentas (1)") =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><partial-response id=\"j_id__v_0\"><changes><update id=\"mainForm:accordionRight\"><![CDATA["
        + $"<div id=\"mainForm:accordionRight:tabRelatedDocuments\"><div class=\"ui-datalist-header\">{heading}</div>"
        + rows + "</div>]]></update></changes></partial-response>";

    private async Task ForgetAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.reading_problem WHERE source = 'bill-text' AND (address LIKE '%cccc11f1cccc%' OR code = 'search-failed')");
        await Database.ExecuteAsync("DELETE FROM appeals.bill_card WHERE bill_number LIKE 'XVP-94%'");
        await Database.ExecuteAsync("DELETE FROM parliament.bill WHERE number LIKE 'XVP-94%'");
    }

    private sealed class Unavailable : IBillTextSource
    {
        public bool CanRead => false;

        public Task<BillReading> ReadAsync(string billNumber, CancellationToken cancellationToken) => Task.FromResult(BillReading.Nothing);

        public Task<BillDocument?> ReadComparisonAsync(string billNumber, string? address, CancellationToken cancellationToken) => Task.FromResult<BillDocument?>(null);
    }

    /// <summary>e-seimas: the bill's portal page (with session cookies), its related-documents tab, the two texts, and the document search.</summary>
    private sealed class ESeimas : HttpMessageHandler
    {
        public string Answer { get; set; } = BillTextReadingTests.Answer(
            "<div><span style=\"font-weight: bold\">1. </span>Aiškinamasis raštas XVP-9401 2026-04-03"
            + $"<a href=\"/portal/legalAct/lt?documentId={NoteId}&amp;category=TAK\" class=\"actualEditionLink\">AIŠKINAMASIS RAŠTAS</a></div>");

        /// <summary>The related-documents answers of the bill's earlier versions, by id.</summary>
        public Dictionary<string, string> Earlier { get; } = new(StringComparer.Ordinal);

        public HttpStatusCode TextStatus { get; set; } = HttpStatusCode.OK;

        /// <summary>The bills' texts the search lists, by id and registration number; null: its answer has no results table.</summary>
        public IReadOnlyList<(string Id, string Number)>? Found { get; set; } = [];

        /// <summary>The search's answer ends right after this text, the first time it holds it; null: it is whole.</summary>
        public string? CutAt { get; set; }

        /// <summary>What happens while the search is answering.</summary>
        public Func<Task> WhileSearching { get; set; } = () => Task.CompletedTask;

        public int Searches { get; private set; }

        public string SearchForm { get; private set; } = "";

        public int Asked { get; private set; }

        public string? Cookie { get; private set; }

        public string Form { get; private set; } = "";

        private const string SearchPage =
            "<form id=\"searchCompositeComponent:contentForm\" method=\"post\" action=\"/portal/documentSearch/lt?buildNumber=b1\">"
            + "<input type=\"hidden\" name=\"jakarta.faces.ViewState\" value=\"v1\" /><input name=\"f:paramAdoptionNo\" type=\"text\" /><input name=\"f:paramTitle\" type=\"text\" />"
            + "<select name=\"f:sortDropdown_input\"><option value=\"\">Visi</option></select><button name=\"f:searchParamPane:searchButton\" type=\"submit\">Ieškoti</button></form>";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            var url = request.RequestUri!.ToString();
            if (Earlier.Keys.Append(BillId).FirstOrDefault(id => url == $"https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/{id}") is { } opened)
            {
                var page = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        $"<html><body><form id=\"mainForm\" name=\"mainForm\" method=\"post\" action=\"/portal/legalAct/lt?documentId={opened}&amp;category=TAP&amp;buildNumber=b1\">"
                        + "<input type=\"hidden\" name=\"jakarta.faces.ViewState\" id=\"j_id__v_0:jakarta.faces.ViewState:1\" value=\"vs+1\" /></form></body></html>",
                        Encoding.UTF8, "text/html"),
                };
                page.Headers.Add("Set-Cookie", ["JSESSIONID=s1; Path=/; Secure; HttpOnly", "TS01=t1; Path=/"]);
                return page;
            }

            if (request.Method == HttpMethod.Post
                && Earlier.Keys.Append(BillId).FirstOrDefault(id => url == $"https://e-seimas.lrs.lt/portal/legalAct/lt?documentId={id}&category=TAP&buildNumber=b1") is { } listed)
            {
                request.Headers.GetValues("Faces-Request").ShouldBe(["partial/ajax"]);
                Cookie = request.Headers.TryGetValues("Cookie", out var cookie) ? string.Join("; ", cookie) : null;
                Form = await request.Content!.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(listed == BillId ? Answer : Earlier[listed], Encoding.UTF8, "text/xml") };
            }

            const string Search = "https://e-seimas.lrs.lt/portal/documentSearch/lt";
            if (url == Search)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(SearchPage, Encoding.UTF8, "text/html") };
            }

            if (url == Search + "?buildNumber=b1" && request.Method == HttpMethod.Post)
            {
                Searches++;
                await WhileSearching();
                SearchForm = await request.Content!.ReadAsStringAsync(cancellationToken);
                var rows = string.Concat((Found ?? []).Select(f =>
                    $"<tr data-ri=\"0\" data-rk=\"{f.Id}\"><td>1</td><td>Įstatymo projektas</td><td><a href=\"/portal/legalAct/lt?documentId={f.Id}&amp;category=TAP\">Projektas</a></td><td> {f.Number} </td></tr>"));
                var table = Found is null ? "" : $"<tbody id=\"searchCompositeComponent:contentForm:resultsTable_data\">{rows}</tbody>";
                var answer = $"<partial-response>{table}</partial-response>";
                answer = CutAt is { } cut ? answer[..(answer.IndexOf(cut, StringComparison.Ordinal) + cut.Length)] : answer;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "text/xml") };
            }

            var text = url switch
            {
                $"https://e-seimas.lrs.lt/rs/legalact/TAK/{NoteId}/" =>
                    "<html><head><style>p{}</style></head><body><p>AIŠKINAMASIS RAŠTAS</p><p>Projekto tikslas&nbsp;– išgalvotas.</p></body></html>",
                $"https://e-seimas.lrs.lt/rs/legalact/TAP/{BillId}/" =>
                    "<html><body><p>ĮSTATYMO PROJEKTAS</p><p>1 straipsnis.\r\nIšgalvota.</p></body></html>",
                $"https://e-seimas.lrs.lt/rs/legalact/TAK/{ComparisonId}/" => "<html><body><p>Tarifas yra <s>20</s> <b>15</b> procentų.</p></body></html>",
                _ => throw new InvalidOperationException("Unexpected request " + url),
            };
            return new HttpResponseMessage(TextStatus) { Content = new StringContent(text, Encoding.UTF8, "text/html") };
        }
    }
}
