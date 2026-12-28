using System.Globalization;
using Hangfire;
using Hangfire.Server;
using Lt2.Appeals;
using Lt2.Identity;
using Lt2.Notifications;
using Lt2.Parliament;
using Lt2.Vocabulary;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Lt2.Jobs;

// The worker runs these jobs (its RecurringJobs registers them); the web host's dashboard only loads their types to trigger
// one by hand. Every job's arguments are the cancellation token and, for the import's jobs, Hangfire's PerformContext (both
// stored by Hangfire as null, and filled in when the job runs), so the stored job and the dashboard hold no person's data;
// each job's log lines and parameters hold counts and times only.

/// <summary>Daily housekeeping: deletes old sign-in codes and expired sessions.</summary>
public sealed class IdentityPurgeJob(IIdentityMaintenance maintenance, ILogger<IdentityPurgeJob> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var removed = await maintenance.PurgeExpiredAsync(cancellationToken);
        logger.LogInformation("Identity housekeeping removed {Rows} rows", removed);
    }
}

/// <summary>Daily: a monthly pledge's ask to pay its month, a calendar month after the last (design 8.30.4).</summary>
public sealed class PledgeMonthlyJob(IPledgeMonthly monthly, ILogger<PledgeMonthlyJob> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var sent = await monthly.SendAsync(cancellationToken);
        logger.LogInformation("Monthly pledge emails queued: {Count}", sent);
    }
}

/// <summary>
/// Daily housekeeping of the outbox (design 6.8): messages that gave up more than 30 days ago are deleted; and of the follow
/// job's records (design 8.24): those no pass can still need.
/// </summary>
public sealed class OutboxPurgeJob(INotificationsDispatcher dispatcher, IFollows follows, TimeProvider clock, ILogger<OutboxPurgeJob> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var removed = await dispatcher.PurgeFailedAsync(cancellationToken);
        logger.LogInformation("Outbox housekeeping removed {Rows} failed messages", removed);
        var events = await follows.PurgeEventsAsync(clock.GetUtcNow(), cancellationToken);
        logger.LogInformation("Follow housekeeping removed {Rows} old records", events);
    }
}

/// <summary>
/// Makes the Appeals module's search copy of the bills current after an import that changed something (design 8.12.5). A
/// failure is logged and never fails the import: the next import that changes something, or the worker's next start
/// (<see cref="BillCardsJob"/>), makes the copy again.
/// </summary>
internal static class BillCardRefresh
{
    /// <summary>Refreshes the copy when the run changed anything in the parliament data; a run that changed nothing leaves it.</summary>
    public static Task AfterImportAsync(ImportOutcome outcome, IBillCards billCards, ILogger logger, CancellationToken cancellationToken) =>
        outcome.Changes > 0 ? RunAsync(billCards, logger, cancellationToken) : Task.CompletedTask;

    public static async Task RunAsync(IBillCards billCards, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            await billCards.RefreshAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The search copy of the bills could not be refreshed after the import");
        }
    }
}

/// <summary>
/// Design 8.12.5: makes the Appeals module's search copy of the bills match the catalogue. The worker triggers it once when it
/// starts (bills that came in another way, a copy an earlier refresh failed to make); it has no schedule, and an administrator
/// may trigger it by hand. A failure fails the job, which the dashboard lists.
/// </summary>
public sealed class BillCardsJob(IBillCards billCards, ILogger<BillCardsJob> logger)
{
    public const string Id = "bill-cards";

    [JobDisplayName("Bill search copy: refresh from the bill catalogue (at the worker's start; by hand)")]
    [AutomaticRetry(Attempts = 0)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await billCards.RefreshAsync(cancellationToken);
        logger.LogInformation("The search copy of the bills was refreshed");
    }
}

