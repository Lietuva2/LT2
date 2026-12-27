using Hangfire;
using Lt2.Jobs;
using Lt2.Notifications;
using Microsoft.Extensions.Options;

namespace Lt2.Worker;

internal sealed class OutboxLoopOptions
{
    public const string Section = "Outbox";

    /// <summary>How long to wait when the outbox is empty. Sign-in codes should arrive within seconds.</summary>
    public double PollSeconds { get; set; } = 1;
}

/// <summary>
/// Sends outbox messages continuously. A loop rather than a Hangfire job: Hangfire's smallest schedule is a minute,
/// too slow for sign-in codes. Several worker instances are safe because each row is claimed for one of them (SKIP LOCKED and a lease).
/// </summary>
internal sealed class OutboxDispatchLoop(
    INotificationsDispatcher dispatcher,
    IOptions<OutboxLoopOptions> options,
    ILogger<OutboxDispatchLoop> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var idle = TimeSpan.FromSeconds(options.Value.PollSeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var handled = await dispatcher.DispatchDueAsync(stoppingToken);
                if (handled == 0)
                {
                    await Task.Delay(idle, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // The loop must survive a lost database connection; it retries.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Outbox dispatch failed; retrying shortly");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}

/// <summary>
/// Sends the waiting phone notifications (design 8.34), in its own loop: a push service that answers slowly never holds an email
/// back. Several worker instances are safe, as in <see cref="OutboxDispatchLoop"/>.
/// </summary>
internal sealed class PushDispatchLoop(IPushDispatcher dispatcher, ILogger<PushDispatchLoop> logger) : BackgroundService
{
    /// <summary>How long to wait when nothing waits: the first notification should come while the person still looks at the page.</summary>
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await dispatcher.DispatchDueAsync(stoppingToken) == 0)
                {
                    await Task.Delay(Idle, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // The loop must survive a lost database connection; it retries.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Sending phone notifications failed; retrying shortly");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}

/// <summary>Registers the recurring Hangfire jobs at start-up, in Vilnius time (design 3: <c>Europe/Vilnius</c> for schedules).</summary>
internal sealed class RecurringJobs(IRecurringJobManager jobs, IConfiguration configuration) : IHostedService
{
    public const string ParliamentImport = "parliament-import";
    public const string DescriptionSummaries = "description-summaries";

    /// <summary>The follow job's schedule unless the configuration sets <c>Jobs:FollowsCron</c>.</summary>
    public const string FollowsCron = "7,22,37,52 * * * *";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var vilnius = Lt2.SharedKernel.VilniusTime.Zone;
        jobs.AddOrUpdate<IdentityPurgeJob>(
            "identity-purge",
            job => job.RunAsync(CancellationToken.None),
            "15 3 * * *",
            new RecurringJobOptions { TimeZone = vilnius });
        jobs.AddOrUpdate<OutboxPurgeJob>(
            "outbox-purge",
            job => job.RunAsync(CancellationToken.None),
            "25 3 * * *",
            new RecurringJobOptions { TimeZone = vilnius });
        jobs.AddOrUpdate<PledgeMonthlyJob>(
            "pledge-monthly",
            job => job.RunAsync(CancellationToken.None),
            "0 10 * * *",
            new RecurringJobOptions { TimeZone = vilnius });
        jobs.AddOrUpdate<ParliamentImportJob>(
            ParliamentImport,
            job => job.RunAsync(null, CancellationToken.None),
            "*/15 * * * *",
            new RecurringJobOptions { TimeZone = vilnius });

        // Design 7.2 (owner 2026-11-18): the import's parts forced by hand, never on a schedule: "Trigger now" only.
        ParliamentImportPartsJob.Register(jobs, vilnius);

        jobs.AddOrUpdate<AppealsDailyJob>(
            "appeals-daily",
            job => job.RunAsync(CancellationToken.None),
            "5 * * * *",
            new RecurringJobOptions { TimeZone = vilnius });
        jobs.AddOrUpdate<ConfirmedCountsJob>(
            ConfirmedCountsJob.Id,
            job => job.RunAsync(CancellationToken.None),
            "35 3 * * *",
            new RecurringJobOptions { TimeZone = vilnius });

        jobs.AddOrUpdate<AgendaWatchJob>(
            "agenda-watch",
            job => job.RunAsync(CancellationToken.None),
            "20 * * * *",
            new RecurringJobOptions { TimeZone = vilnius });
        jobs.Trigger("agenda-watch");

        // Design 8.4, "Reading the draft agenda": hourly at :25 from 07:00 to 22:00 (e-seimas answers from about 07:00).
        jobs.AddOrUpdate<AgendaDocumentsJob>(
            "agenda-documents",
            job => job.RunAsync(CancellationToken.None),
            "25 7-22 * * *",
            new RecurringJobOptions { TimeZone = vilnius });

        // Design 8.32.3, "Reading the conclusions": hourly at :40 from 07:00 to 22:00, the conclusions the import found.
        jobs.AddOrUpdate<CommitteeConclusionsJob>(
            "committee-conclusions",
            job => job.RunAsync(CancellationToken.None),
            "40 7-22 * * *",
            new RecurringJobOptions { TimeZone = vilnius });

        // Design 7.2, "How a bill ended": hourly at :45 from 07:00 to 22:00, the bills whose last vote may have ended them.
        jobs.AddOrUpdate<BillStatusJob>(
            "bill-statuses",
            job => job.RunAsync(CancellationToken.None),
            "45 7-22 * * *",
            new RecurringJobOptions { TimeZone = vilnius });

        // Design 8.29.4, "Summaries from the stenogram": hourly at :50 from 10:00 to 22:00, the debates without summaries.
        jobs.AddOrUpdate<DebateSummaryJob>(
            "debate-summaries",
            job => job.RunAsync(CancellationToken.None),
            "50 10-22 * * *",
            new RecurringJobOptions { TimeZone = vilnius });

        // Design 8.33.3: hourly at :35 from 07:00 to 22:00, open proposals to bills without a description.
        jobs.AddOrUpdate<ProposalDescriptionJob>(
            "proposal-descriptions",
            job => job.RunAsync(CancellationToken.None),
            "35 7-22 * * *",
            new RecurringJobOptions { TimeZone = vilnius });

        // Design 9.4: every five minutes, the alerts to whoever keeps the site running.
        jobs.AddOrUpdate<AlertsJob>(AlertsJob.Id, job => job.RunAsync(CancellationToken.None), "*/5 * * * *", new RecurringJobOptions { TimeZone = vilnius });
        jobs.AddOrUpdate<FeedbackNoticeJob>(
            "feedback-notice",
            job => job.RunAsync(CancellationToken.None),
            "0 8 * * *",
            new RecurringJobOptions { TimeZone = vilnius });
        jobs.AddOrUpdate<DigestJob>(
            "digests",
            job => job.RunAsync(CancellationToken.None),
            "*/15 * * * *",
            new RecurringJobOptions { TimeZone = vilnius });

        // Design 8.11.2: every 15 minutes, a few minutes after the import (:00, :15 …) and the agenda watcher (:20). The local
        // stack may set Jobs:FollowsCron (deploy/.env: every minute), so the end-to-end follow email arrives without a wait.
        jobs.AddOrUpdate<FollowJob>(
            "follows",
            job => job.RunAsync(CancellationToken.None),
            configuration["Jobs:FollowsCron"] is { Length: > 0 } followsCron ? followsCron : FollowsCron,
            new RecurringJobOptions { TimeZone = vilnius });

        // Design 8.13: every five minutes from 07:00 to 22:55 (e-seimas answers from about 07:00), so a bill that comes onto
        // "Projektai be aprašymo" is described within minutes. Not at start-up: a text not read at night would wait seven days.
        jobs.AddOrUpdate<DescriptionSummaryJob>(
            DescriptionSummaries,
            job => job.RunAsync(CancellationToken.None),
            "*/5 7-22 * * *",
            new RecurringJobOptions { TimeZone = vilnius });

        // Design 8.13.3: hourly at :10 from 07:00 to 22:00, the descriptions made before their Svarstymas or published law.
        jobs.AddOrUpdate<DescriptionCheckJob>(
            "description-checks",
            job => job.RunAsync(CancellationToken.None),
            "10 7-22 * * *",
            new RecurringJobOptions { TimeZone = vilnius });

        // Design 8.12.5: the search copy of the bills, made current once at start-up; never on a schedule, "Trigger now" by hand.
        jobs.AddOrUpdate<BillCardsJob>(BillCardsJob.Id, job => job.RunAsync(CancellationToken.None), Cron.Never(), new RecurringJobOptions { TimeZone = vilnius });
        jobs.Trigger(BillCardsJob.Id);

        // Ask once at start-up, so a fresh deployment (or the local stack) imports without waiting for the first period.
        jobs.Trigger(ParliamentImport);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
