using System.Net;
using System.Text;
using Lt2.Parliament.ImportTests.Client;
using Lt2.Parliament.ImportTests.StandIn;

namespace Lt2.Parliament.ImportTests.Import;

/// <summary>
/// Design 7.2, "Proposals to bills": data.gov.lt's proposals to draft acts (dataset 2611) are read with the Seimas's open
/// data when <c>Proposals:BaseAddress</c> is set, kept only for known bills, their authors matched to MPs by name, and a
/// portal that cannot be reached does not fail the run.
/// </summary>
[Collection(ImportDatabaseGroup.Name)]
public sealed class ProposalImportTests(ImportDatabase database) : IAsyncLifetime
{
    private static readonly Dictionary<string, string?> On = new() { ["Proposals:BaseAddress"] = "http://seimas-standin.test/" };

    public async ValueTask InitializeAsync() => await database.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task<long> CountAsync(string table) => database.ScalarAsync<long>($"SELECT count(*) FROM parliament.{table}");

    private Task<List<string>> ProposalsAsync() => database.RowsAsync("""
        SELECT b.number, p.revision, p.registered_on, p.withdrawn, p.institution,
               (SELECT string_agg(a.name || CASE WHEN a.person_id IS NULL THEN '' ELSE '*' END, ', ' ORDER BY a.position)
                FROM parliament.bill_proposal_author a WHERE a.proposal_id = p.id)
        FROM parliament.bill_proposal p JOIN parliament.bill b ON b.id = p.bill_id
        WHERE p.gone_at IS NULL
        ORDER BY p.registered_on
        """);

    [Fact]
    public async Task Without_an_address_data_gov_lt_is_not_asked()
    {
        await using var import = new ImportHarness(database);

        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("succeeded");
        import.TakeRequests().ShouldNotContain(r => r.Contains("pasiulyti_ta", StringComparison.Ordinal));
        (await CountAsync("bill_proposal")).ShouldBe(0);
    }

    [Fact]
    public async Task The_proposals_to_known_bills_are_kept_with_their_authors_matched_to_MPs_by_name()
    {
        await using var import = new ImportHarness(database, settings: On);

        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("succeeded");
        outcome.Requests.ShouldBe(27, "the Seimas's 26 and one to data.gov.lt");
        import.Logs.Errors.ShouldBeEmpty();
        (await ProposalsAsync()).ShouldBe(
        [
            "XVP-0412 | XVP-0412 | 09/10/2026 | False | Pavyzdinė mokesčių mokėtojų asociacija | ∅",
            "XVP-0618 | XVP-0618 | 09/12/2026 | False | ∅ | Ona Jonaitienė*",
            "XVP-0412 | XVP-0412 | 09/14/2026 | False | ∅ | Jonas Petraitis*",
            "XVP-0412 | XVP-0412 | 09/15/2026 | True | ∅ | Petras Pavyzdys",
            "XVP-0412 | XVP-0412(2) | 09/16/2026 | False | ∅ | Ona Jonaitienė*, Marius Ąžuolaitis*, Eglė Beržinytė*, Vytautas Klevinskas*",
        ]);
        (await database.ScalarAsync<bool>("SELECT bool_and(synthetic) FROM parliament.raw_document")).ShouldBeTrue();
    }

