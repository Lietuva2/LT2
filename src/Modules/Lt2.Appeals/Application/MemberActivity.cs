using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary><see cref="IMemberActivity"/> (design 8.35): reads only, nothing of it is stored or logged.</summary>
internal sealed class MemberActivity(IDbContextFactory<AppealsDb> contexts, AppealReads reads, IPublicProfiles profiles) : IMemberActivity
{
    public async Task<OwnActivityPage> OfMemberAsync(Guid userId, int take, CancellationToken cancellationToken)
    {
        // Of each kind as many of the newest as the page can take, then the newest of them all.
        var wanted = take + 1;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var records = db.BillRecords.AsNoTracking().Shown();
        var sides = await (from p in db.Positions.AsNoTracking()
                           join a in records on p.RecordId equals a.Id
                           where p.UserId == userId
                           orderby p.ChangedAt descending
                           select new { a.BillNumber, p.Side, p.ChangedAt })
            .Take(wanted).ToListAsync(cancellationToken);
        var arguments = await (from r in db.Reasons.AsNoTracking()
                               join a in records on r.RecordId equals a.Id
                               where r.AuthorUserId == userId
                               orderby r.CreatedAt descending, r.Id descending
                               select new { r.Id, a.BillNumber, r.Side, r.Text, r.Status, r.CreatedAt })
            .Take(wanted).ToListAsync(cancellationToken);
        var proposals = await (from s in db.ProposalSupports.AsNoTracking()
                               join a in records on s.RecordId equals a.Id
                               where s.UserId == userId
                               orderby s.CreatedAt descending, s.ProposalId
                               select new { s.ProposalId, a.BillNumber, s.CreatedAt })
            .Take(wanted).ToListAsync(cancellationToken);
        var comments = await CommentsAsync(db, userId, wanted, cancellationToken);

        var items = sides.Select(s => new OwnActivity(OwnActivityKinds.Side, Guid.Empty, s.BillNumber, s.ChangedAt) { Side = s.Side })
            .Concat(arguments.Select(r => new OwnActivity(OwnActivityKinds.Argument, r.Id, r.BillNumber, r.CreatedAt) { Side = r.Side, Text = r.Text, Status = r.Status }))
            .Concat(comments.Select(c => new OwnActivity(OwnActivityKinds.Comment, c.Id, c.BillNumber, c.CreatedAt) { On = c.TargetKind, Voice = c.SpeaksAs, Text = c.Text, Status = c.Status }))
            .Concat(proposals.Select(s => new OwnActivity(OwnActivityKinds.Proposal, s.ProposalId, s.BillNumber, s.CreatedAt)))
            .OrderByDescending(i => i.At)
            .ThenBy(i => i.Kind, StringComparer.Ordinal)
            .ThenByDescending(i => i.Id)
            .Take(wanted)
            .ToList();
        return new OwnActivityPage(await WithCountsAsync(db, items.Take(take).ToList(), cancellationToken), items.Count > take);
    }

