using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary><see cref="IMemberActivity"/> (design 8.35): reads only, nothing of it is stored or logged.</summary>
internal sealed class MemberActivity(IDbContextFactory<AppealsDb> contexts, AppealReads reads, OrganisationReads bills, IPublicProfiles profiles, IParticipants participants) : IMemberActivity
{
    public async Task<OwnActivityPage> OfMemberAsync(Guid userId, int take, CancellationToken cancellationToken)
    {
        // Which bills come first depends on everything the member did, so all of it is read without its texts; then the texts of what is shown.
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var records = db.BillRecords.AsNoTracking().Shown();
        var sides = await (from p in db.Positions.AsNoTracking()
                           join a in records on p.RecordId equals a.Id
                           where p.UserId == userId
                           select new { a.BillNumber, p.Side, p.ChangedAt })
            .ToListAsync(cancellationToken);
        var arguments = await (from r in db.Reasons.AsNoTracking()
                               join a in records on r.RecordId equals a.Id
                               where r.AuthorUserId == userId
                               select new { r.Id, a.BillNumber, r.Side, r.Status, r.CreatedAt })
            .ToListAsync(cancellationToken);
        var proposals = await (from s in db.ProposalSupports.AsNoTracking()
                               join a in records on s.RecordId equals a.Id
                               where s.UserId == userId
                               select new { s.ProposalId, a.BillNumber, s.CreatedAt })
            .ToListAsync(cancellationToken);
        var comments = await CommentsAsync(db, userId, cancellationToken);

        var (bills, more) = BillFeed.Of(
            sides.Select(s => new OwnActivity(OwnActivityKinds.Side, Guid.Empty, s.BillNumber, s.ChangedAt) { Side = s.Side })
                .Concat(arguments.Select(r => new OwnActivity(OwnActivityKinds.Argument, r.Id, r.BillNumber, r.CreatedAt) { Side = r.Side, Status = r.Status }))
                .Concat(comments.Select(c => new OwnActivity(OwnActivityKinds.Comment, c.Id, c.BillNumber, c.CreatedAt) { On = c.TargetKind, OnId = c.TargetId, Voice = c.SpeaksAs, Status = c.Status }))
                .Concat(proposals.Select(s => new OwnActivity(OwnActivityKinds.Proposal, s.ProposalId, s.BillNumber, s.CreatedAt)))
                .OrderByDescending(i => i.At)
                .ThenBy(i => i.Kind, StringComparer.Ordinal)
                .ThenByDescending(i => i.Id),
            i => i.BillNumber, take);
        var told = (await WithTextsAsync(db, bills.SelectMany(b => b.Items).ToList(), cancellationToken)).ToLookup(i => i.BillNumber, StringComparer.OrdinalIgnoreCase);
        return new OwnActivityPage(bills.Select(b => b with { Items = told[b.BillNumber].ToList() }).ToList(), more);
    }

