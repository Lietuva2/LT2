using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary><see cref="IMpTextFeed"/> (design 8.35.1): shown comments under an MP's answers, and shown texts that name the MP's proposals.</summary>
internal sealed class MpTextFeed(IDbContextFactory<AppealsDb> contexts) : IMpTextFeed
{
    public async Task<IReadOnlyList<MpTextFacts>> UnderAnswersAsync(long seimasPersonId, Guid reader, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var under = from c in Others(db, seimasPersonId, reader, since)
                    join r in db.MpResponses.AsNoTracking() on c.TargetId equals r.Id
                    where c.TargetKind == CommentKinds.Response && r.SeimasPersonId == seimasPersonId
                    select c;
        return await ShownAsync(db, under, cancellationToken);
    }

    public async Task<IReadOnlyList<MpTextFacts>> NamingProposalsAsync(
        IReadOnlyCollection<Guid> proposalIds, long seimasPersonId, Guid reader, DateTimeOffset since, CancellationToken cancellationToken)
    {
        if (proposalIds.Count == 0)
        {
            return [];
        }

        var ids = proposalIds.ToHashSet();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var arguments = await (from r in db.Reasons.AsNoTracking()
                               join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                               where r.ProposalIds.Any(p => proposalIds.Contains(p)) && r.Status == ReasonStatuses.Published && r.AuthorUserId != reader
                                   && (r.FirstPublicAt ?? r.CreatedAt) >= since
                               select new { r.Id, a.BillNumber, At = r.FirstPublicAt ?? r.CreatedAt, r.ProposalIds })
            .ToListAsync(cancellationToken);
        var comments = await ShownAsync(db, Others(db, seimasPersonId, reader, since).Where(c => c.ProposalIds.Any(p => proposalIds.Contains(p))), cancellationToken);
        return arguments.Select(a => new MpTextFacts(a.Id, MemberTextKinds.Argument, a.BillNumber, a.At) { ProposalIds = a.ProposalIds })
            .Concat(comments)
            .Select(t => t with { ProposalIds = t.ProposalIds.Where(ids.Contains).ToList() })
            .ToList();
    }

    /// <summary>The published comments written by anyone but the MP, as the MP, and the reader.</summary>
    private static IQueryable<Comment> Others(AppealsDb db, long seimasPersonId, Guid reader, DateTimeOffset since) =>
        db.Comments.AsNoTracking().Where(c => c.Status == CommentStatuses.Published && c.CreatedAt >= since
            && (c.SeimasPersonId == null || c.SeimasPersonId != seimasPersonId) && (c.AuthorUserId == null || c.AuthorUserId != reader));

    private static async Task<IReadOnlyList<MpTextFacts>> ShownAsync(AppealsDb db, IQueryable<Comment> comments, CancellationToken ct) =>
        (await MemberTexts.ShownOfAsync(
            db,
            await comments.Select(c => new Comment { Id = c.Id, TargetKind = c.TargetKind, TargetId = c.TargetId, BillNumber = c.BillNumber, Status = c.Status, CreatedAt = c.CreatedAt, ProposalIds = c.ProposalIds })
                .ToListAsync(ct),
            ct))
        .Select(c => new MpTextFacts(c.Id, MemberTextKinds.Comment, c.BillNumber, c.CreatedAt) { ProposalIds = c.ProposalIds })
        .ToList();
}