    public async Task<IReadOnlyDictionary<Guid, NewsText>> TextsAsync(IReadOnlyCollection<(string Kind, Guid Id)> texts, CancellationToken cancellationToken)
    {
        var found = new Dictionary<Guid, NewsText>();
        if (texts.Count == 0)
        {
            return found;
        }

        List<Guid> Of(string kind) => texts.Where(t => t.Kind == kind).Select(t => t.Id).ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (Of(NewsTargets.Reason) is { Count: > 0 } reasons)
        {
            foreach (var r in await (from r in db.Reasons.AsNoTracking()
                                     join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                                     where reasons.Contains(r.Id) && r.Status == ReasonStatuses.Published
                                     select new { r.Id, r.Text, r.Side }).ToListAsync(cancellationToken))
            {
                found[r.Id] = new NewsText(r.Id, r.Text, r.Side, null);
            }
        }

        if (Of(NewsTargets.Statement) is { Count: > 0 } statements)
        {
            foreach (var s in await db.OrganisationStatements.AsNoTracking().Shown(db.Organisations).Where(s => statements.Contains(s.Id))
                         .Select(s => new { s.Id, s.Text, s.Stance }).ToListAsync(cancellationToken))
            {
                found[s.Id] = new NewsText(s.Id, s.Text, s.Stance, null);
            }
        }

        if (Of(NewsTargets.Response) is { Count: > 0 } responses)
        {
            foreach (var r in await db.MpResponses.AsNoTracking().Where(r => responses.Contains(r.Id) && r.Status == ResponseStatuses.Published)
                         .Select(r => new { r.Id, r.Text, r.Stance }).ToListAsync(cancellationToken))
            {
                found[r.Id] = new NewsText(r.Id, r.Text, r.Stance, null);
            }
        }

        if (Of(NewsTargets.Comment) is { Count: > 0 } comments)
        {
            var shown = await MemberTexts.ShownOfAsync(db, await db.Comments.AsNoTracking().Where(c => comments.Contains(c.Id)).ToListAsync(cancellationToken), cancellationToken);
            var authors = await CommentsService.AuthorsAsync(db, reads, shown, cancellationToken);
            var people = await profiles.ForAccountsAsync(
                shown.Where(c => c.SpeaksAs == CommentVoices.Person && c.AuthorUserId is not null).Select(c => c.AuthorUserId!.Value).Distinct().ToList(), cancellationToken);
            foreach (var c in shown)
            {
                var profile = c.SpeaksAs == CommentVoices.Person && c.AuthorUserId is { } author ? people.GetValueOrDefault(author)?.ProfileId : null;
                found[c.Id] = new NewsText(c.Id, c.Text, null, authors[c.Id] with { ProfileId = profile });
            }
        }

        return found;
    }

    /// <summary>The newest comments the account wrote: the shown ones, and the hidden ones, which only their writer sees.</summary>
    private static async Task<List<Comment>> CommentsAsync(AppealsDb db, Guid userId, int wanted, CancellationToken ct)
    {
        var query = db.Comments.AsNoTracking().Where(c => c.AuthorUserId == userId).OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id);
        var found = new List<Comment>();
        for (var offset = 0; found.Count < wanted; offset += wanted)
        {
            var batch = await query.Skip(offset).Take(wanted).ToListAsync(ct);
            var shown = (await MemberTexts.ShownOfAsync(db, batch, ct)).Select(c => c.Id).ToHashSet();
            var hidden = batch.Where(c => c.Status == CommentStatuses.Hidden).ToList();
            var numbers = hidden.Select(c => c.BillNumber).Distinct().ToList();
            var hiddenBills = numbers.Count == 0
                ? []
                : await db.BillRecords.AsNoTracking().Where(a => numbers.Contains(a.BillNumber) && a.Status == BillRecordStatuses.Rejected).Select(a => a.BillNumber).ToListAsync(ct);
            found.AddRange(batch.Where(c => shown.Contains(c.Id) || (c.Status == CommentStatuses.Hidden && !hiddenBills.Contains(c.BillNumber))));
            if (batch.Count < wanted)
            {
                break;
            }
        }

        return found.Take(wanted).ToList();
    }

    private static async Task<IReadOnlyList<OwnActivity>> WithCountsAsync(AppealsDb db, List<OwnActivity> items, CancellationToken ct)
    {
        var arguments = items.Where(i => i is { Kind: OwnActivityKinds.Argument, Status: ReasonStatuses.Published }).Select(i => i.Id).ToList();
        var comments = items.Where(i => i is { Kind: OwnActivityKinds.Comment, Status: CommentStatuses.Published }).Select(i => i.Id).ToList();
        var marks = await AppealReads.EndorsementCountsAsync(db, arguments, ct);
        var under = arguments.Count == 0
            ? []
            : await db.Comments.AsNoTracking().Where(c => c.TargetKind == CommentKinds.Reason && arguments.Contains(c.TargetId) && c.Status == CommentStatuses.Published)
                .GroupBy(c => c.TargetId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var agreed = comments.Count == 0
            ? []
            : await db.CommentAgreements.AsNoTracking().Where(a => comments.Contains(a.CommentId))
                .GroupBy(a => a.CommentId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return items.Select(i => i with
        {
            Marks = marks.TryGetValue(i.Id, out var m) ? m : agreed.GetValueOrDefault(i.Id),
            Comments = under.GetValueOrDefault(i.Id),
        }).ToList();
    }
}
