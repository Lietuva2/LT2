using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// <see cref="IMpTags"/> (design 8.36): published arguments on a record that is not hidden, and published comments whose text under
/// discussion is shown (8.23.7). An edit keeps a text's own time.
/// </summary>
internal sealed class MpTagReads(IDbContextFactory<AppealsDb> contexts, IBillInitiators initiators, IBillProposals proposals) : IMpTags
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

    /// <summary>A shown text as it is counted; <paramref name="InNameOf"/>: the MP whose own comment it is, to whom it is not counted.</summary>
    private sealed record Counted(string BillNumber, DateTimeOffset At, long[] MpIds, Guid[] ProposalIds, long? InNameOf);
}