    [Fact]
    public async Task The_answer_is_asked_again_after_six_hours_and_a_proposal_no_longer_listed_is_gone()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses, On);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        var before = await ProposalsAsync();
        import.TakeRequests();

        import.Clock.Advance(TimeSpan.FromHours(1));
        await import.RunAsync();
        import.TakeRequests().ShouldNotContain(r => r.Contains("pasiulyti_ta", StringComparison.Ordinal), "not due within six hours");

        import.Clock.Advance(TimeSpan.FromHours(6));
        await import.RunAsync();
        import.TakeRequests().ShouldContain(r => r.Contains("pasiulyti_ta", StringComparison.Ordinal));
        (await ProposalsAsync()).ShouldBe(before, "the same answer changes nothing");
        const string moments = "SELECT count(DISTINCT listed_at) FROM parliament.bill_proposal WHERE listed_at IS NOT NULL";
        (await database.ScalarAsync<long>(moments)).ShouldBe(1, "when the site first had them stays, one moment for all of a reading (design 8.33.9)");

        var json = Encoding.UTF8.GetString(responses.Proposals!);
        responses.Proposals = Encoding.UTF8.GetBytes(json.Replace("Jonas Petraitis", "Jonas  Petraitis", StringComparison.Ordinal)
            .Replace("\"00000000-0000-4000-8000-000000000006\"", "\"00000000-0000-4000-8000-0000000000ff\"", StringComparison.Ordinal)
            .Replace("TAK/00000000000000000000000000000006", "TAK/000000000000000000000000000000ff", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(6));
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        var after = await ProposalsAsync();
        after.Count.ShouldBe(5);
        (await database.ScalarAsync<long>(moments)).ShouldBe(2, "the one new proposal has its own");
        after.ShouldContain(r => r.EndsWith("| Jonas Petraitis*", StringComparison.Ordinal), "spaces in a name do not lose the MP");
        (await database.ScalarAsync<long>(
            "SELECT count(*) FROM parliament.bill_proposal WHERE id = '00000000-0000-4000-8000-000000000006' AND gone_at IS NOT NULL")).ShouldBe(1, "kept, but gone");
        (await database.ScalarAsync<long>(
            "SELECT count(*) FROM parliament.bill_proposal WHERE id = '00000000-0000-4000-8000-0000000000ff'")).ShouldBe(1);
    }

    /// <summary>
    /// A proposal the source leaves out for a while comes back as itself: its description, what a moderator decided and the support
    /// it was given (kept by its id) are its own still. A row the source moves to another document or bill is another proposal.
    /// </summary>
    [Fact]
    public async Task A_proposal_that_comes_back_is_the_same_one_and_a_row_moved_to_another_document_or_bill_is_not()
    {
        const string row = "00000000-0000-4000-8000-000000000001";
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses, On);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        var original = Encoding.UTF8.GetString(responses.Proposals!);
        await database.RowsAsync($"""
            WITH t AS (INSERT INTO parliament.proposal_attempt (proposal_id, tried_at, outcome, asked_provider) VALUES ('{row}', now(), 'moderator', false) RETURNING 1) SELECT 1 FROM t
            """);
        async Task ReadAsync(string json)
        {
            responses.Proposals = Encoding.UTF8.GetBytes(json);
            import.Clock.Advance(TimeSpan.FromHours(7));
            (await import.RunAsync()).Status.ShouldBe("succeeded");
        }

        Task<List<string>> ListedAsync() => database.RowsAsync($"""
            SELECT (p.id = '{row}')::text, b.number, (a.outcome IS NOT NULL)::text FROM parliament.bill_proposal p JOIN parliament.bill b ON b.id = p.bill_id
            LEFT JOIN parliament.proposal_attempt a ON a.proposal_id = p.id
            WHERE p.gone_at IS NULL AND coalesce(p.source_id, p.id) = '{row}'
            """);

        var array = System.Text.Json.Nodes.JsonNode.Parse(original)!;
        string With(Action<System.Text.Json.Nodes.JsonArray, System.Text.Json.Nodes.JsonNode> change)
        {
            var copy = array.DeepClone();
            var rows = copy["_data"]!.AsArray();
            change(rows, rows.Single(r => (string?)r!["_id"] == row)!);
            return copy.ToJsonString();
        }

        var number = (await ListedAsync()).ShouldHaveSingleItem().Split(" | ")[1];
        await ReadAsync(With((rows, r) => rows.Remove(r)));
        (await ListedAsync()).ShouldBeEmpty("the source left it out");
        await ReadAsync(original);
        (await ListedAsync()).ShouldBe([$"true | {number} | true"], "the moderator's decision is still its own");

        await ReadAsync(With((_, r) => r["nuoroda"] = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/ffffffffaaaa11f1aaaa000000000001"));
        (await ListedAsync()).ShouldBe([$"false | {number} | false"], "another document is another proposal");
        await ReadAsync(With((_, r) => r["reg_nr"] = "XVP-0618"));
        (await ListedAsync()).ShouldBe(["false | XVP-0618 | false"], "and so is one to another bill");
        await ReadAsync(original);
        (await ListedAsync()).ShouldBe([$"true | {number} | true"]);

        const string renamed = "00000000-0000-4000-8000-0000000000a1";
        await ReadAsync(With((_, r) => r["_id"] = renamed));
        (await database.RowsAsync($"SELECT id::text FROM parliament.bill_proposal WHERE gone_at IS NULL AND source_id = '{renamed}'"))
            .ShouldBe([row], "the same bill and document under another id is the same proposal, with all that is kept by its own id");
        await ReadAsync(original);
        (await ListedAsync()).ShouldBe([$"true | {number} | true"]);
    }

    /// <summary>
    /// Design 8.33.8: the first run that sees a proposal withdrawn keeps when, once, for its supporters' email; one withdrawn before
    /// that was kept gets no moment.
    /// </summary>
    [Fact]
    public async Task When_a_proposal_is_first_seen_withdrawn_is_kept_once_and_goes_when_it_is_considered_again()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses, On);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        var original = Encoding.UTF8.GetString(responses.Proposals!);
        var withdrawn = original.Replace("reg_nr\": \"XVP-0412\",\n   \"pavadinimas\": \"PASIŪLYMAS dėl Gyventojų pajamų mokesčio įstatymo pataisos projekto\",",
            "reg_nr\": \"XVP-0412\",\n   \"pavadinimas\": \"PASIŪLYMAS dėl Gyventojų pajamų mokesčio įstatymo pataisos projekto (atsiimtas)\",", StringComparison.Ordinal);
        withdrawn.ShouldNotBe(original);
        async Task<DateTimeOffset> ReadAsync(string json)
        {
            responses.Proposals = Encoding.UTF8.GetBytes(json);
            import.Clock.Advance(TimeSpan.FromHours(7));
            (await import.RunAsync()).Status.ShouldBe("succeeded");
            return import.Clock.GetUtcNow();
        }

        Task<List<string>> KeptAsync(int row) =>
            database.RowsAsync($"SELECT withdrawn, (extract(epoch FROM withdrawn_at)::bigint)::text FROM parliament.bill_proposal WHERE id = '00000000-0000-4000-8000-00000000000{row}'");
        (await KeptAsync(1)).ShouldBe(["False | ∅"]);
        var seen = await ReadAsync(withdrawn);
        var expected = $"True | {seen.ToUnixTimeSeconds()}";
        (await KeptAsync(1)).ShouldBe([expected]);
        await ReadAsync(withdrawn);
        (await KeptAsync(1)).ShouldBe([expected], "read again it is the same moment");
        await ReadAsync(original);
        (await KeptAsync(1)).ShouldBe(["False | ∅"]);

        await database.RowsAsync("WITH u AS (UPDATE parliament.bill_proposal SET withdrawn_at = NULL WHERE withdrawn RETURNING 1) SELECT 1 FROM u");
        await ReadAsync(withdrawn);
        (await KeptAsync(3)).ShouldBe(["True | ∅"], "withdrawn before the moment was kept");
    }

    [Fact]
    public async Task An_empty_answer_changes_nothing()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses, On);
        await import.RunAsync();

        responses.Proposals = """{"_type":"datasets/gov/lrsk/pasiulyti_ta/Pasiulymas","_data":[],"_lt2":"LT2-SYNTHETIC"}"""u8.ToArray();
        import.Clock.Advance(TimeSpan.FromHours(7));
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await CountAsync("bill_proposal")).ShouldBe(5);
    }

    [Fact]
    public async Task When_data_gov_lt_cannot_be_reached_the_run_still_succeeds_and_asks_again_next_time()
    {
        var body = StandInFixture.Responses().Proposals!;
        var portal = new SeimasClientTests.ScriptedHandler(n => n <= 3
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        await using var import = new ImportHarness(database, settings: On, proposalsHandler: portal);

        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("succeeded");
        import.Logs.Errors.ShouldNotContain(e => e.StartsWith("Parliament import", StringComparison.Ordinal), "only the retries' own log lines");
        (await CountAsync("bill_proposal")).ShouldBe(0);
        (await CountAsync("bill")).ShouldBe(3, "the Seimas's answers are in");

        import.Clock.Advance(TimeSpan.FromMinutes(20));
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        portal.Requests.Count.ShouldBe(4, "three attempts, then the next run's");
        (await CountAsync("bill_proposal")).ShouldBe(5);
    }

    [Fact]
    public async Task When_the_Seimas_cannot_be_reached_the_proposals_still_attach_to_the_bills_already_stored()
    {
        var responses = StandInFixture.Responses();
        var proposals = responses.Proposals;
        responses.Proposals = null; // data.gov.lt answers 404 at first
        await using var import = new ImportHarness(database, responses, On);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await CountAsync("bill_proposal")).ShouldBe(0);

        responses.Proposals = proposals;
        import.StandIn.FailWhen = r => r.RequestUri!.AbsolutePath.StartsWith("/sip/", StringComparison.Ordinal);
        import.Clock.Advance(TimeSpan.FromDays(2));
        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("failed", "the Seimas did not answer");
        (await ProposalsAsync()).Count.ShouldBe(5);
    }

    /// <summary>
    /// A proposal can come before its bill (an outage of the Seimas, a bill not on any agenda yet): the same answer attaches it at
    /// its next reading, once the bill is there. The bill's proposal is deleted here, as if its bill had not been known.
    /// </summary>
    [Fact]
    public async Task A_proposal_that_came_before_its_bill_attaches_once_the_bill_is_known_though_the_answer_is_the_same()
    {
        await using var import = new ImportHarness(database, settings: On);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        var all = await ProposalsAsync();
        all.Count.ShouldBe(5);
        (await database.ScalarAsync<long>(
            "WITH gone AS (DELETE FROM parliament.bill_proposal WHERE revision = 'XVP-0618' RETURNING 1) SELECT count(*) FROM gone")).ShouldBe(1);

        import.Clock.Advance(TimeSpan.FromHours(1));
        await import.RunAsync();
        (await ProposalsAsync()).Count.ShouldBe(4, "not due within six hours");

        import.Clock.Advance(TimeSpan.FromHours(6));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await ProposalsAsync()).ShouldBe(all);
    }

    [Fact]
    public async Task Before_the_Seimas_has_ever_answered_there_is_nothing_to_attach_proposals_to()
    {
        await using var import = new ImportHarness(database, settings: On);
        import.StandIn.FailWhen = r => r.RequestUri!.AbsolutePath.StartsWith("/sip/", StringComparison.Ordinal);

        (await import.RunAsync()).Status.ShouldBe("failed");

        import.TakeRequests().ShouldNotContain(r => r.Contains("pasiulyti_ta", StringComparison.Ordinal));
        (await CountAsync("bill_proposal")).ShouldBe(0);
    }

    [Fact]
    public async Task An_answer_that_cannot_be_read_fails_the_run_and_keeps_the_proposals()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses, On);
        await import.RunAsync();

        responses.Proposals = """{"_data":[],"_page":{"next":"abc"},"_lt2":"LT2-SYNTHETIC"}"""u8.ToArray();
        import.Clock.Advance(TimeSpan.FromHours(7));
        (await import.RunAsync()).Status.ShouldBe("failed");

        (await CountAsync("bill_proposal")).ShouldBe(5);
    }
}
