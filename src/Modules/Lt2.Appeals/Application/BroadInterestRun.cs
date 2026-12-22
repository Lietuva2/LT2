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
/// "Aktualus daugeliui" (design 8.13.4): after the summary job, the assistant judges from their descriptions which bills many
/// people are likely to care about, whoever wrote the description, with its own public prompt
/// (<c>Ai/broad-interest.prompt.md</c>): twenty bills a request, at most <c>Ai:BroadInterestPerDay</c> a Vilnius day, each bill
/// once. A moderator's decision is never written over. Audited with the system as the actor: the bill, the model, the answer.
/// </summary>
internal sealed class BroadInterestRun(
    IDbContextFactory<AppealsDb> contexts,
    IBillCatalogue bills,
    IAiAssistant assistant,
    ISettings settings,
    IAuditLog audit,
    [FromKeyedServices(nameof(BroadInterestRun))] SummaryJobNotices notices,
    TimeProvider clock,
    ILogger<BroadInterestRun> logger) : IBroadInterestRun
{
    public async Task<BroadInterestRunResult> RunAsync(CancellationToken cancellationToken)
    {
        var perDay = await settings.GetAsync(SettingKeys.AiBroadInterestPerDay, cancellationToken);
        if (perDay == 0)
        {
            return Quiet("off", "AI judgement of bills' broad interest is switched off (Ai:BroadInterestPerDay is 0)");
        }

        if (!assistant.IsConfigured)
        {
            return Quiet("no-provider", "AI judgement of bills' broad interest: no AI provider is configured; nothing is judged");
        }

        _ = notices.ShouldSay("done");
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var dayStart = VilniusTime.StartOf(VilniusTime.DateOf(now));
        var left = SummaryRules.LeftToday(perDay, await db.BillRecords.CountAsync(r => r.BroadInterestTriedAt >= dayStart, cancellationToken));

        // Open bills first, then the finished ones; within each the latest descriptions first.
        var due = (await db.BillRecords.AsNoTracking()
                .Where(r => r.Description != "" && r.BroadInterest == null)
                .ToListAsync(cancellationToken))
            .Where(r => BroadInterestRules.IsDue(r.Status, r.Description, r.BroadInterest, r.BroadInterestTriedAt, now))
            .OrderBy(r => r.Status == BillRecordStatuses.Open ? 0 : 1)
            .ThenByDescending(r => r.DescriptionAt)
            .ThenBy(r => r.BillNumber, StringComparer.Ordinal)
            .Take(left)
            .ToList();
        var asked = 0;
        var judged = 0;
        var marked = 0;
        foreach (var batch in due.Chunk(BroadInterestRules.BatchSize))
        {
            // Counted before asking, so a run cut short is not repeated the same day.
            var ids = batch.Select(r => r.Id).ToList();
            await db.BillRecords.Where(r => ids.Contains(r.Id)).ExecuteUpdateAsync(s => s.SetProperty(r => r.BroadInterestTriedAt, now), cancellationToken);
            asked += batch.Length;
            var facts = await bills.FindManyAsync(batch.Select(r => r.BillNumber).ToList(), cancellationToken);
            var answer = await assistant.JudgeBroadInterestAsync(
                new BroadInterestSource([.. batch.Select(r => new BroadInterestBill(
                    r.BillNumber, facts.GetValueOrDefault(r.BillNumber)?.Title ?? r.BillNumber, r.PlainTitle, r.Description))]),
                cancellationToken);
            var verdicts = BroadInterestRules.Read(answer.IsSuccess ? answer.Value : null, batch.Length);
            if (verdicts.Count == 0)
            {
                // The provider fails as a whole: the other batches wait for the next run rather than fail after it.
                logger.LogWarning("AI judgement of broad interest not made for {Bills} bills: the provider gave no usable answer", batch.Length);
                break;
            }

            foreach (var (index, verdict) in verdicts)
            {
                if (await StoreAsync(batch[index], verdict, cancellationToken))
                {
                    judged++;
                    marked += verdict.Marked ? 1 : 0;
                }
            }
        }

        if (asked > 0)
        {
            logger.LogInformation("AI judgement of broad interest: {Asked} bills asked about, {Judged} judged, {Marked} marked", asked, judged, marked);
        }

        return new BroadInterestRunResult("done", asked, judged, marked);
    }

    /// <summary>Logs why nothing is judged, once until the reason changes, and returns that run.</summary>
    private BroadInterestRunResult Quiet(string status, string message)
    {
        if (notices.ShouldSay(status))
        {
#pragma warning disable CA2254 // A fixed text per status, with no values in it.
            logger.LogInformation(message);
#pragma warning restore CA2254
        }

        return new BroadInterestRunResult(status);
    }

    /// <summary>
    /// Stores one verdict under the bill's lock (design 6.8), unless a moderator decided, or the description changed or went,
    /// while the provider was answering: then nothing is stored and a bill still without a decision is asked again another day.
    /// </summary>
    private async Task<bool> StoreAsync(BillRecord seen, InterestVerdict verdict, CancellationToken ct)
    {
        var model = await settings.GetAsync(SettingKeys.AiDraftModel, ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await AdvisoryLocks.BillAsync(db, seen.BillNumber, ct);
        var record = await db.BillRecords.FirstOrDefaultAsync(r => r.Id == seen.Id, ct);
        if (record is null || !RecordRules.IsShown(record.Status) || record.BroadInterest is not null || record.Description != seen.Description)
        {
            return false;
        }

        record.BroadInterest = verdict.Marked;
        record.BroadInterestReason = verdict.Reason;
        record.BroadInterestBy = InterestJudges.Ai;
        await db.SaveChangesAsync(ct);
        var details = JsonSerializer.SerializeToElement(new { bill = record.BillNumber, model, marked = verdict.Marked }, JsonSerializerOptions.Web);
        await audit.WriteAsync(new AuditEntry("bill.interest.judged", null, "system", "bill:" + record.BillNumber, details, null), transaction.GetDbTransaction(), ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
