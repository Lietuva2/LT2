using System.Text.RegularExpressions;
using Hangfire;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Jobs;
using Lt2.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 6.3: the worker's <c>jobs</c> command lists the recurring jobs and triggers one as the dashboard's "Trigger now"
/// does, enqueued for the worker and audited by the system with the job's id. It runs here against the same Hangfire
/// storage and audit log, through the web host's services; each test registers a job id of its own.
/// </summary>
public sealed partial class JobsCommandTests(DatabaseFixture database) : ApiTest(database)
{
    [GeneratedRegex(@"background job (\d+)")]
    private static partial Regex BackgroundJob();

    [Fact]
    public async Task The_list_shows_each_job_with_its_schedule_and_a_job_never_scheduled_as_by_hand()
    {
        var (jobs, manual) = Register();
        var scheduled = "jobs-command-scheduled-" + Guid.NewGuid().ToString("N");
        jobs.AddOrUpdate<ParliamentImportJob>(scheduled, job => job.RunAsync(null, CancellationToken.None), "*/15 * * * *");
        try
        {
            var (code, output) = await RunAsync("jobs", "list");

            code.ShouldBe(JobsCommand.Done);
            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            lines[^1].ShouldMatch(@"^Emails that gave up: \d+ \(");
            lines.Single(l => l.StartsWith(manual + "\t", StringComparison.Ordinal)).ShouldStartWith(manual + "\tby hand\tnext -\tlast -");
            lines.Single(l => l.StartsWith(scheduled + "\t", StringComparison.Ordinal)).ShouldMatch(@"\t\*/15 \* \* \* \*\tnext \d{4}-\d{2}-\d{2} \d{2}:\d{2}\tlast -$");
        }
        finally
        {
            jobs.RemoveIfExists(manual);
            jobs.RemoveIfExists(scheduled);
        }
    }

    /// <summary>
    /// The agenda watcher's job as the version before 2026-12-28 left it in the database, its class gone: the worker removes it
    /// at each start, and no other job.
    /// </summary>
    [Fact]
    public async Task A_job_this_version_no_longer_has_is_removed_from_the_schedule_and_the_others_stay()
    {
        var (jobs, kept) = Register();
        jobs.AddOrUpdate<ParliamentImportJob>(RetiredJobs.AgendaWatch, job => job.RunAsync(null, CancellationToken.None), "20 * * * *");
        (await Database.ScalarAsync<string>(
            "UPDATE hangfire.hash SET value = replace(value, 'ParliamentImportJob', 'AgendaWatchJob') WHERE key = @k AND field = 'Job' RETURNING value",
            ("k", "recurring-job:" + RetiredJobs.AgendaWatch)))!.ShouldContain("Lt2.Jobs.AgendaWatchJob");
        try
        {
            (await RunAsync("jobs", "list")).Output.ShouldContain(RetiredJobs.AgendaWatch + "\t");

            RetiredJobs.Remove(jobs);
            RetiredJobs.Remove(jobs);

            var output = (await RunAsync("jobs", "list")).Output;
            output.ShouldNotContain(RetiredJobs.AgendaWatch);
            output.ShouldContain(kept + "\t");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM hangfire.hash WHERE key = @k", ("k", "recurring-job:" + RetiredJobs.AgendaWatch))).ShouldBe(0);
        }
        finally
        {
            jobs.RemoveIfExists(RetiredJobs.AgendaWatch);
            jobs.RemoveIfExists(kept);
        }
    }

    [Fact]
    public async Task A_trigger_enqueues_the_job_for_the_worker_and_is_audited_by_the_system_with_the_job_id()
    {
        var (jobs, id) = Register();
        try
        {
            var (code, output) = await RunAsync("jobs", "trigger", id);

            code.ShouldBe(JobsCommand.Done, output);
            var jobId = BackgroundJob().Match(output).Groups[1].Value;
            (await Database.ScalarAsync<string>("SELECT statename FROM hangfire.job WHERE id = @id", ("id", long.Parse(jobId, System.Globalization.CultureInfo.InvariantCulture)))).ShouldBe("Enqueued");
            (await Database.ScalarAsync<string>(
                "SELECT concat_ws('|', coalesce(actor_user_id::text, '-'), actor_role, coalesce(details::text, '-'), (ip_hash IS NULL)::text) FROM audit.event WHERE action = @a AND target = @t",
                ("a", JobsCommand.AuditAction), ("t", id))).ShouldBe("-|system|-|true");
        }
        finally
        {
            jobs.RemoveIfExists(id);
        }
    }

