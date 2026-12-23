using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// <see cref="IMemberTexts"/> (design 8.25.2, 8.25.5): a member's published arguments on bills whose record is open or closed
/// (never hidden), and the comments they wrote in their own voice that the bill's page shows (8.23.6, 8.23.7: published, under
/// a shown target, on a bill whose record is not hidden), for their public page and the follow emails. Never a side of the
/// person, a mark, a "Sutinku", a comment written as an organisation or an MP, or a count.
/// </summary>
internal sealed class MemberTexts(IDbContextFactory<AppealsDb> contexts, IBillCatalogue bills) : IMemberTexts
{
    public async Task<MemberTextsPage> PublishedAsync(Guid userId, int take, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var arguments = await Shown(db)
            .Where(x => x.Reason.AuthorUserId == userId)
            .OrderByDescending(x => x.Reason.FirstPublicAt ?? x.Reason.CreatedAt)
            .ThenByDescending(x => x.Reason.Id)
            .Take(take + 1)
            .Select(x => new Row(x.Reason.Id, MemberTextKinds.Argument, x.BillNumber, x.Reason.Side, null, x.Reason.Text, x.Reason.FirstPublicAt ?? x.Reason.CreatedAt))
            .ToListAsync(cancellationToken);
        // As many of the newest shown comments as the page can take, not every comment the person wrote (the route is public).
        var comments = await ShownCommentsAsync(db, [userId], null, cancellationToken, limit: take + 1);
        var rows = arguments
            .Concat(comments.Select(c => new Row(c.Id, MemberTextKinds.Comment, c.BillNumber, null, c.TargetKind, c.Text, c.CreatedAt)))
            .OrderByDescending(r => r.PublishedAt)
            .ThenByDescending(r => r.Id)
            .Take(take + 1)
            .ToList();
        var numbers = rows.Select(r => r.BillNumber).Distinct().ToList();
        var titles = numbers.Count == 0 ? new Dictionary<string, BillFacts>() : await bills.FindManyAsync(numbers, cancellationToken);
        return new MemberTextsPage(
            rows.Take(take)
                .Select(r => new MemberTextFacts(r.Id, r.Kind, r.BillNumber, titles.GetValueOrDefault(r.BillNumber)?.Title ?? r.BillNumber, r.Side, r.On, r.Text, r.PublishedAt))
                .ToList(),
            rows.Count > take);
    }

    public async Task<IReadOnlyList<PublishedTextFacts>> PublishedSinceAsync(IReadOnlyCollection<Guid> authors, DateTimeOffset since, CancellationToken cancellationToken)
    {
        if (authors.Count == 0)
        {
            return [];
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var arguments = await Shown(db)
            .Where(x => authors.Contains(x.Reason.AuthorUserId) && x.Reason.FirstPublicAt != null && x.Reason.FirstPublicAt >= since)
            .Select(x => new PublishedTextFacts(x.Reason.Id, MemberTextKinds.Argument, x.Reason.AuthorUserId, x.BillNumber, x.Reason.FirstPublicAt!.Value))
            .ToListAsync(cancellationToken);
        var comments = await ShownCommentsAsync(db, authors, since, cancellationToken);
        return arguments
            .Concat(comments.Select(c => new PublishedTextFacts(c.Id, MemberTextKinds.Comment, c.AuthorUserId!.Value, c.BillNumber, c.CreatedAt)))
            .OrderBy(t => t.PublishedAt)
            .ToList();
    }

    /// <summary>Published arguments on a record that is open or closed: what the bill's page shows.</summary>
    private static IQueryable<ShownReason> Shown(AppealsDb db) =>
        from r in db.Reasons.AsNoTracking()
        join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
        where r.Status == ReasonStatuses.Published
        select new ShownReason { Reason = r, BillNumber = a.BillNumber };

    /// <summary>
    /// The authors' published comments in their own voice (written at or after <paramref name="since"/> when given) that the bill's
    /// page shows: under an argument that is shown, a statement shown on the page or a response published or withdrawn (design
    /// 8.23.7), on a bill whose record is not hidden. Newest first; with <paramref name="limit"/>, the newest that many only, read
    /// a batch at a time until that many are shown or none are left.
    /// </summary>
    private static async Task<List<Comment>> ShownCommentsAsync(AppealsDb db, IReadOnlyCollection<Guid> authors, DateTimeOffset? since, CancellationToken ct, int? limit = null)
    {
        var query = db.Comments.AsNoTracking()
            .Where(c => c.SpeaksAs == CommentVoices.Person && c.AuthorUserId != null && authors.Contains(c.AuthorUserId.Value) && c.Status == CommentStatuses.Published);
        if (since is { } from)
        {
            query = query.Where(c => c.CreatedAt >= from);
        }

        var ordered = query.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id);
        if (limit is not { } wanted)
        {
            return await ShownOfAsync(db, await ordered.ToListAsync(ct), ct);
        }

        var shown = new List<Comment>();
        for (var offset = 0; shown.Count < wanted; offset += wanted)
        {
            var batch = await ordered.Skip(offset).Take(wanted).ToListAsync(ct);
            shown.AddRange(await ShownOfAsync(db, batch, ct));
            if (batch.Count < wanted)
            {
                break;
            }
        }

        return shown.Take(wanted).ToList();
    }

    /// <summary>Of <paramref name="rows"/>, in their order, the comments the bill's page shows; it reads none of their texts.</summary>
    internal static async Task<List<Comment>> ShownOfAsync(AppealsDb db, List<Comment> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return rows;
        }

        var shownTargets = (await CommentTargets.ReadManyAsync(db, rows.Select(c => (c.TargetKind, c.TargetId)), ct))
            .Where(t => t.Value.Shown).Select(t => t.Key.Id).ToHashSet();
        var numbers = rows.Select(c => c.BillNumber).Distinct().ToList();
        var hiddenBills = (await db.BillRecords.AsNoTracking()
                .Where(a => numbers.Contains(a.BillNumber) && a.Status == BillRecordStatuses.Rejected)
                .Select(a => a.BillNumber).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        return rows.Where(c => CommentRules.IsShown(c.Status, shownTargets.Contains(c.TargetId), hiddenBills.Contains(c.BillNumber))).ToList();
    }

    private sealed record Row(Guid Id, string Kind, string BillNumber, string? Side, string? On, string Text, DateTimeOffset PublishedAt);

    private sealed class ShownReason
    {
        public Reason Reason { get; init; } = default!;

        public string BillNumber { get; init; } = "";
    }
}
