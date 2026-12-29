using System.Net;
using Lt2.Audit;
using Lt2.Identity;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 9.4: <c>/health/email</c>, which an outside monitor asks, answers 503 with the words for what has stopped and nothing
/// else. The outbox is shared by the run: what other tests left in it is moved out of the way for the length of a test.
/// </summary>
public sealed class EmailAlertTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Mine = "recipient LIKE '%@alerts.pavyzdys.test'";

    private Guid[] _due = [];
    private Guid[] _waiting = [];
    private Guid[] _failed = [];

    public async ValueTask InitializeAsync()
    {
        // A code whose sending another test made fail waits for its next try: it is not due, and it has waited all the while.
        _waiting = await MoveAsync("waiting_since = waiting_since + interval '30 days'", "failed_at IS NULL AND waiting_since IS NOT NULL");
        _due = await MoveAsync("due_at = due_at + interval '30 days'", "failed_at IS NULL AND due_at <= now()");
        _failed = await MoveAsync("failed_at = failed_at - interval '30 days'", "failed_at IS NOT NULL");
        await Database.ExecuteAsync("DELETE FROM notify.stream_send");
        await PulseAsync("now()");
    }

    public async ValueTask DisposeAsync()
    {
        await Database.ExecuteAsync($"DELETE FROM notify.outbox WHERE {Mine}");
        await Database.ExecuteAsync("DELETE FROM notify.stream_send");
        await Database.ExecuteAsync("DELETE FROM notify.pulse");
        await Database.ExecuteAsync("UPDATE notify.outbox SET waiting_since = waiting_since - interval '30 days' WHERE id = ANY(@ids)", ("ids", _waiting));
        await Database.ExecuteAsync("UPDATE notify.outbox SET due_at = due_at - interval '30 days' WHERE id = ANY(@ids)", ("ids", _due));
        await Database.ExecuteAsync("UPDATE notify.outbox SET failed_at = failed_at + interval '30 days' WHERE id = ANY(@ids)", ("ids", _failed));
    }

    [Fact]
    public async Task Emails_going_answer_ok_to_anyone_and_no_copy_is_kept()
    {
        await WaitingAsync("email.sign-in-code", minutes: 1);
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync("/health/email");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("ok");
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/plain");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task A_waiting_code_answers_503_with_its_word_alone_also_to_head_while_the_site_stays_ready()
    {
        await WaitingAsync("email.sign-in-code", minutes: 4);
        await ShouldAnswerAsync("codes");

        using var browser = NewBrowser();
        using var head = await browser.Client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/health/email"));
        head.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await browser.Client.GetAsync("/health/ready")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Notices_that_stand_still_are_an_alert_until_one_goes()
    {
        await WaitingAsync("email.follow-planned", minutes: 45);
        await WaitingAsync("email.mp-digest", minutes: 10);
        await ShouldAnswerAsync("notices");

        await Database.ExecuteAsync("INSERT INTO notify.stream_send (id, stream, sent_at) VALUES (gen_random_uuid(), 'notices', now())");
        await ShouldAnswerAsync(null);
    }

    [Fact]
    public async Task Notices_held_by_their_daily_ceiling_are_no_alert()
    {
        await WaitingAsync("email.follow-planned", minutes: 45);
        await Database.ExecuteAsync("INSERT INTO notify.stream_send (id, stream, sent_at) VALUES (gen_random_uuid(), 'notices', now() - interval '2 hours')");
        await ShouldAnswerAsync("notices");

        var administrator = await AdministratorAsync();
        await using (await administrator.Browser.WithSettingAsync("Email:CeilingNoticesPerDay", 1))
        {
            await ShouldAnswerAsync(null);
        }
    }

    [Fact]
    public async Task An_email_written_after_its_due_time_waits_from_when_it_was_written()
    {
        await WaitingAsync("email.sign-in-code", minutes: 60, writtenMinutes: 1);
        await ShouldAnswerAsync(null);
    }

    [Fact]
    public async Task Five_emails_given_up_in_a_day_are_an_alert_until_they_are_due_again()
    {
        for (var i = 0; i < 5; i++)
        {
            await WaitingAsync("email.follow-planned", minutes: 60);
        }

        await Database.ExecuteAsync($"UPDATE notify.outbox SET failed_at = now() - interval '1 hour' WHERE {Mine}");
        await ShouldAnswerAsync("failed");

        await Database.ExecuteAsync($"UPDATE notify.outbox SET failed_at = NULL, due_at = now() WHERE {Mine}");
        await ShouldAnswerAsync(null);
    }

    /// <summary>Design 9.4: codes stopped is still so when the waiting ones ran out and were given up, until one goes.</summary>
    [Fact]
    public async Task Codes_that_ran_out_unsent_keep_the_alert_until_a_code_goes()
    {
        await WaitingAsync("email.sign-in-code", minutes: 20);
        await Database.ExecuteAsync($"UPDATE notify.outbox SET useful_until = now() - interval '10 minutes', failed_at = now() - interval '9 minutes', last_error = 'Expired' WHERE {Mine}");
        await ShouldAnswerAsync("codes");

        await Database.ExecuteAsync("INSERT INTO notify.stream_send (id, stream, sent_at) VALUES (gen_random_uuid(), 'codes', now())");
        await ShouldAnswerAsync(null);
    }

    /// <summary>Design 9.4: each retry puts the code's next try off, and it has waited all the while; one due later has not.</summary>
    [Fact]
    public async Task A_code_between_two_tries_counts_from_when_it_was_first_due()
    {
        await WaitingAsync("email.sign-in-code", minutes: 4);
        await Database.ExecuteAsync($"UPDATE notify.outbox SET due_at = now() + interval '4 minutes' WHERE {Mine}");
        await ShouldAnswerAsync(null);
        await Database.ExecuteAsync($"UPDATE notify.outbox SET attempts = 2, waiting_since = now() - interval '2 minutes' WHERE {Mine}");
        await ShouldAnswerAsync(null);
        await Database.ExecuteAsync($"UPDATE notify.outbox SET waiting_since = now() - interval '4 minutes' WHERE {Mine}");
        await ShouldAnswerAsync("codes");
        await Database.ExecuteAsync($"UPDATE notify.outbox SET kind = 'email.follow-planned', waiting_since = now() - interval '45 minutes' WHERE {Mine}");
        await ShouldAnswerAsync(null);
    }

    /// <summary>Design 9.4: whoever asks for a code again, because none came, does not end the alert; the row kept for it says nothing of them.</summary>
    [Fact]
    public async Task A_code_asked_for_again_keeps_the_alert_until_one_goes()
    {
        async Task AskAsync()
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            await using var connection = await scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
            await outbox.WithdrawAsync("test:alerts", transaction);
            await outbox.EnqueueAsync(OutboxMessage.Create(MessageKinds.SignInCodeEmail, new SignInCodeEmail("grazina@alerts.pavyzdys.test", "123456", 10)) with { ReplaceKey = "test:alerts" }, transaction);
            await transaction.CommitAsync();
        }

        try
        {
            await AskAsync();
            await Database.ExecuteAsync($"UPDATE notify.outbox SET created_at = now() - interval '4 minutes', due_at = now() - interval '4 minutes' WHERE {Mine}");
            await ShouldAnswerAsync("codes");
            await AskAsync();
            await AskAsync();
            await ShouldAnswerAsync("codes");
            (await Database.ScalarAsync<long>($"SELECT count(*) FROM notify.outbox WHERE {Mine}")).ShouldBe(1, "one code waits");
            (await Database.ScalarAsync<bool>("SELECT bool_and(payload = '{}' AND recipient IS NULL AND replace_key IS NULL AND useful_until <= now()) FROM notify.outbox WHERE last_error = 'Replaced'")).ShouldBeTrue();

            await Database.ExecuteAsync("INSERT INTO notify.stream_send (id, stream, sent_at) VALUES (gen_random_uuid(), 'codes', now())");
            await ShouldAnswerAsync(null);
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE last_error = 'Replaced'");
        }
    }

    [Fact]
    public async Task A_silent_worker_is_an_alert_until_a_worker_looks_for_due_emails_again()
    {
        await PulseAsync("now() - interval '6 minutes'");
        await ShouldAnswerAsync("worker");

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Security:MailHashKey"] = "test-mail-hash-key" }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => NpgsqlDataSource.Create(Database.WorkerConnectionString));
        services.AddNotificationsModule(configuration);
        services.AddNotificationsDispatcher(configuration);
        services.AddAuditModule();
        services.AddIdentityDirectory();
        await using var worker = services.BuildServiceProvider();
        (await worker.GetRequiredService<INotificationsDispatcher>().DispatchDueAsync(CancellationToken.None)).ShouldBe(0, "nothing is due");

        await ShouldAnswerAsync(null);
    }

    /// <summary>Design 9.4: the address is open to anyone, so however often it is asked the outbox is read once in a few seconds.</summary>
    [Fact]
    public async Task An_answer_is_kept_a_few_seconds_a_failed_read_included()
    {
        var clock = new Clock();
        var outbox = new Outbox();
        using var check = new Lt2.Web.Services.EmailHealthCheck(outbox, new ConfigurationBuilder().Build(), clock);
        async Task<string> AnswerAsync()
        {
            var result = await check.CheckHealthAsync(new(), TestContext.Current.CancellationToken);
            return result.Exception is null ? result.Description! : "unknown";
        }

        (await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => AnswerAsync()))).ShouldAllBe(a => a == "ok");
        outbox.Stopped = ["codes"];
        clock.Now += TimeSpan.FromSeconds(9);
        (await AnswerAsync()).ShouldBe("ok");
        outbox.Reads.ShouldBe(1);
        clock.Now += TimeSpan.FromSeconds(1);
        (await AnswerAsync()).ShouldBe("codes");

        outbox.Stopped = null;
        clock.Now += TimeSpan.FromSeconds(10);
        (await AnswerAsync()).ShouldBe("unknown");
        (await AnswerAsync()).ShouldBe("unknown");
        outbox.Reads.ShouldBe(3);
    }

    private sealed class Outbox : Lt2.Notifications.IOutboxHealth
    {
        public string[]? Stopped { get; set; } = [];

        public int Reads { get; private set; }

        public async Task<IReadOnlyList<string>> StoppedAsync(CancellationToken cancellationToken)
        {
            Reads++;
            await Task.Yield();
            return Stopped ?? throw new NpgsqlException("The database did not answer.");
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => Now;

        public override long GetTimestamp() => Now.UtcTicks;
    }

    /// <summary>The answer's status and whole body: <paramref name="words"/>, or "ok" when null.</summary>
    private async Task ShouldAnswerAsync(string? words)
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync("/health/email");
        (await response.Content.ReadAsStringAsync()).ShouldBe(words ?? "ok");
        response.StatusCode.ShouldBe(words is null ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable);
    }

    private Task WaitingAsync(string kind, int minutes, int? writtenMinutes = null) =>
        Database.ExecuteAsync(
            """
            INSERT INTO notify.outbox (id, kind, payload, recipient, created_at, due_at, attempts)
            VALUES (gen_random_uuid(), @kind, '{"to":"grazina@alerts.pavyzdys.test"}', 'grazina@alerts.pavyzdys.test',
                    now() - make_interval(mins => @written), now() - make_interval(mins => @minutes), 0)
            """,
            ("kind", kind), ("minutes", minutes), ("written", writtenMinutes ?? minutes));

    private Task PulseAsync(string at) =>
        Database.ExecuteAsync(
            $"INSERT INTO notify.pulse (name, good_at, failures) VALUES ('outbox', {at}, 0) ON CONFLICT (name) DO UPDATE SET good_at = excluded.good_at");

    private async Task<Guid[]> MoveAsync(string change, string which) =>
        await Database.ScalarAsync<Guid[]>(
            $"WITH moved AS (UPDATE notify.outbox SET {change} WHERE {which} RETURNING id) SELECT coalesce(array_agg(id), ARRAY[]::uuid[]) FROM moved") ?? [];
}