/// <summary>
/// Design 7.2: the Seimas open-data import. Asked every 15 minutes; runs when due (every 15 minutes on sitting days,
/// hourly otherwise, at once if it never succeeded). A Seimas outage fails the run, which Hangfire shows; the site keeps
/// the last good data and the next run resumes. The import's jobs run on their own queue (<see cref="JobQueues.Import"/>) and
/// workers, so a long first import never holds a worker the summaries and follow emails need; no Hangfire lock: the import's
/// own advisory lock makes a second run return "skipped" at once.
/// <para>
/// A run that does not import (not due, or another import running) says so (owner 2026-11-18): a log line at information
/// level and the job parameter <see cref="SkippedParameter"/>, which the dashboard shows on the job's page, so "Trigger now"
/// on this job is never silent. To import at once whatever the schedule, an administrator triggers one of
/// <see cref="ParliamentImportPartsJob"/>'s jobs.
/// </para>
/// </summary>
public sealed class ParliamentImportJob(IParliamentImport import, IBillCards billCards, ILogger<ParliamentImportJob> logger)
{
    /// <summary>The job parameter that says why a run imported nothing.</summary>
    public const string SkippedParameter = SingleRunAttribute.SkippedParameter;

    [JobDisplayName("Seimas import (scheduled: runs only when due)")]
    [Queue(JobQueues.Import)]
    [AutomaticRetry(Attempts = 0)]
    [FailedJobExpires(days: 7)]
    public async Task RunAsync(PerformContext? context, CancellationToken cancellationToken)
    {
        var due = await import.DueAsync(cancellationToken);
        if (!due.IsDue)
        {
            var lastStart = ParliamentImportPartsJob.Vilnius(due.LastStart);
            logger.LogInformation("Parliament import not due (last start {LastStart}); skipped", lastStart);
            context?.SetJobParameter(SkippedParameter, $"Not due (last start {lastStart}). To import now, trigger parliament-members, parliament-sittings, parliament-votes or parliament-everything.");
            return;
        }

        var outcome = await import.RunAsync(ImportParts.None, cancellationToken);
        await BillCardRefresh.AfterImportAsync(outcome, billCards, logger, cancellationToken);

        if (outcome.Status == ImportStatuses.Skipped)
        {
            context?.SetJobParameter(SkippedParameter, "Another Seimas import is running.");
        }
        else if (outcome.Status == ImportStatuses.Failed)
        {
            // Logged as an error for the alerting in design 9.4; not retried at once (the next period retries).
            logger.LogError("Parliament import failed: {Error}", outcome.Error);
            throw new InvalidOperationException($"The Seimas import failed ({outcome.Error}). What was fetched is kept; the next run tries again.");
        }
    }
}

/// <summary>
/// Design 7.2 (owner 2026-11-18): the Seimas import's manual jobs. Registered as recurring jobs that never fire
/// (<c>Cron.Never()</c>), so the dashboard lists them with "Trigger now" and nothing else starts them. Each forces its part
/// of the walk (<see cref="ImportParts"/>), fetching its requests again however fresh, while the rest of the walk keeps its
/// own rules; the scheduled <see cref="ParliamentImportJob"/> is unchanged. Votes match their ballots to the MPs already
/// imported (a row matching none is skipped with a warning), so the MPs come first: <see cref="Everything"/> walks members,
/// then sittings, then votes.
/// <para>
/// A run that cannot start because another import holds the lock, or that the Seimas service fails, fails the job (an
/// error the dashboard lists under "Failed"); its outcome is the job parameter <see cref="OutcomeParameter"/> either way.
/// </para>
/// </summary>
public sealed class ParliamentImportPartsJob(IParliamentImport import, IBillCards billCards, ILogger<ParliamentImportPartsJob> logger)
{
    public const string Members = "parliament-members";
    public const string Sittings = "parliament-sittings";
    public const string Votes = "parliament-votes";
    public const string Everything = "parliament-everything";

    /// <summary>The job parameter with the run's outcome: its status, requests and changes.</summary>
    public const string OutcomeParameter = "Outcome";

    /// <summary>Registers the four jobs with a schedule that never fires: only "Trigger now" on the dashboard runs them.</summary>
    public static void Register(IRecurringJobManager jobs, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var options = new RecurringJobOptions { TimeZone = timeZone };
        jobs.AddOrUpdate<ParliamentImportPartsJob>(Members, job => job.MembersAsync(null, CancellationToken.None), Cron.Never(), options);
        jobs.AddOrUpdate<ParliamentImportPartsJob>(Sittings, job => job.SittingsAsync(null, CancellationToken.None), Cron.Never(), options);
        jobs.AddOrUpdate<ParliamentImportPartsJob>(Votes, job => job.VotesAsync(null, CancellationToken.None), Cron.Never(), options);
        jobs.AddOrUpdate<ParliamentImportPartsJob>(Everything, job => job.EverythingAsync(null, CancellationToken.None), Cron.Never(), options);
    }

