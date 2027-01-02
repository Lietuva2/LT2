using System.Linq.Expressions;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// <see cref="IMpTags"/> and <see cref="IMemberTags"/> (design 8.36): published arguments on a record that is not hidden, and published comments whose text under
/// discussion is shown (8.23.7). An edit keeps a text's own time.
/// </summary>
internal sealed class MpTagReads(IDbContextFactory<AppealsDb> contexts, IBillInitiators initiators, IBillProposals proposals) : IMpTags, IMemberTags
{
    public async Task<IReadOnlyList<MpTag>> OfMpAsync(long seimasPersonId, Guid reader, DateTimeOffset since, CancellationToken cancellationToken) =>
        (await ShownAsync(r => r.MpIds.Contains(seimasPersonId), c => c.MpIds.Contains(seimasPersonId), reader, seimasPersonId, since, cancellationToken))
            .Select(t => new MpTag(t.Id, t.Kind, t.BillNumber, t.At)).ToList();

    public async Task<IReadOnlyList<MemberTag>> OfProfileAsync(string profileId, Guid reader, long? speaksFor, DateTimeOffset since, CancellationToken cancellationToken) =>
        (await ShownAsync(r => r.ProfileIds.Contains(profileId), c => c.ProfileIds.Contains(profileId), reader, speaksFor, since, cancellationToken))
            .Select(t => new MemberTag(t.Id, t.Kind, t.BillNumber, t.At)).ToList();

    /// <summary>
    /// The shown texts that are not the reader's own: nothing the account wrote, as a person, an organisation or an MP, and no comment in the name of the MP it
    /// speaks for, whoever of the office wrote it. The writer behind a name stays in this query.
    /// </summary>
    private async Task<IEnumerable<Shown>> ShownAsync(
        Expression<Func<Reason, bool>> ofReasons, Expression<Func<Comment, bool>> ofComments, Guid reader, long? speaksFor, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var reasons = await (from r in db.Reasons.AsNoTracking().Where(ofReasons)
                             join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                             where r.Status == ReasonStatuses.Published && r.AuthorUserId != reader && (r.FirstPublicAt ?? r.CreatedAt) >= since
                             select new Shown(r.Id, MemberTextKinds.Argument, a.BillNumber, r.FirstPublicAt ?? r.CreatedAt))
            .ToListAsync(cancellationToken);
        var comments = await MemberTexts.ShownOfAsync(
            db,
            await db.Comments.AsNoTracking().Where(ofComments)
                .Where(c => c.Status == CommentStatuses.Published && c.CreatedAt >= since
                    && (c.AuthorUserId == null || c.AuthorUserId != reader) && (c.SeimasPersonId == null || c.SeimasPersonId != speaksFor))
                .ToListAsync(cancellationToken),
            cancellationToken);
        return reasons.Concat(comments.Select(c => new Shown(c.Id, MemberTextKinds.Comment, c.BillNumber, c.CreatedAt)))
            .OrderByDescending(t => t.At).ThenByDescending(t => t.Id);
    }

    public async Task<IReadOnlyDictionary<MpTextsSince, MpTextCounts>> CountsAsync(
        IReadOnlyCollection<MpTextsSince> mps, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var counts = new Dictionary<MpTextsSince, MpTextCounts>();
        if (mps.Count == 0)
        {
            return counts;
        }

        var since = mps.Min(m => m.Since).ToUniversalTime();
        var end = until.ToUniversalTime();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var texts = await (from r in db.Reasons.AsNoTracking()
                           join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                           where r.Status == ReasonStatuses.Published && (r.FirstPublicAt ?? r.CreatedAt) >= since && (r.FirstPublicAt ?? r.CreatedAt) < end
                           select new Counted(a.BillNumber, r.FirstPublicAt ?? r.CreatedAt, r.MpIds, r.ProposalIds, null))
            .ToListAsync(cancellationToken);
        var comments = await MemberTexts.ShownOfAsync(
            db,
            await db.Comments.AsNoTracking().Where(c => c.Status == CommentStatuses.Published && c.CreatedAt >= since && c.CreatedAt < end).ToListAsync(cancellationToken),
            cancellationToken);
        texts.AddRange(comments.Select(c => new Counted(c.BillNumber, c.CreatedAt, c.MpIds, c.ProposalIds, c.SeimasPersonId)));
        var ofBills = await initiators.OfBillsAsync(texts.Select(t => t.BillNumber).Distinct().ToList(), cancellationToken);
        var ofProposals = await proposals.MpsOfAsync(texts.SelectMany(t => t.ProposalIds).Distinct().ToList(), cancellationToken);

        // Each text goes to the few MPs it concerns, so the work does not grow with the texts times the MPs.
        var asked = mps.Distinct().ToLookup(m => m.SeimasPersonId);
        foreach (var text in texts)
        {
            var own = (ofBills.GetValueOrDefault(text.BillNumber) ?? []).Concat(text.ProposalIds.SelectMany(p => ofProposals.GetValueOrDefault(p) ?? [])).ToHashSet();
            foreach (var mp in text.MpIds.Union(own).Where(mp => mp != text.InNameOf))
            {
                foreach (var key in asked[mp].Where(k => text.At >= k.Since))
                {
                    var before = counts.GetValueOrDefault(key);
                    counts[key] = new MpTextCounts(before.Mentioning + (text.MpIds.Contains(mp) ? 1 : 0), before.OnOwn + (own.Contains(mp) ? 1 : 0));
                }
            }
        }

        return counts;
    }

    private sealed record Shown(Guid Id, string Kind, string BillNumber, DateTimeOffset At);

    /// <summary>A shown text as it is counted; <paramref name="InNameOf"/>: the MP whose own comment it is, to whom it is not counted.</summary>
    private sealed record Counted(string BillNumber, DateTimeOffset At, long[] MpIds, Guid[] ProposalIds, long? InNameOf);
}
