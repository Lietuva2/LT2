using System.Text.Json;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lt2.Appeals.Application;

/// <summary>
/// The check job (design 8.13.3; owner, 2026-12-22): the descriptions "Tikrintini aprašymai" lists as possibly out of date are
/// its queue (<see cref="DescriptionCheckReads"/>, in the list's order). Each is compared by the assistant with the one newest
/// official text (<see cref="INewestBillTexts"/>: the bill's current version, or the act's after publication), with its own
/// public prompt (<c>Ai/description-check.prompt.md</c>); at most <c>Ai:DescriptionChecksPerDay</c> asked a Vilnius day. An
/// accurate one is marked checked; the wrong places, and only they, are changed in an AI text; in a text a person wrote or
/// read nothing changes, and what looks wrong is kept for the moderators. Everything is stored under the bill's lock and
/// audited with the system as the actor, never with a text.
/// </summary>
internal sealed class DescriptionCheckRun(
    IDbContextFactory<AppealsDb> contexts,
    DescriptionCheckReads checks,
    BillRecords records,
    IBillCatalogue bills,
    IAiAssistant assistant,
    INewestBillTexts texts,
    ISettings settings,
    IAuditLog audit,
    [FromKeyedServices(nameof(DescriptionCheckRun))] SummaryJobNotices notices,
    TimeProvider clock,
    ILogger<DescriptionCheckRun> logger) : IDescriptionCheckRun
{
    public async Task<DescriptionCheckRunResult> RunAsync(CancellationToken cancellationToken)
    {
        var perDay = await settings.GetAsync(SettingKeys.AiDescriptionChecksPerDay, cancellationToken);
        if (perDay == 0)
        {
            return Quiet("off", "AI checks of descriptions are switched off (Ai:DescriptionChecksPerDay is 0)");
        }

        if (!texts.CanReadConsidered && !texts.CanReadActs)
        {
            return Quiet("no-reader", "AI checks of descriptions: no reader of the Seimas's newest texts exists; nothing is checked");
        }

        if (!assistant.IsConfigured)
        {
            return Quiet("no-provider", "AI checks of descriptions: no AI provider is configured; nothing is checked");
        }

        _ = notices.ShouldSay("done");
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var today = VilniusTime.DateOf(now);
        var left = SummaryRules.LeftToday(perDay, await db.DescriptionCheckAttempts.Where(a => a.AskedOn == today).SumAsync(a => a.Asks, cancellationToken));
        var outcomes = new List<string>();
        var asked = 0;
        foreach (var item in await checks.DueAsync(db, cancellationToken))
        {
            if (asked >= left)
            {
                break;
            }

            if ((item.Due.Checkpoint == DescriptionCheckpoints.Act ? texts.CanReadActs && item.Points.ActId is not null : texts.CanReadConsidered)
                && DescriptionCheckRules.MayTry(item.Due, item.Attempt?.TriedAt, item.Attempt?.RetryAfter, now))
            {
                var (outcome, provider) = await CheckAsync(item, cancellationToken);
                outcomes.Add(outcome);
                asked += provider ? 1 : 0;
            }
        }

        int Count(string outcome) => outcomes.Count(o => o == outcome);
        var result = new DescriptionCheckRunResult(
            "done", asked, Count(DescriptionCheckOutcomes.Accurate), Count(DescriptionCheckOutcomes.Corrected), Count(DescriptionCheckOutcomes.Found));
        if (outcomes.Count > 0)
        {
            logger.LogInformation(
                "AI checks of descriptions: {Taken} taken, {Asked} asked of the provider, {Accurate} accurate, {Corrected} corrected, {Found} for moderators",
                outcomes.Count, result.Asked, result.Accurate, result.Corrected, result.Found);
        }

        return result;
    }

    /// <summary>Logs why nothing is checked, once until the reason changes, and returns that run.</summary>
    private DescriptionCheckRunResult Quiet(string status, string message)
    {
        if (notices.ShouldSay(status))
        {
#pragma warning disable CA2254 // A fixed text per status, with no values in it.
            logger.LogInformation(message);
#pragma warning restore CA2254
        }

        return new DescriptionCheckRunResult(status);
    }

    /// <summary>Checks one description and stores how it ended; the outcome, and whether the provider was asked.</summary>
    private async Task<(string Outcome, bool Asked)> CheckAsync(DescriptionCheckReads.DueCheck item, CancellationToken ct)
    {
        var record = item.Record;
        var isAct = item.Due.Checkpoint == DescriptionCheckpoints.Act;
        var text = isAct ? await texts.ReadActAsync(item.Points.ActId!, ct) : await texts.ReadConsideredAsync(record.BillNumber, ct);
        if (text is null || text.Text.Length is 0 or > DescriptionCheckRules.TextMaxLength)
        {
            var unread = await StandingAsync(item, text is { Text.Length: > 0 } ? DescriptionCheckOutcomes.TooLong : DescriptionCheckOutcomes.Unavailable, ct);
            logger.LogInformation("AI check of the description of bill {Bill} not made: {Outcome}", record.BillNumber, unread);
            await AttemptAsync(record.BillNumber, unread, false, ct);
            return (unread, false);
        }

        var bill = await bills.FindAsync(record.BillNumber, ct);
        var answer = await assistant.CheckDescriptionAsync(
            new DescriptionCheckSource(
                record.BillNumber, bill?.Title ?? record.BillNumber, record.PlainTitle, record.Description,
                !DescriptionCheckRules.MayCorrect(record.DescriptionSource), isAct, text.Number, text.Text),
            ct);
        var read = answer.IsSuccess ? DescriptionCheckAnswers.Read(answer.Value, record.PlainTitle, record.Description) : CheckAnswer.Of(CheckVerdict.Invalid);
        var outcome = read.Verdict switch
        {
            CheckVerdict.Accurate => DescriptionCheckOutcomes.Accurate,
            CheckVerdict.Unsure => DescriptionCheckOutcomes.Unsure,
            CheckVerdict.Changes => DescriptionCheckRules.MayCorrect(record.DescriptionSource) ? DescriptionCheckOutcomes.Corrected : DescriptionCheckOutcomes.Found,
            _ => DescriptionCheckOutcomes.Failed,
        };
        if (outcome == DescriptionCheckOutcomes.Failed)
        {
            logger.LogWarning("AI check of the description of bill {Bill} not made: the provider gave no usable answer", record.BillNumber);
            outcome = await StandingAsync(item, outcome, ct);
            await AttemptAsync(record.BillNumber, outcome, true, ct);
            return (outcome, true);
        }

        return (await StoreAsync(item, outcome, read, isAct ? item.Points.ActKind ?? "" : null, text, ct), true);
    }

    /// <summary>
    /// How a check that came to nothing ended: <paramref name="outcome"/>, which waits a day or for a later point, or "overtaken"
    /// when that point came since the run began (a law published after Svarstymas), so that the next run takes the newer text.
    /// </summary>
    private async Task<string> StandingAsync(DescriptionCheckReads.DueCheck item, string outcome, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await checks.IsSameAsync(db, item, item.Record, ct) ? outcome : DescriptionCheckOutcomes.Overtaken;
    }

    /// <summary>
    /// Stores what the check came to, under the bill's lock (design 6.8), unless the description or its source changed while the
    /// provider was answering, a moderator checked it, or the bill got a later point (a law published after Svarstymas), which
    /// the text compared does not answer: then nothing of it is used. The revisions carry no person.
    /// </summary>
    private async Task<string> StoreAsync(
        DescriptionCheckReads.DueCheck item, string outcome, CheckAnswer read, string? actKind, NewestBillText text, CancellationToken ct)
    {
        var seen = item.Record;
        var model = await settings.GetAsync(SettingKeys.AiDraftModel, ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var ensured = await records.EnsureAsync(db, seen.BillNumber, ct, forWrite: true, finishedClosed: true);
        if (ensured is not { IsSuccess: true, Value: var record }
            || !RecordRules.IsShown(record.Status)
            || record.Description != seen.Description
            || record.PlainTitle != seen.PlainTitle
            || record.DescriptionSource != seen.DescriptionSource
            || record.DescriptionCheckedAt != seen.DescriptionCheckedAt
            || !await checks.IsSameAsync(db, item, record, ct))
        {
            await transaction.RollbackAsync(ct);
            await AttemptAsync(seen.BillNumber, DescriptionCheckOutcomes.Overtaken, true, ct);
            return DescriptionCheckOutcomes.Overtaken;
        }

        void Revise(string field, string? from, string? to) => db.Revisions.Add(AppealsService.Revise("record", record.Id, field, from, to, null, now));
        switch (outcome)
        {
            case DescriptionCheckOutcomes.Accurate:
                Revise("description_check", null, DescriptionCheckers.Ai);
                Revise("statement", null, DescriptionCheckTexts.Accurate(actKind, text));
                record.DescriptionCheckedAt = now;
                record.ChangedAt = now;
                break;
            case DescriptionCheckOutcomes.Corrected:
                if (record.Description != read.Description)
                {
                    Revise("description", record.Description, read.Description);
                    record.Description = read.Description;
                }

                if (record.PlainTitle != read.Title)
                {
                    Revise("plain_title", record.PlainTitle, read.Title);
                    record.PlainTitle = read.Title;
                }

                Revise("statement", null, DescriptionCheckTexts.Corrected(actKind, text, read.Changes));
                record.DescriptionAt = now;
                record.ChangedAt = now;
                await BillCards.WriteAsync(db, bills, record.BillNumber, record.PlainTitle, ct); // the search copy holds the readable title (design 8.12.5)
                break;
        }

        if (outcome is DescriptionCheckOutcomes.Accurate or DescriptionCheckOutcomes.Corrected)
        {
            await checks.KeepComparedAsync(db, record, now, ct);
        }

        var findings = outcome == DescriptionCheckOutcomes.Found ? DescriptionCheckTexts.Findings(read.Changes) : null;
        await UpsertAsync(db, record.BillNumber, outcome, true, findings, now, ct);
        await db.SaveChangesAsync(ct);
        var details = JsonSerializer.SerializeToElement(new { bill = record.BillNumber, model, checkpoint = item.Due.Checkpoint, outcome }, JsonSerializerOptions.Web);
        await audit.WriteAsync(new AuditEntry("description.check.made", null, "system", "bill:" + record.BillNumber, details, null), transaction.GetDbTransaction(), ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("AI check of the description of bill {Bill} with model {Model}: {Outcome}", record.BillNumber, model, outcome);
        return outcome;
    }

    private async Task AttemptAsync(string billNumber, string outcome, bool askedProvider, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        await UpsertAsync(db, billNumber, outcome, askedProvider, null, clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
    }

    private static async Task UpsertAsync(AppealsDb db, string billNumber, string outcome, bool askedProvider, string? findings, DateTimeOffset now, CancellationToken ct)
    {
        var attempt = await db.DescriptionCheckAttempts.FirstOrDefaultAsync(a => a.BillNumber == billNumber, ct);
        if (attempt is null)
        {
            attempt = new DescriptionCheckAttempt { BillNumber = billNumber };
            db.DescriptionCheckAttempts.Add(attempt);
        }

        attempt.TriedAt = now;
        attempt.Outcome = outcome;
        if (askedProvider)
        {
            var today = VilniusTime.DateOf(now);
            attempt.Asks = attempt.AskedOn == today ? attempt.Asks + 1 : 1;
            attempt.AskedOn = today;
        }

        attempt.RetryAfter = DescriptionCheckRules.RetryAfter(outcome, now);
        attempt.Findings = findings;
    }
}