    [JobDisplayName("Seimas import by hand: MPs (terms, MP list with memberships and contacts, sessions)")]
    [Queue(JobQueues.Import)]
    [AutomaticRetry(Attempts = 0)]
    public Task MembersAsync(PerformContext? context, CancellationToken cancellationToken) => RunAsync(ImportParts.Members, context, cancellationToken);

    [JobDisplayName("Seimas import by hand: sittings (every sitting list, agenda and proceedings)")]
    [Queue(JobQueues.Import)]
    [AutomaticRetry(Attempts = 0)]
    public Task SittingsAsync(PerformContext? context, CancellationToken cancellationToken) => RunAsync(ImportParts.Sittings, context, cancellationToken);

    [JobDisplayName("Seimas import by hand: votes (every per-MP result; run after the MPs are imported)")]
    [Queue(JobQueues.Import)]
    [AutomaticRetry(Attempts = 0)]
    public Task VotesAsync(PerformContext? context, CancellationToken cancellationToken) => RunAsync(ImportParts.Votes, context, cancellationToken);

    [JobDisplayName("Seimas import by hand: everything (MPs, then sittings, then votes)")]
    [Queue(JobQueues.Import)]
    [AutomaticRetry(Attempts = 0)]
    public Task EverythingAsync(PerformContext? context, CancellationToken cancellationToken) => RunAsync(ImportParts.All, context, cancellationToken);

    /// <summary>An instant as Vilnius time, <c>yyyy-MM-dd HH:mm</c>, or "never".</summary>
    internal static string Vilnius(DateTimeOffset? instant) => instant is { } at
        ? TimeZoneInfo.ConvertTime(at, Lt2.SharedKernel.VilniusTime.Zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
        : "never";

    private async Task RunAsync(ImportParts force, PerformContext? context, CancellationToken cancellationToken)
    {
        var outcome = await import.RunAsync(force, cancellationToken);
        await BillCardRefresh.AfterImportAsync(outcome, billCards, logger, cancellationToken);

        context?.SetJobParameter(OutcomeParameter, $"{outcome.Status}: {outcome.Requests} requests, {outcome.Changes} changes");
        switch (outcome.Status)
        {
            case ImportStatuses.Skipped:
                logger.LogWarning("Parliament import by hand ({Force}) did not run: another import is running", force);
                throw new InvalidOperationException("Another Seimas import is running, so this one did not run. Trigger it again when that one has finished.");
            case ImportStatuses.Failed:
                // An error for the alerting in design 9.4, as the scheduled run's; what was fetched is kept.
                logger.LogError("Parliament import by hand ({Force}) failed: {Error}", force, outcome.Error);
                throw new InvalidOperationException($"The Seimas import failed ({outcome.Error}). What was fetched is kept; trigger it again later.");
            default:
                logger.LogInformation(
                    "Parliament import by hand ({Force}) {Status}: {Requests} requests, {Changes} changes", force, outcome.Status, outcome.Requests, outcome.Changes);
                break;
        }
    }
}

/// <summary>
/// The daily aggregate of the bills' records (design 5.3): yesterday's row once the day is over, today's so far. Hourly, so a missed
/// run catches up; a day's row is overwritten by the next run for that day.
/// </summary>
public sealed class AppealsDailyJob(IAppealsMaintenance maintenance, TimeProvider clock, ILogger<AppealsDailyJob> logger)
{
    [SingleRun]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var today = Lt2.SharedKernel.VilniusTime.Today(clock);
        var records = await maintenance.AggregateDayAsync(today.AddDays(-1), cancellationToken);
        await maintenance.AggregateDayAsync(today, cancellationToken);
        var closed = await maintenance.CloseFinishedAsync(cancellationToken);
        logger.LogInformation("Daily aggregates written for {Records} records; {Closed} closed after the final vote", records, closed);
    }
}

