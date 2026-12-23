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
/// Design 8.33.3: the worker reads an open proposal's document from e-seimas (a stand-in handler here: nothing calls e-seimas),
/// asks the AI provider (a stand-in) for a title and a text, and stores them; it asks once, waits after a failure, and never
/// writes over a moderator.
/// </summary>
public sealed class ProposalDescriptionRunTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9881";
    private const string Answer = "Mažesnis tarifas parduodant šeimos verslą\n\nBūtų taikomas 15 %, o ne 32 % tarifas.";
    private static readonly Guid Newer = Guid.Parse("00000000-0000-4000-8000-000000009801");
    private static readonly Guid Older = Guid.Parse("00000000-0000-4000-8000-000000009802");

    private readonly Documents _documents = new();
    private readonly Assistant _assistant = new();
    private readonly Reopened _reopened = new();

    public async ValueTask InitializeAsync()
    {
        await Database.DeleteBillsAsync("XVP-988%");
        // Other tests' proposals are not this class's: tried already, so only its own are due.
        await Database.ExecuteAsync(
            """
            DELETE FROM parliament.proposal_attempt;
            INSERT INTO parliament.proposal_attempt (proposal_id, tried_at, outcome, asked_provider, next_at) SELECT id, now() - interval '3 days', 'too-long', false, NULL FROM parliament.bill_proposal;
            INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @bill, 'Bandomoji pataisa aprašymams');
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
            SELECT p.id, b.id, @bill, p.day, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/' || p.document, false, NULL
            FROM parliament.bill b, (VALUES (@newer, date '2026-11-20', '00000000aaaa11f1aaaa000000009801'), (@older, date '2026-11-10', '00000000aaaa11f1aaaa000000009802')) AS p(id, day, document)
            WHERE b.number = @bill;
            """,
            ("bill", Bill), ("newer", Newer), ("older", Older));
    }

    public async ValueTask DisposeAsync()
    {
        await Database.DeleteBillsAsync("XVP-988%");
        await Database.ExecuteAsync("DELETE FROM parliament.proposal_attempt; DELETE FROM parliament.reading_problem WHERE source = 'proposal-text'");
    }

    private Task<string?> StoredAsync(Guid id) =>
        Database.ScalarAsync<string?>("SELECT source || ': ' || title || ' | ' || text FROM parliament.proposal_description WHERE proposal_id = @id", ("id", id));

    private Task<string?> AttemptAsync(Guid id) =>
        Database.ScalarAsync<string?>("SELECT outcome || ' ' || asked_provider || ' ' || coalesce(round(extract(epoch FROM next_at - tried_at) / 86400)::text, '-') FROM parliament.proposal_attempt WHERE proposal_id = @id", ("id", id));

    [Fact]
    public async Task The_newest_is_described_first_from_its_document_with_the_struck_wording_marked_and_each_once()
    {
        var outcomes = await RunAsync();

        outcomes.Select(o => (o.ProposalId, o.Outcome)).ShouldBe([(Newer, "saved"), (Older, "saved")]);
        (_assistant.Asked[0].BillNumber, _assistant.Asked[0].BillTitle).ShouldBe((Bill, "Bandomoji pataisa aprašymams"));
        _assistant.Asked[0].Text.ShouldContain("[-32-] [+15+] proc.");
        (await StoredAsync(Newer)).ShouldBe("ai: Mažesnis tarifas parduodant šeimos verslą | Būtų taikomas 15 %, o ne 32 % tarifas.");
        (await AttemptAsync(Newer)).ShouldBe("saved true -");

        (await RunAsync()).ShouldBeEmpty();
        _assistant.Asked.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_document_that_cannot_be_read_is_noted_and_tried_at_the_next_run_then_after_a_day_and_an_unclear_one_after_a_week()
    {
        _documents.Fail = "00000000aaaa11f1aaaa000000009801";
        _assistant.Answer = "Iš pateikto teksto neaišku, ką pasiūlymas keistų.";

        (await RunAsync()).Select(o => o.Outcome).ShouldBe(["not-fetched", "not-enough"]);

        (await AttemptAsync(Newer)).ShouldBe("not-fetched false 0");
        (await AttemptAsync(Older)).ShouldBe("not-enough true 7");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.proposal_description WHERE proposal_id IN (@a, @b)", ("a", Newer), ("b", Older))).ShouldBe(0);
        (await Database.ScalarAsync<string>("SELECT code FROM parliament.reading_problem WHERE source = 'proposal-text' AND address LIKE '%9801'")).ShouldBe("fetch-failed");

        (await RunAsync()).ShouldHaveSingleItem().Outcome.ShouldBe("not-fetched", "the next run asks for it again");
        (await AttemptAsync(Newer)).ShouldBe("not-fetched false 1");
        (await RunAsync()).ShouldBeEmpty("both wait");

        await Database.ExecuteAsync("UPDATE parliament.proposal_attempt SET next_at = now() WHERE proposal_id = @id", ("id", Newer));
        (_documents.Fail, _assistant.Answer) = (null, Answer);
        (await RunAsync()).ShouldHaveSingleItem().Outcome.ShouldBe("saved");
    }

    [Fact]
    public async Task The_days_number_is_kept_and_a_moderators_word_is_never_written_over()
    {
        var admin = (await AdministratorAsync()).Browser;
        await using (await admin.WithSettingAsync("Ai:ProposalsPerDay", 1))
        {
            (await RunAsync()).ShouldHaveSingleItem().ProposalId.ShouldBe(Newer);
            (await RunAsync()).ShouldBeEmpty("one a day");
        }

        // A moderator removes the older one's description while the provider answers.
        _assistant.Before = () => Database.ExecuteAsync(
            "INSERT INTO parliament.proposal_attempt (proposal_id, tried_at, outcome, asked_provider, next_at) VALUES (@id, now(), 'moderator', false, NULL)", ("id", Older));
        (await RunAsync()).ShouldBeEmpty();
        (await StoredAsync(Older)).ShouldBeNull();
        (await AttemptAsync(Older)).ShouldBe("moderator true -", "theirs stays, and the ask is counted");

        _assistant.Before = null;
        await Database.ExecuteAsync("DELETE FROM parliament.proposal_description WHERE proposal_id = @id; UPDATE parliament.proposal_attempt SET outcome = 'failed', next_at = now() WHERE proposal_id = @id", ("id", Newer));
        await using (await admin.WithSettingAsync("Ai:ProposalsPerDay", 2))
        {
            (await RunAsync()).ShouldBeEmpty("two were asked about today, the moderated one too");
        }

        (await RunAsync()).ShouldHaveSingleItem().ProposalId.ShouldBe(Newer);
    }

    /// <summary>Design 8.33.2: a proposal to a rejected bill is not described, unless a moderator reopened the bill after that rejection.</summary>
    [Fact]
    public async Task Proposals_to_a_rejected_bill_wait_until_the_rejection_is_undone()
    {
        await Database.ExecuteAsync(
            """
            UPDATE parliament.bill SET e_seimas_url = 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000aaaa11f1aaaa000000009800' WHERE number = @b;
            INSERT INTO parliament.bill_outcome (bill_id, outcome, decided_on, attempts) SELECT id, 'rejected', date '2026-12-01', 0 FROM parliament.bill WHERE number = @b;
            """, ("b", Bill));
        (await RunAsync()).ShouldBeEmpty();

        _reopened.Bills[Bill] = VilniusTime.StartOf(new DateOnly(2026, 12, 1));
        (await RunAsync()).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Without_e_seimas_or_a_provider_nothing_is_read()
    {
        (await RunAsync(eSeimas: null)).ShouldBeEmpty();
        (await RunAsync(configured: false)).ShouldBeEmpty();
        _documents.Asked.ShouldBe(0);
    }

    private async Task<IReadOnlyList<ProposalDescriptionOutcome>> RunAsync(string? eSeimas = "https://e-seimas.lrs.lt/", bool configured = true)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seimas:BaseAddress"] = "http://seimas-standin.test/sip/",
            ["ESeimas:BaseAddress"] = eSeimas,
            ["ESeimas:TimeoutSeconds"] = "2",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Critical));
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(Database.WorkerConnectionString).Build());
        services.AddAuditModule();
        services.AddParliamentModule();
        services.AddParliamentImport(configuration);
        _assistant.IsConfigured = configured;
        services.RemoveAll<IAiAssistant>();
        services.AddSingleton<IAiAssistant>(_assistant);
        services.AddSingleton<IHandledRejections>(_reopened);
        services.AddHttpClient(Lt2.Parliament.Import.Agenda.AgendaDocumentReader.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => _documents)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IProposalDescriptionRun>().RunAsync(CancellationToken.None);
    }

    /// <summary>The rejections a moderator reopened the bill's record after (Appeals keeps them).</summary>
    private sealed class Reopened : IHandledRejections
    {
        public Dictionary<string, DateTimeOffset> Bills { get; } = [];

        public Task<IReadOnlyDictionary<string, DateTimeOffset>> ReopenedAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, DateTimeOffset>>(Bills);
    }

    /// <summary>The AI provider: one answer for every proposal.</summary>
    private sealed class Assistant : IAiAssistant
    {
        public List<ProposalSource> Asked { get; } = [];

        public bool IsConfigured { get; set; } = true;

        public string Answer { get; set; } = ProposalDescriptionRunTests.Answer;

        public Func<Task>? Before { get; set; }

        public Task<Result<string>> DraftDescriptionAsync(DraftSource request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Not asked here");

        public async Task<Result<string>> DescribeProposalAsync(ProposalSource request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            if (Before is not null)
            {
                await Before();
            }

            return Answer;
        }
    }

    /// <summary>e-seimas's text of the proposals.</summary>
    private sealed class Documents : HttpMessageHandler
    {
        public string? Fail { get; set; }

        public int Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            var address = request.RequestUri!.ToString();
            address.ShouldStartWith("https://e-seimas.lrs.lt/rs/legalact/TAK/00000000aaaa11f1aaaa00000000980");
            return Task.FromResult(Fail is not null && address.Contains(Fail, StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html><body><p>PASIŪLYMAS</p><table><tr><td>2 str.</td><td>Tarifas – <s>32</s> <b>15</b> proc.</td></tr></table></body></html>", Encoding.UTF8, "text/html"),
                });
        }
    }
}
