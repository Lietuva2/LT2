using System.Globalization;
using Hangfire;
using Hangfire.Common;
using Hangfire.Server;
using Hangfire.States;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 9.1: the worker's Hangfire layout over the real Hangfire storage. The Seimas import's jobs are enqueued on their
/// own queue, the others on the default one; a job marked [SingleRun] that finds an earlier run still running is skipped
/// at once, says so on its job page, and otherwise runs holding the lock until it ends.
/// </summary>
public sealed class SingleRunJobTests(DatabaseFixture database) : ApiTest(database), IDisposable
{
    private const string ProbeLock = "lt2.jobs:Lt2.IntegrationTests.SingleRunProbe.RunAsync";

    private readonly List<string> _jobs = [];

    public void Dispose()
    {
        var client = Factory.Services.GetRequiredService<IBackgroundJobClient>();
        foreach (var id in _jobs)
        {
            client.Delete(id);
        }
    }

    [Fact]
    public async Task The_import_jobs_are_enqueued_on_the_import_queue_and_the_other_jobs_on_the_default_queue()
    {
        var jobs = Factory.Services.GetRequiredService<IRecurringJobManager>();
        var import = "single-run-import-" + Guid.NewGuid().ToString("N");
        var manual = "single-run-manual-" + Guid.NewGuid().ToString("N");
        var digests = "single-run-digests-" + Guid.NewGuid().ToString("N");
        jobs.AddOrUpdate<ParliamentImportJob>(import, job => job.RunAsync(null, CancellationToken.None), Cron.Never());
        jobs.AddOrUpdate<ParliamentImportPartsJob>(manual, job => job.EverythingAsync(null, CancellationToken.None), Cron.Never());
        jobs.AddOrUpdate<DigestJob>(digests, job => job.RunAsync(CancellationToken.None), Cron.Never());
        try
        {
            var manager = new RecurringJobManager(Factory.Services.GetRequiredService<JobStorage>());
            (await QueueAsync(manager.TriggerJob(import))).ShouldBe("import");
            (await QueueAsync(manager.TriggerJob(manual))).ShouldBe("import");
            (await QueueAsync(manager.TriggerJob(digests))).ShouldBe("default");
        }
        finally
        {
            jobs.RemoveIfExists(import);
            jobs.RemoveIfExists(manual);
            jobs.RemoveIfExists(digests);
        }
    }

    [Fact]
    public async Task A_run_while_an_earlier_one_holds_the_lock_is_skipped_at_once_and_says_so()
    {
        var logs = new Logs();
        SingleRunProbe.Runs = 0;
        await using (var earlier = await HoldAsync())
        {
            var id = Perform(logs);

            SingleRunProbe.Runs.ShouldBe(0);
            logs.Lines.ShouldBe([$"Information: Job {ProbeLock} skipped: an earlier run is still running"]);
            (await ParameterAsync(id)).ShouldStartWith("\"An earlier run of this job was still running");
        }

        Perform(logs);
        SingleRunProbe.Runs.ShouldBe(1, "once the earlier run has ended, the next one runs");
    }

    [Fact]
    public async Task A_run_holds_the_lock_while_it_runs_and_lets_go_of_it_when_it_ends_or_fails()
    {
        bool? heldDuringRun = null;
        SingleRunProbe.Body = () => heldDuringRun = !TryLock();
        Perform(NullLogger<SingleRunFilter>.Instance);
        heldDuringRun.ShouldBe(true);
        TryLock().ShouldBeTrue("released after the run");

        SingleRunProbe.Body = () => throw new InvalidOperationException("the database is away");
        Should.Throw<JobPerformanceException>(() => Perform(NullLogger<SingleRunFilter>.Instance));
        TryLock().ShouldBeTrue("released after a failed run");
        SingleRunProbe.Body = null;
    }

    /// <summary>Stores the probe job (scheduled far ahead, so nothing picks it up) and performs it through Hangfire's performer with the worker's filter.</summary>
    private string Perform(ILogger<SingleRunFilter> logger)
    {
        var storage = Factory.Services.GetRequiredService<JobStorage>();
        var id = Factory.Services.GetRequiredService<IBackgroundJobClient>().Create<SingleRunProbe>(p => p.RunAsync(), new ScheduledState(TimeSpan.FromDays(365)));
        _jobs.Add(id);
        using var dataSource = NpgsqlDataSource.Create(Database.WorkerConnectionString);
        var performer = new BackgroundJobPerformer(new JobFilterCollection { new SingleRunFilter(dataSource, logger) }, new JobActivator());
        using var connection = storage.GetConnection();
        performer.Perform(new PerformContext(storage, connection, new BackgroundJob(id, Job.FromExpression<SingleRunProbe>(p => p.RunAsync()), DateTime.UtcNow), new JobCancellationToken(false)));
        return id;
    }

    /// <summary>An earlier run's lock, held on a connection of its own until disposed (not pooled: closing it ends the session and its lock).</summary>
    private async Task<NpgsqlConnection> HoldAsync()
    {
        var connection = new NpgsqlConnection(Unpooled);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT pg_advisory_lock(hashtextextended(@n, 0))", connection);
        command.Parameters.AddWithValue("n", ProbeLock);
        await command.ExecuteNonQueryAsync();
        return connection;
    }

    /// <summary>Whether another session can take the probe's lock now (and lets go of it again, its session ending).</summary>
    private bool TryLock()
    {
        using var connection = new NpgsqlConnection(Unpooled);
        connection.Open();
        using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(hashtextextended(@n, 0))", connection);
        command.Parameters.AddWithValue("n", ProbeLock);
        return command.ExecuteScalar() is true;
    }

    private string Unpooled => new NpgsqlConnectionStringBuilder(Database.WorkerConnectionString) { Pooling = false }.ConnectionString;

    private Task<string?> QueueAsync(string jobId) =>
        Database.ScalarAsync<string>("SELECT queue FROM hangfire.jobqueue WHERE jobid = @j", ("j", Track(jobId)));

    private long Track(string jobId)
    {
        _jobs.Add(jobId);
        return long.Parse(jobId, CultureInfo.InvariantCulture);
    }

    private Task<string?> ParameterAsync(string jobId) =>
        Database.ScalarAsync<string>(
            "SELECT value FROM hangfire.jobparameter WHERE jobid = @j AND name = @n",
            ("j", long.Parse(jobId, CultureInfo.InvariantCulture)), ("n", SingleRunAttribute.SkippedParameter));

    private sealed class Logs : ILogger<SingleRunFilter>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{logLevel}: {formatter(state, exception)}");
    }
}

/// <summary>A job of the tests' own, marked as the worker's single-run jobs are.</summary>
public sealed class SingleRunProbe
{
    public static int Runs { get; set; }

    public static Action? Body { get; set; }

    [SingleRun]
#pragma warning disable CA1822 // Hangfire performs an instance method, as the worker's jobs are.
    public Task RunAsync()
    {
        Runs++;
        Body?.Invoke();
        return Task.CompletedTask;
    }
#pragma warning restore CA1822
}