/// <summary>
/// The night's count of the confirmed persons beside the sides and the proposals' supporters (design 6.6). Once a night: a count
/// that followed each confirmation would show one person's sides by what it changed.
/// </summary>
public sealed class ConfirmedCountsJob(IAppealsMaintenance maintenance, ILogger<ConfirmedCountsJob> logger)
{
    public const string Id = "confirmed-counts";

    [SingleRun]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var changed = await maintenance.CountConfirmedAsync(cancellationToken);
        logger.LogInformation("Confirmed persons counted: {Changed} numbers changed", changed);
    }
}

/// <summary>
/// The agenda watcher (design 8.4): reads the upcoming plenary agenda hourly when <c>Agenda:BaseAddress</c> is set. A page
/// it cannot read is an error line (the alert of design 8.4) and changes nothing. Each run, also while the watcher is off, first
/// deletes the kept pages not fetched for 90 days (design 5.1).
/// </summary>
public sealed class AgendaWatchJob(IAgendaWatch watch, IPulses pulses, ILogger<AgendaWatchJob> logger)
{
    [SingleRun]
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var outcome = await watch.RunAsync(cancellationToken);
        if (outcome.Status is AgendaWatchStatuses.Refused or AgendaWatchStatuses.Failed)
        {
            logger.LogError("Agenda watcher {Status}: {Problem}", outcome.Status, outcome.Problem);
        }

        // Design 9.4: several failed runs in a row are an alert.
        await (outcome.Status switch
        {
            AgendaWatchStatuses.Refused or AgendaWatchStatuses.Failed => pulses.FailedAsync(PulseNames.AgendaWatch, cancellationToken),
            AgendaWatchStatuses.Off => pulses.ForgetAsync(PulseNames.AgendaWatch, cancellationToken),
            _ => pulses.GoodAsync(PulseNames.AgendaWatch, cancellationToken),
        });
    }
}

/// <summary>
/// Design 8.4, "Reading the draft agenda": hourly in the day, reads the upcoming sitting days' draft agenda documents on
/// e-seimas and saves each changed day after the checks. A held or unreadable document is logged as an error by the reader.
/// </summary>
public sealed class AgendaDocumentsJob(IAgendaDocuments documents, IPulses pulses)
{
    [SingleRun]
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var outcomes = await documents.RunAsync(cancellationToken);

        // Design 9.4: several failed runs in a row are an alert. No outcome is a reader switched off or no sitting ahead.
        await (outcomes.Any(o => o.Status == AgendaDocumentStatuses.Failed)
            ? pulses.FailedAsync(PulseNames.AgendaDocuments, cancellationToken)
            : outcomes.Count == 0
                ? pulses.ForgetAsync(PulseNames.AgendaDocuments, cancellationToken)
                : pulses.GoodAsync(PulseNames.AgendaDocuments, cancellationToken));
    }
}

/// <summary>Design 9.4: every five minutes, looks at each of the site's alerts and emails its receivers what changed.</summary>
public sealed class AlertsJob(IAlertCheck alerts, ILogger<AlertsJob> logger)
{
    public const string Id = "alerts";

    [SingleRun]
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var written = await alerts.RunAsync(cancellationToken);
        if (written > 0)
        {
            logger.LogInformation("Alert emails written: {Count}", written);
        }
    }
}

/// <summary>
/// Design 8.32.3, "Reading the conclusions": hourly in the day, reads the main committees' conclusions the import found on
/// e-seimas and saves each as the bill's conclusion. One it cannot read or match is logged and noted by the reader.
/// </summary>
public sealed class CommitteeConclusionsJob(ICommitteeConclusions conclusions)
{
    [SingleRun]
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken) => await conclusions.RunAsync(cancellationToken);
}

/// <summary>
/// Design 7.2, "How a bill ended": hourly in the day, reads on e-seimas the status of the bills whose last vote may have ended
/// them. A page it cannot read is logged and noted by the reader.
/// </summary>
public sealed class BillStatusJob(IBillStatuses statuses)
{
    [SingleRun]
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken) => await statuses.RunAsync(cancellationToken);
}

