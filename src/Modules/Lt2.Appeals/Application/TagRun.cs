using System.Text.Json;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lt2.Appeals.Application;

/// <summary>
/// The bills' tags (design 8.13.5): after the summary job, the assistant says what each described bill is about, with its own public prompt
/// (<c>Ai/bill-tags.prompt.md</c>): twenty bills a request, at most <c>Ai:TagsPerDay</c> a Vilnius day, each bill once. It is shown the tags in use, so that it
/// takes them up, and the keywords the authors gave in the bill's explanatory note, when e-seimas gives it now. A moderator's tags are never written over.
/// Before that, and whether or not the AI tags, it reads the packages of open tagged bills that are not read yet: no request to the AI.
/// Audited with the system as the actor: the bill, the model, the tags.
/// </summary>
internal sealed class TagRun(
    IDbContextFactory<AppealsDb> contexts,
    IBillCatalogue bills,
    IBillTextSource texts,
    IAiAssistant assistant,
    ISettings settings,
    IAuditLog audit,
    [FromKeyedServices(nameof(TagRun))] SummaryJobNotices notices,
    TimeProvider clock,
    ILogger<TagRun> logger) : ITagRun
{
    public async Task<TagRunResult> RunAsync(CancellationToken cancellationToken)
    {
        await ReadPackagesAsync(cancellationToken);
        var perDay = await settings.GetAsync(SettingKeys.AiTagsPerDay, cancellationToken);
        if (perDay == 0)
        {
            return Quiet("off", "AI tags of bills are switched off (Ai:TagsPerDay is 0)");
        }

        if (!assistant.IsConfigured)
        {
            return Quiet("no-provider", "AI tags of bills: no AI provider is configured; nothing is tagged");
        }

        _ = notices.ShouldSay("done");
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var dayStart = VilniusTime.StartOf(VilniusTime.DateOf(now));
        var left = SummaryRules.LeftToday(perDay, await db.BillRecords.CountAsync(r => r.TagsTriedAt >= dayStart, cancellationToken));

        // Open bills first, then the finished ones; within each the latest descriptions first.
        var due = (await db.BillRecords.AsNoTracking()
                .Where(r => r.Description != "" && r.TagsBy == null)
                .ToListAsync(cancellationToken))
            .Where(r => TagRules.IsDue(r.Status, r.Description, r.TagsBy, r.TagsTriedAt, now))
            .OrderBy(r => r.Status == BillRecordStatuses.Open ? 0 : 1)
            .ThenByDescending(r => r.DescriptionAt)
            .ThenBy(r => r.BillNumber, StringComparer.Ordinal)
            .Take(Math.Min(left, TagRules.BatchSize * TagRules.BatchesPerRun))
            .ToList();
        var asked = 0;
        var tagged = 0;
        foreach (var batch in due.Chunk(TagRules.BatchSize))
        {
            // Counted before asking, so a run cut short is not repeated the same day.
            var ids = batch.Select(r => r.Id).ToList();
            await db.BillRecords.Where(r => ids.Contains(r.Id)).ExecuteUpdateAsync(s => s.SetProperty(r => r.TagsTriedAt, now), cancellationToken);
            asked += batch.Length;
            var facts = await bills.FindManyAsync(batch.Select(r => r.BillNumber).ToList(), cancellationToken);
            var notes = await NotesAsync(batch, cancellationToken);
            // Read for each request: the one before may have made new tags.
            var inUse = (await BillTags.CountsAsync(db, cancellationToken)).OrderByDescending(t => t.Bills).ThenBy(t => t.Tag, StringComparer.Ordinal).Take(TagRules.MaxShown);
            var answer = await assistant.TagBillsAsync(
                new BillTagsSource([.. inUse.Select(t => t.Tag)], [.. batch.Select(r => new BillToTag(
                    r.BillNumber, facts.GetValueOrDefault(r.BillNumber)?.Title ?? r.BillNumber, r.PlainTitle, r.Description,
                    notes.GetValueOrDefault(r.BillNumber)?.Text is { } note ? AuthorKeywords.Of(note) : null))]),
                cancellationToken);
            var given = TagRules.Read(answer.IsSuccess ? answer.Value.Text : null, batch.Length);
            if (given.Count == 0)
            {
                // The provider fails as a whole: the other batch waits for the next run rather than fail after it.
                logger.LogWarning("AI tags not made for {Bills} bills: the provider gave no usable answer", batch.Length);
                break;
            }

            foreach (var (index, tags) in given)
            {
                tagged += await StoreAsync(batch[index], tags, notes.GetValueOrDefault(batch[index].BillNumber)?.Related, answer.Value.Model, cancellationToken) ? 1 : 0;
            }
        }

        if (asked > 0)
        {
            logger.LogInformation("AI tags: {Asked} bills asked about, {Tagged} tagged", asked, tagged);
        }

        return new TagRunResult("done", asked, tagged);
    }

    /// <summary>
    /// The packages of open bills that have tags, whoever gave them, where none was read with them (the page did not answer, or a moderator tagged the bill
    /// first): at most <see cref="TagRules.PackagesPerRun"/>, those not tried yet first. One that fails waits a day, so that it does not hold up the others, and after
    /// <see cref="TagRules.PackageFailures"/> the rest wait for the next run.
    /// </summary>
    private async Task ReadPackagesAsync(CancellationToken ct)
    {
        if (!texts.CanRead)
        {
            return;
        }

        await using var db = await contexts.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();
        var before = now - TagRules.Retry;
        var due = await db.BillRecords.AsNoTracking()
            .Where(r => r.Status == BillRecordStatuses.Open && r.Tags.Count > 0 && r.RelatedReadAt == null && (r.RelatedTriedAt == null || r.RelatedTriedAt <= before))
            .OrderBy(r => r.RelatedTriedAt != null).ThenBy(r => r.RelatedTriedAt).ThenBy(r => r.BillNumber)
            .Select(r => new { r.Id, r.BillNumber }).Take(TagRules.PackagesPerRun).ToListAsync(ct);
        var failures = 0;
        foreach (var bill in due)
        {
            if (await texts.ReadPackageAsync(bill.BillNumber, ct) is { } related)
            {
                var list = related.ToList();
                await db.BillRecords.Where(r => r.Id == bill.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.RelatedBills, list).SetProperty(r => r.RelatedReadAt, now), ct);
                continue;
            }

            await db.BillRecords.Where(r => r.Id == bill.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.RelatedTriedAt, now), ct);
            if (++failures == TagRules.PackageFailures)
            {
                return;
            }
        }
    }

    /// <summary>The bills' explanatory notes; after one page that could not be read the rest are not asked for, and the bills are tagged without.</summary>
    private async Task<Dictionary<string, BillNote>> NotesAsync(BillRecord[] batch, CancellationToken ct)
    {
        var notes = new Dictionary<string, BillNote>(StringComparer.Ordinal);
        foreach (var number in texts.CanRead ? batch.Select(r => r.BillNumber) : [])
        {
            if (await texts.ReadNoteAsync(number, ct) is not { } note)
            {
                break;
            }

            notes[number] = note;
        }

        return notes;
    }

    /// <summary>Logs why nothing is tagged, once until the reason changes, and returns that run.</summary>
    private TagRunResult Quiet(string status, string message)
    {
        if (notices.ShouldSay(status))
        {
#pragma warning disable CA2254 // A fixed text per status, with no values in it.
            logger.LogInformation(message);
#pragma warning restore CA2254
        }

        return new TagRunResult(status);
    }

    /// <summary>
    /// Stores one bill's tags under its lock (design 6.8) and the tags', as the moderators' renames leave them, unless a moderator gave some, or the
    /// description changed or went, while the provider was answering. A bill whose tags were all removed by moderators is tagged with none.
    /// </summary>
    private async Task<bool> StoreAsync(BillRecord seen, IReadOnlyList<string> tags, IReadOnlyList<string>? related, string model, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await AdvisoryLocks.BillAsync(db, seen.BillNumber, ct);
        await AdvisoryLocks.TagsAsync(db, ct);
        var record = await db.BillRecords.FirstOrDefaultAsync(r => r.Id == seen.Id, ct);
        if (record is null || !RecordRules.IsShown(record.Status) || record.TagsBy is not null || record.Description != seen.Description)
        {
            return false;
        }

        record.Tags = [.. await BillTags.SettledAsync(db, tags, ct)];
        record.TagsBy = TagGivers.Ai;
        if (related is not null)
        {
            record.RelatedBills = [.. related];
            record.RelatedReadAt = clock.GetUtcNow();
        }

        await db.SaveChangesAsync(ct);
        var details = JsonSerializer.SerializeToElement(new { bill = record.BillNumber, model, tags = record.Tags }, JsonSerializerOptions.Web);
        await audit.WriteAsync(new AuditEntry("bill.tagged", null, "system", "bill:" + record.BillNumber, details, null), transaction.GetDbTransaction(), ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
