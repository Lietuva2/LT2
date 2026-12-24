using System.Data;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// <see cref="IProposalMentions"/> (design 8.33.7): published arguments on a record that is not hidden, and published comments
/// whose text under discussion is shown (8.23.7). Which texts name the proposals is read first without their words; the words and
/// the names only of the newest that are listed. All of it is of one moment: a text edited meanwhile, which may wait for a moderator or
/// name another proposal by then, is listed as it was.
/// </summary>
internal sealed class ProposalMentionReads(IDbContextFactory<AppealsDb> contexts, AppealReads reads) : IProposalMentions
{
    /// <summary>The beginning of a text the list shows, in characters, and how much longer one may be and still stand whole.</summary>
    private const int ExcerptLength = 140;

    private const int ExcerptMargin = 20;

    public async Task<IReadOnlyDictionary<Guid, ProposalMentions>> OfAsync(IReadOnlyCollection<Guid> proposalIds, int latest, CancellationToken cancellationToken)
    {
        if (proposalIds.Count == 0)
        {
            return new Dictionary<Guid, ProposalMentions>();
        }

        var ids = proposalIds.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var moment = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var reasons = await (from r in db.Reasons.AsNoTracking()
                             join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                             where r.ProposalIds.Any(p => ids.Contains(p)) && r.Status == ReasonStatuses.Published
                             select new { r.Id, r.ProposalIds, At = r.FirstPublicAt ?? r.CreatedAt })
            .ToListAsync(cancellationToken);
        var comments = await MemberTexts.ShownOfAsync(
            db,
            await db.Comments.AsNoTracking()
                .Where(c => c.ProposalIds.Any(p => ids.Contains(p)) && c.Status == CommentStatuses.Published)
                .Select(c => new Comment { Id = c.Id, TargetKind = c.TargetKind, TargetId = c.TargetId, BillNumber = c.BillNumber, Status = c.Status, CreatedAt = c.CreatedAt, ProposalIds = c.ProposalIds })
                .ToListAsync(cancellationToken),
            cancellationToken);
        // A text stands under each of the proposals it names.
        var found = reasons.SelectMany(r => r.ProposalIds.Select(p => (ProposalId: p, r.Id, Kind: MemberTextKinds.Argument, r.At)))
            .Concat(comments.SelectMany(c => c.ProposalIds.Select(p => (ProposalId: p, c.Id, Kind: MemberTextKinds.Comment, At: c.CreatedAt))))
            .Where(m => ids.Contains(m.ProposalId))
            .GroupBy(m => m.ProposalId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.At).ThenByDescending(m => m.Id).ToList());
        var listed = found.Values.SelectMany(m => m.Take(latest)).Select(m => m.Id).ToList();
        var listedReasons = await db.Reasons.AsNoTracking().Where(r => listed.Contains(r.Id)).ToListAsync(cancellationToken);
        var listedComments = await db.Comments.AsNoTracking().Where(c => listed.Contains(c.Id)).ToListAsync(cancellationToken);
        await moment.CommitAsync(cancellationToken);
        var texts = await TextsAsync(db, listedReasons, listedComments, cancellationToken);
        return found.ToDictionary(
            f => f.Key,
            f => new ProposalMentions(
                f.Value.Count(m => m.Kind == MemberTextKinds.Argument),
                f.Value.Count(m => m.Kind == MemberTextKinds.Comment),
                f.Value.Take(latest).Where(m => texts.ContainsKey(m.Id))
                    .Select(m => new ProposalMention(m.Kind, m.Id, texts[m.Id].Author, Excerpt(texts[m.Id].Text), m.At)).ToList()));
    }

    private async Task<Dictionary<Guid, (CommentAuthor Author, string Text)>> TextsAsync(
        AppealsDb db, List<Reason> reasons, List<Comment> comments, CancellationToken ct)
    {
        var names = await reads.NamesAsync(reasons.Select(r => r.AuthorUserId), ct);
        var texts = reasons.ToDictionary(r => r.Id, r => (new CommentAuthor(CommentVoices.Person, names.GetValueOrDefault(r.AuthorUserId), null, null, null, null), r.Text));
        var authors = await CommentsService.AuthorsAsync(db, reads, comments, ct);
        foreach (var c in comments)
        {
            texts[c.Id] = (authors[c.Id], c.Text);
        }

        return texts;
    }

    private static string Excerpt(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var excerpt = TextExcerpt.Of(line, ExcerptLength, ExcerptMargin);
        return excerpt.Rest is null ? line : excerpt.Shown + "…";
    }
}