    /// <summary>
    /// Design 6.3, 6.8: <c>jobs outbox-retry</c> makes every email that gave up due again at once with no attempts counted, and
    /// is audited by the system with how many. Other failed rows in the shared database are put back as they were afterwards.
    /// </summary>
    [Fact]
    public async Task An_outbox_retry_makes_the_emails_that_gave_up_due_again_and_is_audited_with_how_many()
    {
        var id = Guid.NewGuid();
        var others = await Database.ScalarAsync<Guid[]>("SELECT coalesce(array_agg(id), ARRAY[]::uuid[]) FROM notify.outbox WHERE failed_at IS NOT NULL AND (useful_until IS NULL OR useful_until > now())") ?? [];
        await Database.ExecuteAsync(
            """
            INSERT INTO notify.outbox (id, kind, payload, recipient, created_at, due_at, attempts, last_attempt_at, last_error, failed_at)
            VALUES (@id, 'email.follow-planned', '{"to":"grazina@retry.pavyzdys.test"}', 'grazina@retry.pavyzdys.test',
                    now() - interval '2 hours', now() - interval '1 hour', 8, now() - interval '1 hour', 'SmtpCommandException 554', now() - interval '1 hour')
            """,
            ("id", id));
        // A code whose time is over: useless by now, so it is not sent again (design 6.8).
        var expired = Guid.NewGuid();
        await Database.ExecuteAsync(
            """
            INSERT INTO notify.outbox (id, kind, payload, recipient, created_at, due_at, attempts, last_error, failed_at, useful_until)
            VALUES (@id, 'email.sign-in-code', '{"to":"grazina@retry.pavyzdys.test","code":"246810","minutes":10}', 'grazina@retry.pavyzdys.test',
                    now() - interval '2 hours', now() - interval '2 hours', 3, 'Expired', now() - interval '1 hour', now() - interval '110 minutes')
            """,
            ("id", expired));
        try
        {
            (await RunAsync("jobs", "list")).Output.ShouldContain($"Emails that gave up: {others.Length + 1} (", customMessage: "a code past its time is not one to send again");
            var (code, output) = await RunAsync("jobs", "outbox-retry");

            code.ShouldBe(JobsCommand.Done, output);
            output.ShouldContain($"Due again: {others.Length + 1} emails");
            (await Database.ScalarAsync<string>(
                "SELECT concat_ws('|', (failed_at IS NULL)::text, attempts, (due_at <= now())::text, (claimed_until IS NULL)::text) FROM notify.outbox WHERE id = @id",
                ("id", id))).ShouldBe("true|0|true|true");
            (await Database.ScalarAsync<bool>("SELECT failed_at IS NOT NULL FROM notify.outbox WHERE id = @id", ("id", expired))).ShouldBeTrue("a code past its time stays given up");
            (await Database.ScalarAsync<string>(
                "SELECT concat_ws('|', coalesce(actor_user_id::text, '-'), actor_role, details->>'emails') FROM audit.event WHERE action = @a ORDER BY occurred_at DESC, id DESC LIMIT 1",
                ("a", JobsCommand.OutboxRetryAuditAction))).ShouldBe($"-|system|{others.Length + 1}");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE id = ANY(@ids)", ("ids", new[] { id, expired }));
            await Database.ExecuteAsync("UPDATE notify.outbox SET failed_at = now() WHERE id = ANY(@ids)", ("ids", others));
        }
    }

    /// <summary>Design 9.4: the backup script's word starts the alert on a missed backup, and is audited by the system.</summary>
    [Fact]
    public async Task A_backup_reported_is_noted_for_its_alert_and_audited()
    {
        try
        {
            var (code, output) = await RunAsync("jobs", "backup-done");

            code.ShouldBe(JobsCommand.Done, output);
            (await Database.ScalarAsync<string>(
                "SELECT concat_ws('|', (good_at > now() - interval '1 minute')::text, failures) FROM notify.pulse WHERE name = 'backup'")).ShouldBe("true|0");
            (await Database.ScalarAsync<string>(
                "SELECT concat_ws('|', coalesce(actor_user_id::text, '-'), actor_role, target) FROM audit.event WHERE action = @a ORDER BY occurred_at DESC, id DESC LIMIT 1",
                ("a", JobsCommand.BackupDoneAuditAction))).ShouldBe("-|system|backup");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM notify.pulse WHERE name = 'backup'");
        }
    }

    [Fact]
    public async Task An_unknown_job_or_unclear_arguments_change_nothing()
    {
        var unknown = "jobs-command-unknown-" + Guid.NewGuid().ToString("N");
        var audited = await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = @a", ("a", JobsCommand.AuditAction));

        var (code, output) = await RunAsync("jobs", "trigger", unknown);
        code.ShouldBe(JobsCommand.UnknownJob);
        output.ShouldContain("No recurring job \"" + unknown + "\"");

        foreach (var args in new[] { new[] { "jobs" }, ["jobs", "trigger"], ["jobs", "run", "x"], ["jobs", "trigger", "a", "b"], ["jobs", "outbox-retry", "x"] })
        {
            (await RunAsync(args)).Code.ShouldBe(JobsCommand.Usage, string.Join(' ', args));
        }

        (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = @a", ("a", JobsCommand.AuditAction))).ShouldBe(audited);
    }

    [Fact]
    public void Only_arguments_naming_the_command_first_run_it()
    {
        JobsCommand.Matches(["jobs", "list"]).ShouldBeTrue();
        JobsCommand.Matches([]).ShouldBeFalse();
        JobsCommand.Matches(["--urls", "jobs"]).ShouldBeFalse();
        JobsCommand.Matches(["Jobs"]).ShouldBeFalse();
    }

    /// <summary>A job of this test's own that never fires, as the import's manual jobs are registered.</summary>
    private (IRecurringJobManager Jobs, string Id) Register()
    {
        var jobs = Factory.Services.GetRequiredService<IRecurringJobManager>();
        var id = "jobs-command-" + Guid.NewGuid().ToString("N");
        jobs.AddOrUpdate<ParliamentImportPartsJob>(id, job => job.MembersAsync(null, CancellationToken.None), Cron.Never());
        return (jobs, id);
    }

    private async Task<(int Code, string Output)> RunAsync(params string[] args)
    {
        using var output = new StringWriter();
        var code = await JobsCommand.RunAsync(
            args,
            Factory.Services.GetRequiredService<JobStorage>(),
            Factory.Services.GetRequiredService<IAuditLog>(),
            Factory.Services.GetRequiredService<Lt2.Notifications.IOutboxRetry>(),
            Factory.Services.GetRequiredService<Lt2.Notifications.IPulses>(),
            output,
            TestContext.Current.CancellationToken);
        return (code, output.ToString());
    }
}
