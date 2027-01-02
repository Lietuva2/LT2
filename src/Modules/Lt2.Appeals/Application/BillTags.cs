using System.Text.Json;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Lt2.Appeals.Application;

/// <summary>The bills' tags (design 8.13.5): the one reading of them within the module, and the moderators' work on them.</summary>
internal sealed class BillTags(IDbContextFactory<AppealsDb> contexts, IAuditLog audit, TimeProvider clock) : ITagModeration
{
    /// <summary>The tags a bill's page shows: with its description, as "Aktualus" is.</summary>
    public static IReadOnlyList<string> Of(BillRecord record) => record.Description.Length > 0 ? record.Tags : [];

    /// <summary>The records whose tags are shown.</summary>
    public static IQueryable<BillRecord> Tagged(AppealsDb db) =>
        db.BillRecords.AsNoTracking().Shown().Where(r => r.Description != "" && r.Tags.Count > 0);

    /// <summary>The tags shown, by name, with how many bills have each, whichever way it is written.</summary>
    public static async Task<IReadOnlyList<TagCount>> CountsAsync(AppealsDb db, CancellationToken ct)
    {
        var tags = (await Tagged(db).Select(r => r.Tags).ToListAsync(ct)).SelectMany(t => t).ToList();
        var written = TagRules.Writings(tags);
        return tags.GroupBy(TagRules.Key, StringComparer.Ordinal).Select(g => new TagCount(written[g.Key], g.Count()))
            .OrderBy(t => t.Tag, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>
    /// How each tag is written, by its key, on all bills: also those that do not show theirs now (hidden, or without a description), which come back with them.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> WritingsAsync(AppealsDb db, CancellationToken ct) =>
        TagRules.Writings((await db.BillRecords.AsNoTracking().Where(r => r.Tags.Count > 0).Select(r => r.Tags).ToListAsync(ct)).SelectMany(t => t));

    /// <summary><see cref="TagRules.Settled"/> with the renames and the tags in use now; under the tags' lock.</summary>
    public static async Task<IReadOnlyList<string>> SettledAsync(AppealsDb db, IReadOnlyList<string> tags, CancellationToken ct)
    {
        var keys = tags.Select(TagRules.Key).ToList();
        var renamed = await db.TagRenames.AsNoTracking().Where(r => keys.Contains(r.FromKey)).ToDictionaryAsync(r => r.FromKey, r => r.To, StringComparer.Ordinal, ct);
        return TagRules.Settled(tags, renamed, await WritingsAsync(db, ct));
    }

    /// <summary>
    /// The bills with every one of the searched tags ("#šeima #vaikai"; design 8.12.5): Lithuanian letters and case do not matter. What is no whole tag
    /// finds the tags that begin with it.
    /// </summary>
    public static async Task<HashSet<string>> SearchAsync(AppealsDb db, IReadOnlyCollection<string> tags, CancellationToken ct)
    {
        var bills = (await Tagged(db).Select(r => new { r.BillNumber, r.Tags }).ToListAsync(ct)).Select(r => (r.BillNumber, Keys: r.Tags.Select(TagRules.Key).ToHashSet())).ToList();
        IEnumerable<(string BillNumber, HashSet<string> Keys)> found = bills;
        foreach (var key in tags.Select(t => TagRules.Key(TagRules.Normalise(t) ?? t)))
        {
            var whole = bills.Any(b => b.Keys.Contains(key));
            found = found.Where(b => whole ? b.Keys.Contains(key) : b.Keys.Any(k => k.StartsWith(key, StringComparison.Ordinal)));
        }

        return found.Select(b => b.BillNumber).ToHashSet(StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<string>?> OfAsync(string billNumber, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var number = AppealReads.NormaliseBillNumber(billNumber);
        return (await db.BillRecords.AsNoTracking().Shown().Where(r => r.BillNumber == number && r.Description != "").Select(r => new { r.Tags }).FirstOrDefaultAsync(cancellationToken))?.Tags;
    }

    public async Task<IReadOnlyList<TagCount>> AllAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await CountsAsync(db, cancellationToken);
    }

    public async Task<Result<int>> RenameAsync(string tag, string? to, StaffActor moderator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moderator);
        var name = TagRules.Normalise(to);
        if (!string.IsNullOrWhiteSpace(to) && name is null)
        {
            return Error.Validation("tag.invalid", "to");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.TagsAsync(db, cancellationToken);
        var from = TagRules.Key(tag);
        var inUse = await WritingsAsync(db, cancellationToken);
        if (!inUse.TryGetValue(from, out var old))
        {
            return Error.NotFound("tag.unknown");
        }

        // Another writing of a tag in use is that tag; of the renamed one itself it is its new writing.
        var key = name is null ? null : TagRules.Key(name);
        var target = key is not null && key != from ? inUse.GetValueOrDefault(key, name!) : name;

        // However it is written there. Hidden records have it too, though nobody sees it there now.
        var written = (await db.BillRecords.AsNoTracking().Where(r => r.Tags.Count > 0).Select(r => new { r.Id, r.Tags }).ToListAsync(cancellationToken))
            .Where(r => r.Tags.Any(t => t != target && TagRules.Key(t) == from)).Select(r => r.Id).ToList();
        if (written.Count == 0)
        {
            return 0;
        }

        var records = await db.BillRecords.Where(r => written.Contains(r.Id)).ToListAsync(cancellationToken);
        foreach (var record in records)
        {
            record.Tags = record.Tags.Select(t => TagRules.Key(t) == from ? target : t).OfType<string>().DistinctBy(TagRules.Key).ToList();
        }

        // What led to the old tag leads to the new one, and the new one to itself.
        var now = clock.GetUtcNow();
        await db.TagRenames.Where(r => r.FromKey == from || r.FromKey == key).ExecuteDeleteAsync(cancellationToken);
        var led = (await db.TagRenames.AsNoTracking().Where(r => r.To != null).Select(r => new { r.FromKey, r.To }).ToListAsync(cancellationToken))
            .Where(r => TagRules.Key(r.To!) == from).Select(r => r.FromKey).ToList();
        await db.TagRenames.Where(r => led.Contains(r.FromKey)).ExecuteUpdateAsync(s => s.SetProperty(r => r.To, target).SetProperty(r => r.RenamedAt, now), cancellationToken);
        if (key != from)
        {
            db.TagRenames.Add(new TagRename { FromKey = from, To = target, RenamedAt = now });
        }

        await db.SaveChangesAsync(cancellationToken);
        await WriteAsync(transaction, "bill.tag.renamed", "tag:" + old, new { from = old, to = target, bills = records.Count }, moderator, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return records.Count;
    }

    public async Task<Result<Unit>> SetAsync(string billNumber, string tags, StaffActor moderator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moderator);
        if (TagRules.Typed(tags) is not { } typed)
        {
            return Error.Validation("tag.invalid", "tags");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var number = AppealReads.NormaliseBillNumber(billNumber);
        await AdvisoryLocks.BillAsync(db, number, cancellationToken);
        await AdvisoryLocks.TagsAsync(db, cancellationToken);
        var record = await db.BillRecords.FirstOrDefaultAsync(r => r.BillNumber == number, cancellationToken);
        if (record is null || !RecordRules.IsShown(record.Status) || record.Description.Length == 0)
        {
            return Error.Conflict("moderation.wrong-state");
        }

        // As the tags in use are written, but not as they were renamed: the moderator means what they type.
        var old = record.Tags;
        record.Tags = [.. TagRules.Settled(typed, new Dictionary<string, string?>(), await WritingsAsync(db, cancellationToken))];
        record.TagsBy = TagGivers.Moderator;
        await db.SaveChangesAsync(cancellationToken);
        await WriteAsync(transaction, "bill.tags.set", "bill:" + number, new { from = old, to = record.Tags }, moderator, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    private Task WriteAsync(IDbContextTransaction transaction, string action, string target, object details, StaffActor moderator, CancellationToken ct) =>
        audit.WriteAsync(new AuditEntry(action, moderator.UserId, moderator.Role, target, JsonSerializer.SerializeToElement(details, JsonSerializerOptions.Web), moderator.IpHash), transaction.GetDbTransaction(), ct);
}