/// <summary>
/// Design 8.29.4, "Summaries from the stenogram": hourly from 10:00 to 22:00 (stenograms come out the next working day,
/// usually 08:00 to 14:30), summarises the debates without summaries from their sittings' stenograms with the AI provider.
/// </summary>
public sealed class DebateSummaryJob(IDebateSummaryRun summaries)
{
    [SingleRun]
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken) => await summaries.RunAsync(cancellationToken);
}

/// <summary>
/// Design 8.33.3: hourly in the day, describes open proposals to bills from their e-seimas documents with the AI provider. A
/// document it cannot read is logged and noted by the reader.
/// </summary>
public sealed class ProposalDescriptionJob(IProposalDescriptionRun descriptions)
{
    [SingleRun]
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken) => await descriptions.RunAsync(cancellationToken);
}

/// <summary>
/// Summaries (design 8.4, 8.19; owner 2026-11-17): every 15 minutes, prepares the weekly or before-vote summary once its
/// preparation time (<c>Digest:ReviewHours</c> before it goes) has come, telling the moderators, and lets go every prepared one
/// whose time has come: a dry run while sending is off, sent with <c>automatic</c>. The log line holds counts only, never an MP
/// or an address.
/// </summary>
public sealed class DigestJob(IDigests digests, TimeProvider clock, ILogger<DigestJob> logger)
{
    [SingleRun]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var made = await digests.RunDueAsync(clock.GetUtcNow(), cancellationToken);
        foreach (var run in made)
        {
            logger.LogInformation("Summary {Kind} {Status}: {Items} bills, {Mps} MPs", run.Kind, run.Status, run.Items.Count, run.MpCount);
        }
    }
}

/// <summary>
/// Design 8.10: once a day, a notice of new feedback to the team address (<c>Feedback:TeamAddress</c>): the count and the
/// staff page, never the text; nothing when nothing is new or no address is set.
/// </summary>
public sealed class FeedbackNoticeJob(IFeedback feedback, IConfiguration configuration, ILogger<FeedbackNoticeJob> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var count = await feedback.SendNoticeAsync(configuration["Feedback:TeamAddress"], cancellationToken);
        logger.LogInformation("Feedback notice: {Count} new items", count);
    }
}

/// <summary>
/// Following (design 8.11.2): records new planned dates and stage votes of followed bills and writes the follow emails to
/// the outbox. The log line holds counts only.
/// </summary>
public sealed class FollowJob(IFollows follows, TimeProvider clock)
{
    [SingleRun]
    public Task RunAsync(CancellationToken cancellationToken) => follows.RunAsync(clock.GetUtcNow(), cancellationToken);
}

/// <summary>
/// The summary job (design 8.13): AI summaries for bills without a description, those on "Projektai be aprašymo" first, at most
/// <c>Ai:SummariesPerDay</c> a Vilnius day. Every five minutes while e-seimas answers, so a bill that comes onto the list is
/// described within minutes (owner, 2026-12-22). While no official
/// text can be read, no provider is configured or the setting is 0, it makes nothing and says why once, not on every run.
/// Then the described bills nobody has judged yet are judged for "Aktualus daugeliui" (design 8.13.4), at most
/// <c>Ai:BroadInterestPerDay</c> a day, so a bill just described is judged in the same run.
/// </summary>
public sealed class DescriptionSummaryJob(IDescriptionSummaries summaries, IBroadInterestRun interest)
{
    [SingleRun]
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await summaries.RunAsync(cancellationToken);
        await interest.RunAsync(cancellationToken);
    }
}

/// <summary>
/// The check job (design 8.13.3; owner, 2026-12-22): descriptions that may be out of date compared by AI with the bill's newest
/// text or the published act, at most <c>Ai:DescriptionChecksPerDay</c> a Vilnius day, hourly. Off and silent as the summary job is.
/// </summary>
public sealed class DescriptionCheckJob(IDescriptionCheckRun checks)
{
    [SingleRun]
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public Task RunAsync(CancellationToken cancellationToken) => checks.RunAsync(cancellationToken);
}
