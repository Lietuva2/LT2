using System.Net;
using System.Text;
using Lt2.Api.Contracts.Parliament;
using Lt2.Api.Contracts;
using Lt2.Audit;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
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
    private readonly Marks _marks = new();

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

    /// <summary>Owner, 2026-12-25: with too few asks left for all, a marked bill's proposal goes before a newer one on another bill.</summary>
    [Fact]
    public async Task A_proposal_on_a_bill_marked_as_of_broad_interest_goes_before_a_newer_one_on_another_bill()
    {
        const string marked = "XVP-9882";
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @marked, 'Daugeliui aktuali pataisa');
            UPDATE parliament.bill_proposal SET bill_id = (SELECT id FROM parliament.bill WHERE number = @marked), revision = @marked WHERE id = @older;
            """,
            ("marked", marked), ("older", Older));
        _marks.Bills.Add(marked);
        var admin = (await AdministratorAsync()).Browser;
        await using var _s = await admin.WithSettingAsync("Ai:ProposalsPerDay", 1);

        (await RunAsync()).ShouldHaveSingleItem().ProposalId.ShouldBe(Older);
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
            "INSERT INTO parliament.proposal_attempt (proposal_id, tried_at, outcome, asked_provider, next_at) VALUES (@id, now(), 'moderator', false, NULL) ON CONFLICT (proposal_id) DO UPDATE SET outcome = 'moderator', next_at = NULL, moderator_changes = 1", ("id", Older));
        (await RunAsync()).ShouldBeEmpty();
        (await StoredAsync(Older)).ShouldBeNull();
        (await AttemptAsync(Older)).ShouldBe("moderator true -", "theirs stays, and the ask is counted");

        _assistant.Before = null;
        await Database.ExecuteAsync("DELETE FROM parliament.proposal_description WHERE proposal_id = @id; UPDATE parliament.proposal_attempt SET outcome = 'failed', next_at = now() WHERE proposal_id = @id", ("id", Newer));
        await using (await admin.WithSettingAsync("Ai:ProposalsPerDay", 2))
        {
            (await RunAsync()).ShouldBeEmpty("two were asked about today, the moderated one too");
        }

        (await RunAsync()).ShouldBeEmpty("asked about today already");
        await Database.ExecuteAsync("UPDATE parliament.proposal_attempt SET tried_at = now() - interval '1 day' WHERE proposal_id = @id", ("id", Newer));
        (await RunAsync()).ShouldHaveSingleItem().ProposalId.ShouldBe(Newer);
    }

    /// <summary>
    /// Design 8.33.3 (owner, 2026-12-23): "Parengti su DI" over HTTP. A moderator has one proposal described at once, whether or
    /// not the Seimas still considers it; it counts towards the day with the worker's own, and is audited without the text.
    /// </summary>
    [Fact]
    public async Task A_moderator_has_a_proposal_described_now_even_a_decided_one_within_the_days_number()
    {
        await using var host = new WebHost(Database, _documents, _assistant);
        using var moderator = await StaffMembers.ActiveAsync(host, Database, "moderator");
        using var administrator = await StaffMembers.ActiveAsync(host, Database, "administrator");
        Task<HttpResponseMessage> AskAsync(Guid id) => moderator.Browser.SendAsync(HttpMethod.Post, ParliamentRoutes.ProposalAiDescriptionOf(id));
        await Database.ExecuteAsync(
            "INSERT INTO parliament.bill_outcome (bill_id, outcome, decided_on, attempts) SELECT id, 'adopted', date '2026-12-01', 0 FROM parliament.bill WHERE number = @b", ("b", Bill));
        (await RunAsync()).ShouldBeEmpty("the run leaves decided ones alone");

        await using (await administrator.Browser.WithSettingAsync("Ai:ProposalsPerDay", 1))
        {
            (await AskAsync(Older)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await (await AskAsync(Newer)).ShouldBeProblemAsync(HttpStatusCode.TooManyRequests, "proposal-ai.limit");
        }

        (await StoredAsync(Older)).ShouldBe("ai: Mažesnis tarifas parduodant šeimos verslą | Būtų taikomas 15 %, o ne 32 % tarifas.");
        (await AttemptAsync(Older)).ShouldBe("saved true -");
        (await Database.ScalarAsync<string>("SELECT string_agg(action || ' ' || details::text, ';') FROM audit.event WHERE target = @t", ("t", "proposal:" + Older)))
            .ShouldBe($"moderation.proposal.ai {{\"bill\": \"{Bill}\"}}");
        await (await AskAsync(Older)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal-ai.described");
        await (await AskAsync(Guid.NewGuid())).ShouldBeProblemAsync(HttpStatusCode.NotFound, "proposal.not-found");
        _assistant.Asked.Count.ShouldBe(1);

        // One e-seimas does not give costs nothing of the day and may be asked for again at once; an unusable answer may not.
        _documents.Fail = "00000000aaaa11f1aaaa000000009801";
        await (await AskAsync(Newer)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal-ai.not-fetched");
        (await AttemptAsync(Newer)).ShouldBe("not-fetched false 0");
        (_documents.Fail, _assistant.Answer) = (null, "Iš pateikto teksto neaišku, ką pasiūlymas keistų.");
        await (await AskAsync(Newer)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal-ai.not-enough");
        await (await AskAsync(Newer)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal-ai.asked-today");
        _assistant.Asked.Count.ShouldBe(2);
    }

    /// <summary>A moderator who removed a description may have the AI write another; when it cannot, the removal stands.</summary>
    [Fact]
    public async Task A_moderator_may_have_the_AI_describe_one_whose_description_was_removed()
    {
        await using var host = new WebHost(Database, _documents, _assistant);
        using var moderator = await StaffMembers.ActiveAsync(host, Database, "moderator");
        Task<HttpResponseMessage> AskAsync() => moderator.Browser.SendAsync(HttpMethod.Post, ParliamentRoutes.ProposalAiDescriptionOf(Newer));
        await Database.ExecuteAsync("INSERT INTO parliament.proposal_attempt (proposal_id, tried_at, outcome, asked_provider, next_at) VALUES (@id, now(), 'moderator', false, NULL)", ("id", Newer));

        _assistant.Answer = "Be formos";
        await (await AskAsync()).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal-ai.failed");
        (await AttemptAsync(Newer)).ShouldBe("moderator true -", "the run still leaves it alone");

        await Database.ExecuteAsync("UPDATE parliament.proposal_attempt SET tried_at = now() - interval '2 days' WHERE proposal_id = @id", ("id", Newer));
        _assistant.Answer = Answer;
        (await AskAsync()).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await StoredAsync(Newer)).ShouldNotBeNull();
        (await AttemptAsync(Newer)).ShouldBe("saved true -");
    }

    /// <summary>What another moderator did while the AI was asked is newer than its answer, also when it ends as it began.</summary>
    [Fact]
    public async Task An_answer_asked_for_before_a_moderators_change_is_not_stored()
    {
        await using var host = new WebHost(Database, _documents, _assistant);
        using var moderator = await StaffMembers.ActiveAsync(host, Database, "moderator");
        using var other = await StaffMembers.ActiveAsync(host, Database, "moderator");
        Task<HttpResponseMessage> AskAsync() => moderator.Browser.SendAsync(HttpMethod.Post, ParliamentRoutes.ProposalAiDescriptionOf(Newer));
        async Task WriteAndRemoveAsync()
        {
            (await other.Browser.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalDescriptionOf(Newer), new ProposalDescriptionRequest { Title = "Pataisytas", Text = "Pataisytas tekstas." }))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await other.Browser.SendAsync(HttpMethod.Delete, ParliamentRoutes.ProposalDescriptionOf(Newer))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        await WriteAndRemoveAsync();
        _assistant.Before = WriteAndRemoveAsync;
        await (await AskAsync()).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal-ai.described");
        (await StoredAsync(Newer)).ShouldBeNull();
        (await AttemptAsync(Newer)).ShouldBe("moderator true -", "the ask is counted");

        // The same before the provider was asked: it is not, and nothing of the day is used.
        await Database.ExecuteAsync("UPDATE parliament.proposal_attempt SET tried_at = now() - interval '2 days' WHERE proposal_id = @id", ("id", Newer));
        _assistant.Before = null;
        _documents.Before = _ => WriteAndRemoveAsync();
        await (await AskAsync()).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal-ai.described");
        (await AttemptAsync(Newer)).ShouldBe("moderator false -");
        _assistant.Asked.Count.ShouldBe(1);

        _documents.Before = null;
        (await AskAsync()).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await StoredAsync(Newer)).ShouldNotBeNull();
    }

    private static readonly DateTimeOffset BeforeMidnight = VilniusTime.StartOf(new DateOnly(2026, 12, 10)).AddMinutes(-1);

    /// <summary>A place taken before midnight holds for an ask made after it only when the new day has one left.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_ask_made_after_midnight_counts_towards_the_new_day(bool newDaysIsTaken)
    {
        var admin = (await AdministratorAsync()).Browser;
        await using var _s = await admin.WithSettingAsync("Ai:ProposalsPerDay", 1);
        var clock = new Clock { Now = BeforeMidnight };
        _documents.Before = async address =>
        {
            if (address.Contains("9801", StringComparison.Ordinal))
            {
                clock.Now = BeforeMidnight.AddMinutes(2);
                if (newDaysIsTaken)
                {
                    (await RunAsync(clock: clock)).ShouldHaveSingleItem().ProposalId.ShouldBe(Older);
                }
            }
        };

        (await RunAsync(clock: clock)).Select(o => o.ProposalId).ShouldBe(newDaysIsTaken ? [] : [Newer]);
        _assistant.Asked.Count.ShouldBe(1, "one ask on the new day");
        (await AttemptAsync(Newer)).ShouldBe(newDaysIsTaken ? "failed false 0" : "saved true -");
        _documents.Before = null;
        (await RunAsync(clock: clock)).ShouldBeEmpty("the new day's one is used");

        clock.Now = clock.Now.AddDays(1);
        (await RunAsync(clock: clock)).ShouldHaveSingleItem().ProposalId.ShouldBe(newDaysIsTaken ? Newer : Older);
    }

    [Fact]
    public async Task An_ask_made_before_midnight_and_answered_after_it_counts_towards_its_own_day()
    {
        var admin = (await AdministratorAsync()).Browser;
        await using var _s = await admin.WithSettingAsync("Ai:ProposalsPerDay", 1);
        var clock = new Clock { Now = BeforeMidnight };
        _assistant.Before = () =>
        {
            clock.Now = BeforeMidnight.AddMinutes(2);
            return Task.CompletedTask;
        };

        (await RunAsync(clock: clock)).ShouldHaveSingleItem().ProposalId.ShouldBe(Newer);
        (await Database.ScalarAsync<bool>("SELECT tried_at = @t FROM parliament.proposal_attempt WHERE proposal_id = @id", ("t", BeforeMidnight), ("id", Newer))).ShouldBeTrue();
        (await RunAsync(clock: clock)).ShouldHaveSingleItem().ProposalId.ShouldBe(Older, "the new day's one was free");
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Only_a_moderator_asks_and_without_a_provider_it_is_refused()
    {
        var path = ParliamentRoutes.ProposalAiDescriptionOf(Newer);
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        (await member.SendAsync(HttpMethod.Post, path)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await (await (await ModeratorAsync()).Browser.SendAsync(HttpMethod.Post, path)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal-ai.off");
        (await AttemptAsync(Newer)).ShouldBeNull();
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

    private async Task<IReadOnlyList<ProposalDescriptionOutcome>> RunAsync(string? eSeimas = "https://e-seimas.lrs.lt/", bool configured = true, TimeProvider? clock = null)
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
        services.AddSingleton<IBroadInterestMarks>(_marks);
        services.AddSingleton(clock ?? TimeProvider.System);
        services.AddHttpClient(Lt2.Parliament.Import.Agenda.AgendaDocumentReader.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => _documents)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IProposalDescriptionRun>().RunAsync(CancellationToken.None);
    }

    /// <summary>The web application that reads e-seimas and asks the AI provider, both stand-ins.</summary>
    private sealed class WebHost(DatabaseFixture database, Documents documents, Assistant assistant) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("ESeimas:BaseAddress", "https://e-seimas.lrs.lt/");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAiAssistant>();
                services.AddSingleton<IAiAssistant>(assistant);
                services.AddHttpClient(Lt2.Parliament.Import.Agenda.AgendaDocumentReader.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => documents)
                    .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
            });
        }
    }

    /// <summary>The rejections a moderator reopened the bill's record after (Appeals keeps them).</summary>
    private sealed class Reopened : IHandledRejections
    {
        public Dictionary<string, DateTimeOffset> Bills { get; } = [];

        public Task<IReadOnlyDictionary<string, DateTimeOffset>> ReopenedAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, DateTimeOffset>>(Bills);
    }

    /// <summary>The bills marked "Aktualus" (Appeals keeps the marks).</summary>
    private sealed class Marks : IBroadInterestMarks
    {
        public HashSet<string> Bills { get; } = new(StringComparer.Ordinal);

        public Task<IReadOnlySet<string>> MarkedAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlySet<string>>(Bills);
    }

    /// <summary>The AI provider: one answer for every proposal.</summary>
    private sealed class Assistant : IAiAssistant
    {
        public List<ProposalSource> Asked { get; } = [];

        public bool IsConfigured { get; set; } = true;

        public string Answer { get; set; } = ProposalDescriptionRunTests.Answer;

        public Func<Task>? Before { get; set; }

        public Task<Result<AiAnswer>> DraftDescriptionAsync(DraftSource request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Not asked here");

        public async Task<Result<AiAnswer>> DescribeProposalAsync(ProposalSource request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            if (Before is not null)
            {
                await Before();
            }

            return new AiAnswer(Answer, "fake-model");
        }
    }

    /// <summary>e-seimas's text of the proposals.</summary>
    private sealed class Documents : HttpMessageHandler
    {
        public string? Fail { get; set; }

        public int Asked { get; private set; }

        /// <summary>What happens before a document, named by its address, is given.</summary>
        public Func<string, Task>? Before { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            var address = request.RequestUri!.ToString();
            if (Before is not null)
            {
                await Before(address);
            }

            address.ShouldStartWith("https://e-seimas.lrs.lt/rs/legalact/TAK/00000000aaaa11f1aaaa00000000980");
            return Fail is not null && address.Contains(Fail, StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html><body><p>PASIŪLYMAS</p><table><tr><td>2 str.</td><td>Tarifas – <s>32</s> <b>15</b> proc.</td></tr></table></body></html>", Encoding.UTF8, "text/html"),
                };
        }
    }
}
