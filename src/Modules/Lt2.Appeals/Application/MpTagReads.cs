using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// <see cref="IMpTags"/> (design 8.36): published arguments on a record that is not hidden, and published comments whose text under
/// discussion is shown (8.23.7). An edit keeps a text's own time.
/// </summary>
internal sealed class MpTagReads(IDbContextFactory<AppealsDb> contexts) : IMpTags
{
    public async Task<IReadOnlyList<MpTag>> OfMpAsync(long seimasPersonId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var reasons = await (from r in db.Reasons.AsNoTracking()
                             join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                             where r.MpIds.Contains(seimasPersonId) && r.Status == ReasonStatuses.Published && (r.FirstPublicAt ?? r.CreatedAt) >= since
                             select new MpTag(r.Id, MemberTextKinds.Argument, a.BillNumber, r.FirstPublicAt ?? r.CreatedAt))
            .ToListAsync(cancellationToken);
        var comments = await MemberTexts.ShownOfAsync(
            db,
            await db.Comments.AsNoTracking()
                .Where(c => c.MpIds.Contains(seimasPersonId) && c.Status == CommentStatuses.Published && c.CreatedAt >= since && (c.SeimasPersonId == null || c.SeimasPersonId != seimasPersonId))
                .ToListAsync(cancellationToken),
            cancellationToken);
        return reasons.Concat(comments.Select(c => new MpTag(c.Id, MemberTextKinds.Comment, c.BillNumber, c.CreatedAt)))
            .OrderByDescending(t => t.PublishedAt).ThenByDescending(t => t.TextId).ToList();
    }
}
