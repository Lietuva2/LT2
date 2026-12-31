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
/// What the summary job last said about why it makes nothing, so each reason is logged once and not on every run (design
/// 8.13, 8.13.3). One per job and process.
/// </summary>
internal sealed class SummaryJobNotices
{
    private readonly Lock gate = new();
    private string? said;

    /// <summary>True the first time a run ends with <paramref name="status"/> after a run that ended otherwise.</summary>
    public bool ShouldSay(string status)
    {
        lock (gate)
        {
            if (said == status)
            {
                return false;
            }

            said = status;
            return true;
        }
    }
}

/// <summary>
/// The summary job (design 8.13): the bills on "Projektai be aprašymo" are its queue (<see cref="UndescribedBillReads"/>, in the
/// list's order, a finished bill members asked about too; owner, 2026-12-22), then the other active bills without a
/// description, those with a planned date first (soonest first), then the newest. For each it reads the official text through <see cref="IBillTextSource"/> and asks the assistant
/// for two to four sentences with its own public prompt (<c>Ai/description-summary.prompt.md</c>), once more with the comparison
/// version when the texts are not enough or the answer says it lacked it (<see cref="DescriptionDrafting"/>); at most <c>Ai:SummariesPerDay</c> bills asked about a Vilnius day. A summary is
/// stored as the bill's description with the source <c>ai</c>, shown at once, in the public history, audited with the
/// system as the actor and never with its text. A bill whose text is unavailable or not enough is tried again after seven
/// days, one without an address the next day. A description a person ever wrote, corrected or removed is never written over.
/// </summary>
internal sealed class DescriptionSummaries(
    IDbContextFactory<AppealsDb> contexts,
    UndescribedBillReads undescribed,
    BillRecords records,
    IPlannedAgenda agenda,
    IBillCatalogue bills,
    IBillCheckpoints checkpoints,
    IAiAssistant assistant,
    IBillTextSource texts,
    ISettings settings,
    IAuditLog audit,
    [FromKeyedServices(nameof(DescriptionSummaries))] SummaryJobNotices notices,
    TimeProvider clock,
    ILogger<DescriptionSummaries> logger) : IDescriptionSummaries
{
    public async Task<SummaryRun> RunAsync(CancellationToken cancellationToken)
    {
        var perDay = await settings.GetAsync(SettingKeys.AiSummariesPerDay, cancellationToken);
        if (perDay == 0)
        {
            return Quiet("off", "AI summaries are switched off (Ai:SummariesPerDay is 0)");
        }

        if (!texts.CanRead)
        {
            return Quiet("no-reader", "AI summaries: nothing to read, no reader of the bills' official texts exists; no summary is made");
        }

        if (!assistant.IsConfigured)
        {
            return Quiet("no-provider", "AI summaries: no AI provider is configured; no summary is made");
        }

        _ = notices.ShouldSay("done");
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var dayStart = VilniusTime.StartOf(VilniusTime.DateOf(now));
        var askedToday = await db.SummaryAttempts.CountAsync(a => a.AskedProvider && a.TriedAt >= dayStart, cancellationToken);
        var left = SummaryRules.LeftToday(perDay, askedToday);
        if (left == 0)
        {
            return new SummaryRun("done", 0, 0);
        }

        // The unlisted come after the listed and may use less of the day's number, so the first bill over its limit ends the run.
        var leftForUnlisted = SummaryRules.LeftForUnlisted(perDay, askedToday);
        var asked = 0;
        var made = 0;
        foreach (var (bill, listed, wanted) in await DueAsync(db, now, cancellationToken))
        {
            if (asked >= (listed ? left : leftForUnlisted))
            {
                break;
            }

            var reading = await texts.ReadAsync(bill.Number, cancellationToken);
            reading = reading with { Documents = AiDraftRules.Sendable(reading.Documents) };
            if (reading.Documents.Count == 0)
            {
                // Over-long text is not cut (design 8.11.4); like a missing one, it waits seven days. A bill whose address nobody
                // knows yet waits one: the address may come with the next agenda.
                await NotMadeAsync(bill.Number, reading, reading.Address is null ? SummaryOutcomes.NoAddress : SummaryOutcomes.Unavailable, askedProvider: false, cancellationToken);
                continue;
            }

            asked++;
            var (_, read, sent) = await DescriptionDrafting.AskAsync(assistant, texts, bill, reading, DraftPurpose.Summary, cancellationToken);
            if (read.Kind == DraftAnswerKind.Invalid)
            {
                logger.LogWarning("AI summary for bill {Bill} not made: the provider gave no usable answer ({Problem})", bill.Number, read.Problem);
                await NotMadeAsync(bill.Number, reading, SummaryOutcomes.Failed, askedProvider: true, cancellationToken);
                continue;
            }

            if (read.Kind == DraftAnswerKind.NotEnough)
            {
                logger.LogInformation("AI summary for bill {Bill} not made: the official text is not enough", bill.Number);
                await NotMadeAsync(bill.Number, reading, SummaryOutcomes.Insufficient, askedProvider: true, cancellationToken);
                continue;
            }

            if (await StoreAsync(bill.Number, read, reading with { Documents = sent }, wanted, cancellationToken))
            {
                made++;
            }
        }

        if (asked > 0)
        {
            logger.LogInformation("AI summaries: {Asked} asked of the provider, {Made} made", asked, made);
        }

        return new SummaryRun("done", asked, made);
    }

    /// <summary>Logs why nothing is made, once until the reason changes, and returns that run.</summary>
    private SummaryRun Quiet(string status, string message)
    {
        if (notices.ShouldSay(status))
        {
#pragma warning disable CA2254 // A fixed text per status, with no values in it.
            logger.LogInformation(message);
#pragma warning restore CA2254
        }

        return new SummaryRun(status, 0, 0);
    }

    /// <summary>A bill the job may take: on "Projektai be aprašymo" or not, and whether members asked for its description.</summary>
    private sealed record DueBill(BillFacts Bill, bool Listed, bool Asked);

    /// <summary>The bills the job may take now, in the order of design 8.13: the listed ones, then the other active ones.</summary>
    private async Task<IReadOnlyList<DueBill>> DueAsync(AppealsDb db, DateTimeOffset now, CancellationToken ct)
    {
        var listed = (await undescribed.OrderedAsync(db, ct)).Select(b => new DueBill(b.Bill, true, b.Asks > 0)).ToList();
        var listedNumbers = listed.Select(b => b.Bill.Number).ToHashSet(StringComparer.Ordinal);
        var others = (await records.ActiveAsync(db, ct)).Where(b => !listedNumbers.Contains(b.Number)).Select(b => new DueBill(b, false, false)).ToList();
        var numbers = listed.Concat(others).Select(b => b.Bill.Number).ToList();
        var onBills = await db.BillRecords.AsNoTracking()
            .Where(a => numbers.Contains(a.BillNumber))
            .ToDictionaryAsync(a => a.BillNumber, StringComparer.Ordinal, ct);
        var recordIds = onBills.Values.Select(a => a.Id).ToList();
        var touched = (await db.Revisions.AsNoTracking()
                .Where(r => r.EntityKind == "record" && r.Field == "description" && r.ChangedByUserId != null && recordIds.Contains(r.EntityId))
                .Select(r => r.EntityId)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet();
        var attempts = await db.SummaryAttempts.AsNoTracking()
            .Where(a => numbers.Contains(a.BillNumber))
            .ToDictionaryAsync(a => a.BillNumber, a => a.RetryAfter, StringComparer.Ordinal, ct);
        bool IsDue(DueBill b)
        {
            var record = onBills.GetValueOrDefault(b.Bill.Number);
            return SummaryRules.IsDue(
                record?.Status, record?.Description, record is not null && touched.Contains(record.Id), attempts.TryGetValue(b.Bill.Number, out var retry) ? retry : null, now,
                b.Asked);
        }

        var dueOthers = others.Where(IsDue).ToList();
        var planned = await agenda.ForBillsAsync(dueOthers.Select(b => b.Bill.Number).ToList(), ct);
        return [.. listed.Where(IsDue), .. SummaryRules.Order(dueOthers, b => planned.GetValueOrDefault(b.Bill.Number)?.Date, b => b.Bill.Number)];
    }

    /// <summary>
    /// Stores the summary as the bill's description, creating the record if needed (closed for a finished bill members asked
    /// about, as a moderator's description does), unless a person wrote or removed one
    /// meanwhile, or the bill has another version by now than <paramref name="reading"/> was read for: the next run then reads
    /// that one. Under the bill's lock, so a moderator's description cannot be written over (design 6.8). The address is
    /// the one of the document the answer named (<see cref="AiDraftRules.SourceAddress"/>), when the description's address rule accepts it; the answer's statement is
    /// in the public history with it (design 8.13). Audited with the system as the actor: the bill, the model, the time;
    /// never the text.
    /// </summary>
    private async Task<bool> StoreAsync(string billNumber, DraftAnswer answer, BillReading reading, bool asked, CancellationToken ct)
    {
        var title = answer.Title!;
        var summary = answer.Description!;
        var documentAddress = AiDraftRules.SourceAddress(reading.Documents, answer.Source, reading.Address);
        var address = documentAddress is not null && RecordRules.CheckDescriptionUrl(documentAddress) is null ? RecordRules.NormaliseDescriptionUrl(documentAddress) : null;
        var model = await settings.GetAsync(SettingKeys.AiDraftModel, ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var ensured = await records.EnsureAsync(db, billNumber, ct, forWrite: true, finishedClosed: asked);
        var record = ensured.IsSuccess ? ensured.Value : null;
        var touched = record is not null && await db.Revisions.AnyAsync(
            r => r.EntityKind == "record" && r.EntityId == record.Id && r.Field == "description" && r.ChangedByUserId != null, ct);
        if (record is null || !SummaryRules.IsDue(record.Status, record.Description, touched, null, now, asked)
            || await IsOvertakenAsync(billNumber, reading, ct))
        {
            await transaction.RollbackAsync(ct);
            await AttemptAsync(billNumber, SummaryOutcomes.Overtaken, askedProvider: true, ct);
            return false;
        }

        db.Revisions.Add(AppealsService.Revise("record", record.Id, "description", null, summary, null, now));
        db.Revisions.Add(AppealsService.Revise("record", record.Id, "plain_title", null, title, null, now));
        if (address is not null)
        {
            db.Revisions.Add(AppealsService.Revise("record", record.Id, "description_url", null, address, null, now));
        }

        db.Revisions.Add(AppealsService.Revise("record", record.Id, "statement", null, answer.Statement!, null, now));
        record.Description = summary;
        record.PlainTitle = title;
        record.DescriptionSource = DescriptionSources.Ai;
        record.DescriptionUrl = address;
        record.DescriptionComparedAt = null;
        record.ExplanatoryNoteUrl = RecordRules.ExplanatoryNoteUrl(reading.Documents) ?? record.ExplanatoryNoteUrl;
        record.DescriptionAt = now;
        record.ChangedAt = now;
        await BillCards.WriteAsync(db, bills, billNumber, title, ct); // the search copy holds the readable title (design 8.12.5)
        Upsert(db, await db.SummaryAttempts.FirstOrDefaultAsync(a => a.BillNumber == billNumber, ct), billNumber, SummaryOutcomes.Made, true, now);
        await db.SaveChangesAsync(ct);
        var details = JsonSerializer.SerializeToElement(new { bill = billNumber, model }, JsonSerializerOptions.Web);
        await audit.WriteAsync(new AuditEntry("description.summary.made", null, "system", "bill:" + billNumber, details, null), transaction.GetDbTransaction(), ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("AI summary made for bill {Bill} with model {Model}", billNumber, model);
        return true;
    }

    /// <summary>Whether the bill's version now is another than the one read (design 8.13.3), or came when none was known.</summary>
    private async Task<bool> IsOvertakenAsync(string billNumber, BillReading reading, CancellationToken ct) =>
        (await checkpoints.ForBillsAsync([billNumber], ct)).GetValueOrDefault(billNumber)?.VersionUrl is { } current && !BillTextAddresses.Same(current, reading.Address);

    /// <summary>
    /// A try that made nothing, with the wait its outcome sets; that wait is the read version's, so a bill that has another one by now is
    /// tried again on the next run.
    /// </summary>
    private async Task NotMadeAsync(string billNumber, BillReading reading, string outcome, bool askedProvider, CancellationToken ct) =>
        await AttemptAsync(billNumber, await IsOvertakenAsync(billNumber, reading, ct) ? SummaryOutcomes.Overtaken : outcome, askedProvider, ct);

    private async Task AttemptAsync(string billNumber, string outcome, bool askedProvider, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        Upsert(db, await db.SummaryAttempts.FirstOrDefaultAsync(a => a.BillNumber == billNumber, ct), billNumber, outcome, askedProvider, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }

    private static void Upsert(AppealsDb db, SummaryAttempt? attempt, string billNumber, string outcome, bool askedProvider, DateTimeOffset now)
    {
        if (attempt is null)
        {
            attempt = new SummaryAttempt { BillNumber = billNumber };
            db.SummaryAttempts.Add(attempt);
        }

        attempt.TriedAt = now;
        attempt.Outcome = outcome;
        attempt.AskedProvider = askedProvider;
        attempt.RetryAfter = SummaryRules.RetryAfter(outcome, now);
    }
}
