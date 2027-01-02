using System.Globalization;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary><see cref="ITagDirectory"/> (design 8.11.9): reads only; who asks, and for which bills, is neither kept nor logged.</summary>
internal sealed class TagDirectory(IDbContextFactory<AppealsDb> contexts, TaggedBills tagged) : ITagDirectory
{
    private static readonly StringComparer LithuanianOrder = StringComparer.Create(CultureInfo.GetCultureInfo("lt-LT"), false);

    public async Task<TagFacts?> FindAsync(string tag, CancellationToken cancellationToken)
    {
        if (TagRules.Normalise(tag) is not { } typed)
        {
            return null;
        }

        var key = TagRules.Key(typed);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await BillTags.CountsAsync(db, cancellationToken)).FirstOrDefault(t => TagRules.Key(t.Tag) == key) is { } found
            ? new TagFacts(key, found.Tag, 0)
            : null;
    }

    public async Task<IReadOnlyList<TagFacts>> AllAsync(CancellationToken cancellationToken) =>
        TagRules.Facts(await tagged.AllAsync(cancellationToken)).OrderBy(t => t.Tag, LithuanianOrder).ToList();

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> BillsWithAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        if (keys.Count == 0)
        {
            return new Dictionary<string, IReadOnlyList<string>>();
        }

        var wanted = keys.ToHashSet(StringComparer.Ordinal);
        return (await tagged.AllAsync(cancellationToken)).ByNumber.Values
            .Select(b => (b.Number, Tags: b.Keyed.Where(t => wanted.Contains(t.Key)).Select(t => t.Value).ToList()))
            .Where(b => b.Tags.Count > 0)
            .ToDictionary(b => b.Number, b => (IReadOnlyList<string>)b.Tags, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<TagFacts>> SuggestedAsync(
        Guid userId, IReadOnlyCollection<string> billNumbers, IReadOnlyCollection<string> except, int take, CancellationToken cancellationToken)
    {
        var all = await tagged.AllAsync(cancellationToken);
        var own = billNumbers.Select(AppealReads.NormaliseBillNumber).Concat(await WrittenOnAsync(userId, cancellationToken)).Distinct(StringComparer.Ordinal)
            .Select(n => all.ByNumber.GetValueOrDefault(n)).OfType<TaggedBill>().ToList();
        return TagRules.Suggested(own, all, except.ToHashSet(StringComparer.Ordinal), take);
    }

    /// <summary>The shown bills the member wrote an argument or a comment on. The sides they ask for and the proposals they support are not read for this.</summary>
    private async Task<IReadOnlyList<string>> WrittenOnAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.BillRecords.AsNoTracking().Shown()
            .Where(r => db.Reasons.Any(a => a.RecordId == r.Id && a.AuthorUserId == userId)
                || db.Comments.Any(c => c.BillNumber == r.BillNumber && c.AuthorUserId == userId))
            .Select(r => r.BillNumber).ToListAsync(ct);
    }
}