    public async Task<IReadOnlyDictionary<Guid, NewsText>> TextsAsync(Guid reader, IReadOnlyCollection<(string Kind, Guid Id)> texts, CancellationToken cancellationToken)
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
            var shown = await (from r in db.Reasons.AsNoTracking()
                               join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                               where reasons.Contains(r.Id) && r.Status == ReasonStatuses.Published
                               select new { r.Id, r.Text, r.Side, r.AuthorUserId }).ToListAsync(cancellationToken);
            var names = await reads.ShownNamesAsync(shown.Select(r => r.AuthorUserId), cancellationToken);
            var people = await reads.ProfilesAsync(shown.Select(r => r.AuthorUserId), cancellationToken);
            foreach (var r in shown)
            {
                var name = names.GetValueOrDefault(r.AuthorUserId);
                found[r.Id] = new NewsText(
                    r.Id, r.Text, r.Side,
                    new CommentAuthor(CommentVoices.Person, name?.Name, null, null, null, null) { NameConfirmed = name?.Confirmed == true, ProfileId = people.GetValueOrDefault(r.AuthorUserId)?.ProfileId },
                    CommentKinds.Reason, r.Id);
            }
        }

        if (Of(NewsTargets.Statement) is { Count: > 0 } statements)
        {
            foreach (var s in await db.OrganisationStatements.AsNoTracking().Shown(db.Organisations).Where(s => statements.Contains(s.Id))
                         .Select(s => new { s.Id, s.Text, s.Stance }).ToListAsync(cancellationToken))
            {
                found[s.Id] = new NewsText(s.Id, s.Text, s.Stance, null, CommentKinds.Statement, s.Id);
            }
        }

        if (Of(NewsTargets.Response) is { Count: > 0 } responses)
        {
            foreach (var r in await db.MpResponses.AsNoTracking().Where(r => responses.Contains(r.Id) && r.Status == ResponseStatuses.Published)
                         .Select(r => new { r.Id, r.Text, r.Stance }).ToListAsync(cancellationToken))
            {
                found[r.Id] = new NewsText(r.Id, r.Text, r.Stance, null, CommentKinds.Response, r.Id);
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
                found[c.Id] = new NewsText(c.Id, c.Text, null, authors[c.Id] with { ProfileId = profile }, c.TargetKind, c.TargetId);
            }
        }

        return await WithMarksAsync(db, reader, found, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, string>?> SidesAsync(Guid reader, IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        if (await participants.FindAsync(reader, cancellationToken) is not { IsMpAccount: false })
        {
            return null;
        }

        if (billNumbers.Count == 0)
        {
            return new Dictionary<string, string>();
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from p in db.Positions.AsNoTracking()
                      join a in db.BillRecords.AsNoTracking().Shown() on p.RecordId equals a.Id
                      where p.UserId == reader && billNumbers.Contains(a.BillNumber)
                      select new { a.BillNumber, p.Side })
            .ToDictionaryAsync(p => p.BillNumber, p => p.Side, StringComparer.OrdinalIgnoreCase, cancellationToken);
    }

    /// <summary>The texts with their numbers and the reader's own marks (design 8.35.3), read for all of them at once.</summary>
    private async Task<IReadOnlyDictionary<Guid, NewsText>> WithMarksAsync(AppealsDb db, Guid reader, Dictionary<Guid, NewsText> texts, CancellationToken ct)
    {
        var arguments = texts.Values.Where(IsArgument).Select(t => t.Id).ToList();
        var comments = texts.Values.Where(t => t.OnId != t.Id).Select(t => t.Id).ToList();
        var under = await CommentCountsAsync(db, texts.Values.Select(t => t.OnId).Distinct().ToList(), ct);
        var counted = await AppealReads.EndorsementCountsAsync(db, arguments, ct);
        var agreed = await AgreementCountsAsync(db, comments, ct);
        var mayMark = (await participants.FindAsync(reader, ct)) is { IsMpAccount: false };
        var own = new Dictionary<Guid, ReaderMark>();
        // What the server would refuse is not offered: a mark on a bill the Seimas finished, or under a text whose comments are only read.
        var open = mayMark
            ? (await bills.BillsAsync(db, await NumbersAsync(db, arguments, comments, ct), ct)).Where(b => b.Value.Open).Select(b => b.Key).ToList()
            : [];
        if (open.Count > 0 && arguments.Count > 0)
        {
            foreach (var m in await (from r in db.Reasons.AsNoTracking()
                                     join a in db.BillRecords.AsNoTracking() on r.RecordId equals a.Id
                                     where arguments.Contains(r.Id) && open.Contains(a.BillNumber) && r.AuthorUserId != reader
                                     select new
                                     {
                                         r.Id,
                                         Given = db.Endorsements.Any(e => e.ReasonId == r.Id && e.UserId == reader),
                                         Argued = r.Side,
                                         Asked = db.Positions.Where(p => p.RecordId == r.RecordId && p.UserId == reader).Select(p => p.Side).FirstOrDefault(),
                                     }).ToListAsync(ct))
            {
                own[m.Id] = new ReaderMark(m.Given, m.Given && m.Asked == m.Argued, m.Asked);
            }
        }

        if (open.Count > 0 && comments.Count > 0)
        {
            var targets = await CommentTargets.ReadManyAsync(
                db, texts.Values.Where(t => t.OnId != t.Id).Select(t => (t.On, t.OnId)).Distinct(), ct);
            var writable = targets.Where(t => t.Value.Writable).Select(t => t.Key.Id).ToList();
            foreach (var m in await (from c in db.Comments.AsNoTracking()
                                     where comments.Contains(c.Id) && writable.Contains(c.TargetId) && open.Contains(c.BillNumber) && c.AuthorUserId != reader
                                     select new { c.Id, Given = db.CommentAgreements.Any(g => g.CommentId == c.Id && g.UserId == reader) }).ToListAsync(ct))
            {
                own[m.Id] = new ReaderMark(m.Given, m.Given, null);
            }
        }

        return texts.ToDictionary(t => t.Key, t => t.Value with
        {
            Comments = under.GetValueOrDefault(t.Value.OnId),
            Marks = IsArgument(t.Value) ? counted.GetValueOrDefault(t.Key) : agreed.GetValueOrDefault(t.Key),
            Mark = own.GetValueOrDefault(t.Key),
        });
    }

    /// <summary>The bills the given arguments and comments are on.</summary>
    private static Task<List<string>> NumbersAsync(AppealsDb db, List<Guid> arguments, List<Guid> comments, CancellationToken ct) =>
        (from r in db.Reasons.AsNoTracking()
         join a in db.BillRecords.AsNoTracking() on r.RecordId equals a.Id
         where arguments.Contains(r.Id)
         select a.BillNumber)
        .Union(db.Comments.AsNoTracking().Where(c => comments.Contains(c.Id)).Select(c => c.BillNumber))
        .ToListAsync(ct);

    private static bool IsArgument(NewsText text) => text.On == CommentKinds.Reason && text.OnId == text.Id;

    /// <summary>The shown comments under each of the given texts.</summary>
    private static async Task<Dictionary<Guid, int>> CommentCountsAsync(AppealsDb db, List<Guid> targets, CancellationToken ct) =>
        targets.Count == 0
            ? []
            : await db.Comments.AsNoTracking().Where(c => targets.Contains(c.TargetId) && c.Status == CommentStatuses.Published)
                .GroupBy(c => c.TargetId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

    private static async Task<Dictionary<Guid, int>> AgreementCountsAsync(AppealsDb db, List<Guid> comments, CancellationToken ct) =>
        comments.Count == 0
            ? []
            : await db.CommentAgreements.AsNoTracking().Where(a => comments.Contains(a.CommentId))
                .GroupBy(a => a.CommentId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

    /// <summary>The comments the account wrote, without their texts: the shown ones, and the hidden ones, which only their writer sees.</summary>
    private static async Task<List<Comment>> CommentsAsync(AppealsDb db, Guid userId, CancellationToken ct)
    {
        var all = await db.Comments.AsNoTracking().Where(c => c.AuthorUserId == userId)
            .Select(c => new Comment { Id = c.Id, BillNumber = c.BillNumber, TargetKind = c.TargetKind, TargetId = c.TargetId, SpeaksAs = c.SpeaksAs, Status = c.Status, CreatedAt = c.CreatedAt })
            .ToListAsync(ct);
        var shown = (await MemberTexts.ShownOfAsync(db, all, ct)).Select(c => c.Id).ToHashSet();
        var numbers = all.Where(c => c.Status == CommentStatuses.Hidden).Select(c => c.BillNumber).Distinct().ToList();
        var hiddenBills = numbers.Count == 0
            ? []
            : await db.BillRecords.AsNoTracking().Where(a => numbers.Contains(a.BillNumber) && a.Status == BillRecordStatuses.Rejected).Select(a => a.BillNumber).ToListAsync(ct);
        return all.Where(c => shown.Contains(c.Id) || (c.Status == CommentStatuses.Hidden && !hiddenBills.Contains(c.BillNumber))).ToList();
    }

    /// <summary>The texts of the arguments and comments, and the numbers of the published ones.</summary>
    private static async Task<IReadOnlyList<OwnActivity>> WithTextsAsync(AppealsDb db, List<OwnActivity> items, CancellationToken ct)
    {
        List<Guid> Of(string kind) => items.Where(i => i.Kind == kind).Select(i => i.Id).ToList();
        var (written, said) = (Of(OwnActivityKinds.Argument), Of(OwnActivityKinds.Comment));
        var texts = written.Count == 0
            ? []
            : await db.Reasons.AsNoTracking().Where(r => written.Contains(r.Id)).Select(r => new { r.Id, r.Text }).ToDictionaryAsync(r => r.Id, r => r.Text, ct);
        foreach (var c in said.Count == 0 ? [] : await db.Comments.AsNoTracking().Where(c => said.Contains(c.Id)).Select(c => new { c.Id, c.Text }).ToListAsync(ct))
        {
            texts[c.Id] = c.Text;
        }

        var arguments = items.Where(i => i is { Kind: OwnActivityKinds.Argument, Status: ReasonStatuses.Published }).ToList();
        var comments = items.Where(i => i is { Kind: OwnActivityKinds.Comment, Status: CommentStatuses.Published }).ToList();
        var marks = await AppealReads.EndorsementCountsAsync(db, arguments.Select(i => i.Id).ToList(), ct);
        var agreed = await AgreementCountsAsync(db, comments.Select(i => i.Id).ToList(), ct);
        var under = await CommentCountsAsync(db, arguments.Select(i => i.Id).Concat(comments.Select(i => i.OnId)).Distinct().ToList(), ct);
        return items.Select(i => i with
        {
            Text = texts.GetValueOrDefault(i.Id),
            Marks = marks.TryGetValue(i.Id, out var m) ? m : agreed.GetValueOrDefault(i.Id),
            Comments = under.GetValueOrDefault(i.Kind == OwnActivityKinds.Comment ? i.OnId : i.Id),
        }).ToList();
    }
}
