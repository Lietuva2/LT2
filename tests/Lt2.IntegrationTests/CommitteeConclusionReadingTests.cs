using System.Net;
using System.Net.Http.Json;
using System.Text;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Audit;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Parliament;
using Lt2.SharedKernel;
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

    /// <summary>Its lines are on the other bill's proposals, also in an additional one: no opinion of it stands beside this bill's.</summary>
    [Theory]
    [InlineData("KOMITETO IŠVADA")]
    [InlineData("KOMITETO PAPILDOMA IŠVADA")]
    public async Task A_conclusion_naming_another_bill_is_noted_and_changes_nothing(string kind)
    {
        await ProposalAsync("XVP-9301", Day.AddDays(-5));
        _text.Html = WithOpinion(Conclusion("Biudžeto ir finansų komitetas", "XVP-0412", "pritarti", "bendru sutarimu")).Replace("KOMITETO IŠVADA", kind, StringComparison.Ordinal);
        if (kind.Contains("PAPILDOMA", StringComparison.Ordinal))
        {
            _text.Html = _text.Html[.._text.Html.IndexOf("<p>7.2.", StringComparison.Ordinal)];
        }

        (await RunAsync()).ShouldHaveSingleItem().ShouldSatisfyAllConditions(o => o.Problem.ShouldBe(ReadingProblems.OtherBill), o => o.Detail.ShouldBe("XVP-0412"));
        (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM parliament.committee_conclusion c JOIN parliament.bill b ON b.id = c.bill_id WHERE b.number = 'XVP-9301'")).ShouldBe(0);
        using var visitor = NewBrowser();
        async Task NoneAsync()
        {
            (await visitor.GetJsonAsync<BillProposalsResponse>(ParliamentRoutes.BillProposalsByNumber("XVP-9301"))).Items.ShouldHaveSingleItem().Opinion.ShouldBeNull();
            (await visitor.Client.GetStringAsync("/seimas/XVP-9301")).ShouldNotContain(Id);
        }

        await NoneAsync();

        // One read before with its lines kept: they go when it is read again from its kept text.
        await Database.ExecuteAsync(
            """
            UPDATE parliament.conclusion_document SET opinions_version = 2, status = 'skipped', problem = NULL WHERE id = @i;
            INSERT INTO parliament.conclusion_opinion (document_id, position, makers, proposed_on, part, opinion) VALUES (@i, 1, 'Seimo narys J.Petraitis', @d, '5 straipsnis', 'rejected');
            """, ("i", Id), ("d", Day.AddDays(-6)));
        (await RunAsync()).ShouldHaveSingleItem().Problem.ShouldBe(ReadingProblems.OtherBill);
        await NoneAsync();
        _text.Asked.ShouldBe(1);
    }

    /// <summary>An open proposal of Jonas Petraitis to the bill.</summary>
    private Task ProposalAsync(string bill, DateOnly registered) => Database.ExecuteAsync(
        """
        WITH p AS (INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn)
                   SELECT gen_random_uuid(), id, number, @d, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/pasiulymas' || number, false FROM parliament.bill WHERE number = @b RETURNING id)
        INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id) SELECT id, 1, 'Jonas Petraitis', NULL FROM p;
        """, ("b", bill), ("d", registered));

    /// <summary>The conclusion with a table that has a line against Jonas Petraitis's proposal, dated six days before it.</summary>
    private static string WithOpinion(string conclusion) => conclusion.Replace(
        "<p>7.2.",
        "<table><tr><td rowspan=2>Eil. Nr.</td><td rowspan=2>Pasiūlymo teikėjas, data</td><td colspan=3>Siūloma keisti</td><td rowspan=2>Pasiūlymo turinys</td><td rowspan=2>Komiteto nuomonė</td></tr>"
        + $"<tr><td>str.</td><td>str. d.</td><td>p.</td></tr><tr><td>1.</td><td>Seimo narys J.Petraitis, {Day.AddDays(-6):yyyy-MM-dd}</td><td>5</td><td></td><td></td><td>…</td><td>Nepritarti.</td></tr></table><p>7.2.",
        StringComparison.Ordinal);

    /// <summary>
    /// The heading's number is mistyped, and the decision refers to another bill before its own: the conclusion is this bill's, so its
    /// opinions stay beside the proposal. Taken for the other bill's, they would be dropped.
    /// </summary>
    [Fact]
    public async Task A_conclusion_with_its_number_mistyped_keeps_its_opinions_though_it_refers_to_another_bill_first()
    {
        await ProposalAsync("XVP-9301", Day.AddDays(-5));
        _text.Html = WithOpinion(Conclusion(
            "Biudžeto ir finansų komitetas", "XV-9301", "sujungus su projektu Nr. XVP-0412, pritarti komiteto patobulintam projektui XVP-9301(2)", "bendru sutarimu"));

        (await RunAsync()).ShouldHaveSingleItem().ShouldSatisfyAllConditions(o => o.Status.ShouldBe(ConclusionDocumentStatuses.Saved), o => o.Problem.ShouldBeNull());
        using var visitor = NewBrowser();
        (await visitor.GetJsonAsync<BillProposalsResponse>(ParliamentRoutes.BillProposalsByNumber("XVP-9301"))).Items.ShouldHaveSingleItem()
            .Opinion.ShouldNotBeNull().Parts.ShouldBe([new ProposalOpinionPartResponse("rejected", null)]);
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
        await ProposalAsync("XVP-9301", Day.AddDays(-5));
        _text.Found = Id;
        _text.Html = WithOpinion(Conclusion("Biudžeto ir finansų komitetas", "XVP-9301", "pritarti", "bendru sutarimu"));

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

    /// <summary>Design 8.33.3: e-seimas is asked for a bill's conclusions once an hour at most, by the worker and moderators together, in vain too.</summary>
    [Fact]
    public async Task A_failed_search_is_noted_and_tried_again_after_an_hour()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.conclusion_document WHERE id = @i", ("i", Id));
        await ProposalAsync("XVP-9301", Day);

        (await RunAsync()).ShouldBeEmpty();
        (await Database.ScalarAsync<string>("SELECT code || ' ' || detail FROM parliament.reading_problem WHERE address = @u", ("u", Search))).ShouldBe("search-failed no-results");
        await RunAsync();
        _text.Searches.ShouldBe(1);

        // Pressed for one proposal after another, a moderator is told the same without another search; a known conclusion is still read.
        await using var host = new WebHost(Database, _text);
        using var moderator = await StaffMembers.ActiveAsync(host, Database, "moderator");
        var path = ParliamentRoutes.BillConclusionsOf("XVP-9301");
        await Database.ExecuteAsync("INSERT INTO parliament.conclusion_document (id, bill_number, found_at, status, attempts) VALUES (@i, 'XVP-9301', now(), 'pending', 0)", ("i", Id));
        _text.Html = Conclusion("Biudžeto ir finansų komitetas", "XVP-9301", "pritarti", "bendru sutarimu");
        for (var i = 0; i < 2; i++)
        {
            await (await moderator.Browser.SendAsync(HttpMethod.Post, path)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "conclusions.not-fetched");
        }

        (_text.Searches, _text.Asked).ShouldBe((1, 1));
        await Database.ExecuteAsync("UPDATE parliament.bill SET conclusions_tried_at = now() - interval '61 minutes' WHERE number = 'XVP-9301'");
        await (await moderator.Browser.SendAsync(HttpMethod.Post, path)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "conclusions.not-fetched");
        await RunAsync();
        _text.Searches.ShouldBe(2, "the moderator's own failed one counts for the worker too");

        await Database.ExecuteAsync("UPDATE parliament.bill SET conclusions_tried_at = now() - interval '61 minutes' WHERE number = 'XVP-9301'");
        _text.Found = Id;
        (await moderator.Browser.SendAsync(HttpMethod.Post, path)).StatusCode.ShouldBe(HttpStatusCode.OK);
        _text.Searches.ShouldBe(3);
    }

    /// <summary>The moderator left while e-seimas was answering: the search was made, so it counts for the hour.</summary>
    [Fact]
    public async Task A_search_the_moderator_left_counts_for_the_hour()
    {
        await using var host = new WebHost(Database, _text);
        using var moderator = await StaffMembers.ActiveAsync(host, Database, "moderator");
        await Database.ExecuteAsync("DELETE FROM parliament.conclusion_document WHERE id = @i", ("i", Id));
        await ProposalAsync("XVP-9301", Day);
        using var left = new CancellationTokenSource();
        _text.OnSearch = async _ =>
        {
            await left.CancelAsync();
            left.Token.ThrowIfCancellationRequested();
        };
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await Should.ThrowAsync<OperationCanceledException>(
                () => scope.ServiceProvider.GetRequiredService<IBillConclusions>().LookUpAsync("XVP-9301", new StaffActor(Guid.NewGuid(), "moderator", null), left.Token));
        }

        (_text.OnSearch, _text.Found) = (null, Id);
        _text.Html = Conclusion("Biudžeto ir finansų komitetas", "XVP-9301", "pritarti", "bendru sutarimu");
        var path = ParliamentRoutes.BillConclusionsOf("XVP-9301");
        await (await moderator.Browser.SendAsync(HttpMethod.Post, path)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "conclusions.not-fetched");
        await RunAsync();
        _text.Searches.ShouldBe(1);

        await Database.ExecuteAsync("UPDATE parliament.bill SET conclusions_tried_at = now() - interval '61 minutes' WHERE number = 'XVP-9301'");
        (await moderator.Browser.SendAsync(HttpMethod.Post, path)).StatusCode.ShouldBe(HttpStatusCode.OK);
        _text.Searches.ShouldBe(2);
    }

    /// <summary>The worker chose its bills before a moderator had one of them looked up: it is not looked up again.</summary>
    [Fact]
    public async Task What_a_moderator_had_looked_up_during_the_workers_run_is_not_looked_up_again()
    {
        await using var host = new WebHost(Database, _text);
        using var moderator = await StaffMembers.ActiveAsync(host, Database, "moderator");
        await Database.ExecuteAsync("DELETE FROM parliament.conclusion_document WHERE id = @i", ("i", Id));
        await Database.ExecuteAsync("INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), 'XVP-9302', 'Kitas išgalvotas projektas')");
        await ProposalAsync("XVP-9302", Day);
        await ProposalAsync("XVP-9301", Day.AddDays(-5));
        _text.Found = Id;
        _text.Html = Conclusion("Biudžeto ir finansų komitetas", "XVP-9301", "pritarti", "bendru sutarimu");
        _text.OnSearch = async form =>
        {
            if (form.Contains("XVP-9302", StringComparison.Ordinal))
            {
                (await moderator.Browser.SendAsync(HttpMethod.Post, ParliamentRoutes.BillConclusionsOf("XVP-9301"))).StatusCode.ShouldBe(HttpStatusCode.OK);
            }
        };

        await RunAsync();
        (_text.Searches, _text.Asked).ShouldBe((2, 1), "one for each bill");
    }

    /// <summary>What was found and read stays saved when the moderator leaves meanwhile, and the audit log says who asked.</summary>
    [Fact]
    public async Task A_look_up_the_moderator_left_is_in_the_audit_log()
    {
        const string second = "00000000bbbb11f1bbbb000000009302";
        var staff = Guid.NewGuid();
        await using var host = new WebHost(Database, _text);
        await Database.ExecuteAsync("INSERT INTO parliament.conclusion_document (id, bill_number, found_at, status, attempts) VALUES (@i, 'XVP-9301', now() + interval '1 second', 'pending', 0)", ("i", second));
        _text.Found = Id;
        _text.Html = Conclusion("Biudžeto ir finansų komitetas", "XVP-9301", "pritarti", "bendru sutarimu");
        using var left = new CancellationTokenSource();
        _text.OnDocument = async id =>
        {
            if (id == second)
            {
                await left.CancelAsync();
            }
        };

        await using var scope = host.Services.CreateAsyncScope();
        await Should.ThrowAsync<OperationCanceledException>(
            () => scope.ServiceProvider.GetRequiredService<IBillConclusions>().LookUpAsync("XVP-9301", new StaffActor(staff, "moderator", null), left.Token));

        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_conclusion c JOIN parliament.bill b ON b.id = c.bill_id WHERE b.number = 'XVP-9301'")).ShouldBe(1, "the first was saved");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'moderation.conclusions.look-up' AND target = 'bill:XVP-9301' AND actor_user_id = @s", ("s", staff))).ShouldBe(1);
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
        (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'moderation.conclusions.look-up' AND target = 'bill:XVP-9301' AND actor_user_id IS NOT NULL AND occurred_at >= @s", ("s", since)))
            .ShouldBe(3, "one for each ask");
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

        /// <summary>What happens while the search, or a document, is answered.</summary>
        public Func<string, Task>? OnSearch { get; set; }

        public Func<string, Task>? OnDocument { get; set; }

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
                if (OnSearch is not null)
                {
                    await OnSearch(SearchForm);
                }

                return Page(Found is null ? "<partial-response></partial-response>"
                    : $"<tbody id=\"searchCompositeComponent:contentForm:resultsTable_data\"><tr data-ri=\"0\" data-rk=\"{Found}\"><td>1</td><td>Pagrindinio komiteto išvada</td>"
                      + $"<td><a href=\"/portal/legalAct/lt?documentId={Found}&amp;category=TAK\">Išvada</a></td><td>XVP-9301</td></tr></tbody>");
            }

            Asked++;
            request.RequestUri!.ToString().ShouldStartWith($"https://e-seimas.lrs.lt/rs/legalact/TAK/{Id[..^1]}");
            if (OnDocument is not null)
            {
                await OnDocument(request.RequestUri.Segments[^1].TrimEnd('/'));
                cancellationToken.ThrowIfCancellationRequested();
            }

            return Page(Html, Status);
        }

        private static HttpResponseMessage Page(string html, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(html, Encoding.UTF8, "text/html") };
    }
}
