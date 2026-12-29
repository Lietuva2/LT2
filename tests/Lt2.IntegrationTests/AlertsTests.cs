using System.Net;
using Lt2.Api.Contracts.Alerts;
using Lt2.Audit;
using Lt2.Identity;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>Design 9.4: the site's own alerts, who gets which, and the emails the worker writes about them.</summary>
public sealed class AlertsTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    public ValueTask InitializeAsync() => CleanAsync();

    public ValueTask DisposeAsync() => CleanAsync();

    [Fact]
    public async Task Moderators_and_administrators_each_choose_their_own_alerts_and_the_audit_names_no_address()
    {
        var (moderator, administrator) = await StaffAsync();
        var start = await PageAsync(moderator);
        start.Mine.ShouldBeEmpty("nobody gets an alert they did not choose");
        start.Alerts.Select(a => a.Kind).ShouldBe(["emails-stopped", "bounces", "import-late", "agenda-failing", "backup-missed", "certificate", "registrations"]);
        start.Alerts.ShouldAllBe(a => a.State == "unknown" && a.CheckedAt == null && !a.Received);

        await ChooseAsync(moderator, "registrations", "bounces");
        await ChooseAsync(administrator, "import-late");
        (await PageAsync(moderator)).Mine.ShouldBe(["bounces", "registrations"]);
        var page = await PageAsync(administrator);
        page.Mine.ShouldBe(["import-late"], "another's choice is not theirs");
        page.Alerts.Where(a => a.Received).Select(a => a.Kind).ShouldBe(["bounces", "import-late", "registrations"]);

        var before = await AuditedAsync();
        await ChooseAsync(moderator, "bounces", "registrations");
        (await AuditedAsync()).ShouldBe(before, "the same choice is no change");
        await ChooseAsync(moderator);
        (await AuditedAsync()).ShouldBe(before + 1);
        (await PageAsync(moderator)).Mine.ShouldBeEmpty();
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.alert_receiver")).ShouldBe(1);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'alerts.%' AND (details::text LIKE '%@%' OR target LIKE '%@%')")).ShouldBe(0);
    }

    [Fact]
    public async Task Only_staff_see_the_alerts_or_choose_them()
    {
        await StatusAsync((await ModeratorAsync()).Browser, HttpMethod.Put, AlertRoutes.Alerts, new ChooseAlertsRequest { Kinds = ["kitas"] }, HttpStatusCode.BadRequest);

        using var visitor = NewBrowser();
        (await visitor.Client.GetAsync(AlertRoutes.Alerts)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using var member = NewBrowser();
        await member.RegisterAndSignInAsync();
        (await member.Client.GetAsync(AlertRoutes.Alerts)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await StatusAsync(member, HttpMethod.Put, AlertRoutes.Alerts, new ChooseAlertsRequest { Kinds = ["bounces"] }, HttpStatusCode.Forbidden);
        await StatusAsync(member, HttpMethod.Post, AlertRoutes.Test, new { }, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_page_is_served_with_ones_own_choice_and_linked_from_moderation_and_the_settings()
    {
        var (moderator, administrator) = await StaffAsync();
        await ChooseAsync(moderator, "bounces");

        var html = await moderator.Browser.Client.GetStringAsync(AlertRoutes.Page);
        html.ShouldMatch("id=\"alert-choice-bounces\"[^>]* checked");
        html.ShouldNotMatch("id=\"alert-choice-certificate\"[^>]* checked");
        html.ShouldContain("id=\"alert-nobody-certificate\"");
        html.ShouldNotContain("id=\"alert-nobody-bounces\"");
        (await administrator.Browser.Client.GetStringAsync(AlertRoutes.Page)).ShouldNotMatch("id=\"alert-choice-bounces\"[^>]* checked");
        (await moderator.Browser.Client.GetStringAsync("/moderavimas")).ShouldContain("href=\"" + AlertRoutes.Page + "\"");
        (await administrator.Browser.Client.GetStringAsync("/administravimas/nustatymai")).ShouldContain("href=\"" + AlertRoutes.Page + "\"");
    }

    [Fact]
    public async Task A_test_email_goes_to_oneself_once_however_often_it_is_asked_while_it_waits()
    {
        var moderator = await ModeratorAsync();
        await StatusAsync(moderator.Browser, HttpMethod.Post, AlertRoutes.Test, new { });
        await StatusAsync(moderator.Browser, HttpMethod.Post, AlertRoutes.Test, new { });

        (await EmailsAsync()).ShouldBe([$"email.alert-test|{moderator.Email}||"]);
    }

    [Fact]
    public async Task An_alert_goes_to_those_who_chose_it_and_its_end_takes_the_place_of_what_still_waits()
    {
        var (moderator, administrator) = await StaffAsync();
        await ChooseAsync(moderator, "import-late", "bounces");
        await ChooseAsync(administrator, "bounces");

        var late = new Source("import-late") { Reading = new AlertReading("import-late", "raised", "2026-12-27 03:45") };
        var broken = new Source("certificate");
        var clock = new Clock();
        await using var worker = Worker(clock, services => services.RemoveAll<IAlertSource>().AddSingleton<IAlertSource>(late).AddSingleton<IAlertSource>(broken));

        (await CheckAsync(worker)).ShouldBe(1);
        (await EmailsAsync()).ShouldBe([$"email.alert|{moderator.Email}|import-late|raised"]);
        clock.Now += TimeSpan.FromMinutes(5);
        (await CheckAsync(worker)).ShouldBe(0);

        var page = await PageAsync(administrator);
        var alert = page.Alerts.Single(a => a.Kind == "import-late");
        alert.State.ShouldBe("raised");
        alert.Detail.ShouldBe("Seimo duomenys paskutinį kartą sėkmingai importuoti 2026-12-27 03:45.");
        page.Alerts.Single(a => a.Kind == "certificate").State.ShouldBe("unknown", "a source that fails hides no other");

        late.Reading = new AlertReading("import-late", "clear");
        (await CheckAsync(worker)).ShouldBe(0);
        clock.Now += TimeSpan.FromMinutes(30);
        (await CheckAsync(worker)).ShouldBe(1);
        (await EmailsAsync()).ShouldBe([$"email.alert|{moderator.Email}|import-late|over"], "the first had not gone yet");

        await ChooseAsync(moderator, "bounces");
        (await EmailsAsync()).ShouldBeEmpty("an alert no longer chosen is not sent");
    }

    [Fact]
    public async Task A_choice_of_someone_who_is_no_longer_staff_sends_nothing()
    {
        using var member = NewBrowser();
        var email = await member.RegisterAndSignInAsync();
        await Database.ExecuteAsync(
            "INSERT INTO notify.alert_receiver (user_id, kinds, changed_at) SELECT id, '{import-late}', now() FROM identity.\"user\" WHERE email = @email", ("email", email));
        var late = new Source("import-late") { Reading = new AlertReading("import-late", "raised", "2026-12-27 03:45") };
        await using var worker = Worker(new Clock(), services => services.RemoveAll<IAlertSource>().AddSingleton<IAlertSource>(late));

        (await CheckAsync(worker)).ShouldBe(0);
        (await PageAsync(await ModeratorAsync())).Alerts.Single(a => a.Kind == "import-late").Received.ShouldBeFalse();

        using (var export = System.Text.Json.JsonDocument.Parse(await member.Client.GetStringAsync(Lt2.Api.Contracts.ApiRoutes.Me.Export)))
        {
            export.RootElement.GetProperty("follows").GetProperty("alerts").GetProperty("kinds")[0].GetString().ShouldBe("import-late");
        }

        await member.DeleteAccountAsync();
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.alert_receiver")).ShouldBe(0, "it goes with the account");
    }

    /// <summary>Design 9.4: the emails about the site's own work go only to who is staff when they are sent, not only when they were written.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_staff_email_still_waiting_when_the_role_ends_is_not_sent_and_a_demonstration_goes_only_where_mail_is_caught(bool caught)
    {
        const string demo = "alert-test@pavyzdys.test";
        var stays = await ModeratorAsync();
        using var leaves = await StaffMembers.ActiveAsync(Factory, Database, "moderator");
        await ChooseAsync(stays, "import-late");
        await ChooseAsync(leaves, "import-late");
        await StatusAsync(leaves.Browser, HttpMethod.Post, AlertRoutes.Test, new { });
        var parked = await Database.ScalarAsync<Guid[]>(
            "WITH moved AS (UPDATE notify.outbox SET due_at = due_at + interval '30 days' WHERE failed_at IS NULL AND kind NOT LIKE 'email.alert%' RETURNING id) SELECT coalesce(array_agg(id), ARRAY[]::uuid[]) FROM moved") ?? [];
        try
        {
            var late = new Source("import-late") { Reading = new AlertReading("import-late", "raised", "2026-12-27 03:45") };
            var sent = new Mail();
            await using var worker = Worker(new Clock(), services => services.RemoveAll<IAlertSource>().AddSingleton<IAlertSource>(late).AddSingleton<IEmailTransport>(sent), caught);
            (await CheckAsync(worker)).ShouldBe(2);
            await Database.ExecuteAsync(
                """
                INSERT INTO notify.outbox (id, kind, payload, recipient, created_at, due_at, attempts)
                VALUES (gen_random_uuid(), 'email.alert-test', jsonb_build_object('to', @to::text, 'kinds', '[]'::jsonb), @to, now(), now() - interval '1 minute', 0)
                """,
                ("to", demo));
            await Database.ExecuteAsync("UPDATE identity.profile SET staff_passkey_id = NULL WHERE user_id = @u", ("u", await Database.UserIdAsync(leaves.Email)));

            await worker.GetRequiredService<INotificationsDispatcher>().DispatchDueAsync(TestContext.Current.CancellationToken);
            if (caught)
            {
                sent.To.ShouldContain(demo, "the tests' own accounts are under that domain too");
            }
            else
            {
                sent.To.ShouldBe([stays.Email]);
            }

            (await EmailsAsync()).ShouldBeEmpty("those not sent are not kept");
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE notify.outbox SET due_at = due_at - interval '30 days' WHERE id = ANY(@ids)", ("ids", parked));
        }
    }

    /// <summary>
    /// Design 6.8: the role is asked for a moment after the address was read. An address changed in between is no longer staff's, but
    /// the email has moved with it: it goes, once, to the new one.
    /// </summary>
    [Fact]
    public async Task A_staff_email_whose_address_changes_while_the_role_is_asked_goes_to_the_new_one()
    {
        var moderator = await ModeratorAsync();
        var user = await Database.UserIdAsync(moderator.Email);
        var next = TestData.Email();
        await StatusAsync(moderator.Browser, HttpMethod.Post, AlertRoutes.Test, new { });
        var parked = await Database.ScalarAsync<Guid[]>(
            "WITH moved AS (UPDATE notify.outbox SET due_at = due_at + interval '30 days' WHERE failed_at IS NULL AND kind NOT LIKE 'email.alert%' RETURNING id) SELECT coalesce(array_agg(id), ARRAY[]::uuid[]) FROM moved") ?? [];
        try
        {
            var sent = new Mail();
            var changed = false;
            await using var worker = Worker(new Clock(), services =>
            {
                var real = services.Last(s => s.ServiceType == typeof(IStaffAddresses));
                services.AddScoped<IStaffAddresses>(s => new ChangedBefore(
                    (IStaffAddresses)(real.ImplementationFactory?.Invoke(s) ?? ActivatorUtilities.CreateInstance(s, real.ImplementationType!)),
                    async () =>
                    {
                        if (!changed)
                        {
                            changed = true;
                            await MoveAsync(user, moderator.Email, next);
                        }
                    }));
                services.AddSingleton<IEmailTransport>(sent);
            });

            await worker.GetRequiredService<INotificationsDispatcher>().DispatchDueAsync(TestContext.Current.CancellationToken);
            sent.To.ShouldBe([next]);
            (await EmailsAsync()).ShouldBeEmpty();
        }
        finally
        {
            await MoveAsync(user, next, moderator.Email);
            await Database.ExecuteAsync("UPDATE notify.outbox SET due_at = due_at - interval '30 days' WHERE id = ANY(@ids)", ("ids", parked));
        }
    }

    /// <summary>The account's address and what waits for it, moved in one transaction as a change does.</summary>
    private async Task MoveAsync(Guid user, string from, string to)
    {
        await using var connection = new NpgsqlConnection(Database.AdminConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var change = new NpgsqlCommand("UPDATE identity.\"user\" SET email = @to WHERE id = @u", connection, transaction))
        {
            change.Parameters.AddWithValue("to", to);
            change.Parameters.AddWithValue("u", user);
            await change.ExecuteNonQueryAsync();
        }

        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IOutbox>().MoveNoticesAsync(from, to, transaction);
        await transaction.CommitAsync();
    }

    private sealed class ChangedBefore(IStaffAddresses real, Func<Task> change) : IStaffAddresses
    {
        public async Task<IReadOnlyDictionary<Guid, string>> AddressesByAccountAsync(CancellationToken cancellationToken)
        {
            await change();
            return await real.AddressesByAccountAsync(cancellationToken);
        }
    }

    private sealed class Mail : IEmailTransport
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> To { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            To.Enqueue(message.To);
            return Task.CompletedTask;
        }
    }

    /// <summary>The real sources, as the worker registers them: one for each alert, each reading its own module's tables.</summary>
    [Fact]
    public async Task Every_alert_has_one_source_that_reads_as_the_worker()
    {
        var clock = new Clock();
        await using var worker = Worker(clock);
        await using var scope = worker.CreateAsyncScope();
        var sources = scope.ServiceProvider.GetServices<IAlertSource>().ToDictionary(s => s.Kind);
        sources.Keys.Order().ShouldBe(Lt2.Vocabulary.AlertKinds.All.Order());
        foreach (var source in sources.Values)
        {
            (await source.ReadAsync(TestContext.Current.CancellationToken)).Kind.ShouldBe(source.Kind);
        }

        var pulses = scope.ServiceProvider.GetRequiredService<IPulses>();
        async Task<string> StateAsync(string kind) => (await sources[kind].ReadAsync(TestContext.Current.CancellationToken)).State;

        (await StateAsync("backup-missed")).ShouldBe("unknown", "no backup has been reported yet");
        await pulses.GoodAsync(PulseNames.Backup, TestContext.Current.CancellationToken);
        (await StateAsync("backup-missed")).ShouldBe("clear");
        clock.Now += TimeSpan.FromHours(27);
        (await StateAsync("backup-missed")).ShouldBe("raised");

        await pulses.FailedAsync(PulseNames.AgendaDocuments, TestContext.Current.CancellationToken);
        await pulses.FailedAsync(PulseNames.AgendaDocuments, TestContext.Current.CancellationToken);
        (await StateAsync("agenda-failing")).ShouldBe("clear");
        await pulses.FailedAsync(PulseNames.AgendaDocuments, TestContext.Current.CancellationToken);
        (await StateAsync("agenda-failing")).ShouldBe("raised");
        await pulses.GoodAsync(PulseNames.AgendaDocuments, TestContext.Current.CancellationToken);
        (await StateAsync("agenda-failing")).ShouldBe("clear");
        await pulses.ForgetAsync(PulseNames.AgendaDocuments, TestContext.Current.CancellationToken);
        (await StateAsync("agenda-failing")).ShouldBe("off", "the reader switched off");
    }

    /// <summary>Design 9.5: they show on no public page, so they end no visitor's copy of one.</summary>
    [Fact]
    public void Choosing_alerts_and_a_test_email_change_no_page()
    {
        var endpoints = Factory.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints
            .Where(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.IEndpointNameMetadata>()?.EndpointName is "ChooseAlerts" or "TestAlerts").ToList();
        endpoints.Count.ShouldBe(2);
        endpoints.ShouldAllBe(e => e.Metadata.GetMetadata<Lt2.Web.Services.ChangesNoPage>() != null);
    }

    private ServiceProvider Worker(Clock clock, Action<IServiceCollection>? change = null, bool caught = false)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Security:MailHashKey"] = "test-mail-hash-key", ["Email:Caught"] = caught ? "true" : "false" }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton(_ => NpgsqlDataSource.Create(Database.WorkerConnectionString));
        services.AddNotificationsModule(configuration);
        services.AddNotificationsDispatcher(configuration);
        services.AddAuditModule();
        services.AddIdentityMaintenance();
        services.AddIdentityDirectory();
        services.AddParliamentModule();
        services.AddParliamentImport(configuration);
        change?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static async Task<int> CheckAsync(ServiceProvider worker)
    {
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAlertCheck>().RunAsync(TestContext.Current.CancellationToken);
    }

    private static async Task StatusAsync(TestBrowser browser, HttpMethod method, string path, object? body, HttpStatusCode expected = HttpStatusCode.NoContent)
    {
        using var response = await browser.SendAsync(method, path, body);
        response.StatusCode.ShouldBe(expected, path + " " + await response.Content.ReadAsStringAsync());
    }

    private static Task<AlertsResponse> PageAsync(StaffMember person) => person.Browser.GetJsonAsync<AlertsResponse>(AlertRoutes.Alerts);

    private static Task ChooseAsync(StaffMember person, params string[] kinds) =>
        StatusAsync(person.Browser, HttpMethod.Put, AlertRoutes.Alerts, new ChooseAlertsRequest { Kinds = kinds });

    private Task<long> AuditedAsync() => Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'alerts.chosen'");

    private async Task<string[]> EmailsAsync() =>
        await Database.ScalarAsync<string[]>(
            """
            SELECT array_agg(kind || '|' || recipient || '|' || coalesce(payload->>'kind', '') || '|' || coalesce(payload->>'step', '') ORDER BY created_at)
            FROM notify.outbox WHERE kind LIKE 'email.alert%'
            """) ?? [];

    private async ValueTask CleanAsync()
    {
        await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE kind LIKE 'email.alert%'");
        await Database.ExecuteAsync("DELETE FROM notify.alert_receiver");
        await Database.ExecuteAsync("DELETE FROM notify.alert");
        await Database.ExecuteAsync("DELETE FROM notify.pulse");
    }

    private sealed class Source(string kind) : IAlertSource
    {
        public AlertReading? Reading { get; set; }

        public string Kind => kind;

        public Task<AlertReading> ReadAsync(CancellationToken cancellationToken) =>
            Reading is { } reading ? Task.FromResult(reading) : throw new InvalidOperationException("Cannot be read.");
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
