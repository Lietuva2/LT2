using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// <see cref="IBillNews"/> (design 8.11.8): the texts a bill's page shows that were made public or changed after a member's last
/// visit, by the rule of <see cref="NewsRules"/>: published arguments on a record that is open or closed, organisations'
/// statements shown on the page, published MPs' responses, and published comments under a shown target; nothing on a bill
/// whose record is hidden; never the member's own, nor what stood on their screen since (8.35.4). The same reads serve the marks on one bill and the counts in the member's
/// lists, in a fixed number of queries whatever the number of bills. Nothing here is stored or logged.
/// </summary>
internal sealed class BillNewsReads(IDbContextFactory<AppealsDb> contexts, IMpLinks links) : IBillNews
{
    public async Task<BillNews> OnBillAsync(Guid userId, string billNumber, DateTimeOffset since, SeenTexts seen, CancellationToken cancellationToken)
    {
        var number = AppealReads.NormaliseBillNumber(billNumber);
        var items = await ReadAsync(userId, new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal) { [number] = since }, seen, cancellationToken);
        return new BillNews(
            items.Where(i => i.Kind == CommentKinds.Reason).Select(i => i.Id).ToList(),
            items.Where(i => i.Kind == Kinds.Comment).Select(i => new NewComment(i.Id, i.TargetKind!, i.TargetId!.Value)).ToList(),
            items.Where(i => i.Kind == CommentKinds.Statement).Select(i => i.Id).ToList(),
            items.Where(i => i.Kind == CommentKinds.Response).Select(i => i.Id).ToList())
        {
            Revisions = items.Where(i => i.Revision is not null).ToDictionary(i => i.Id, i => i.Revision!.Value),
        };
    }

    public async Task<IReadOnlyDictionary<Guid, Guid>> RevisionsAsync(IReadOnlyCollection<(string Kind, Guid Id)> texts, CancellationToken cancellationToken)
    {
        var byKind = texts.ToLookup(t => t.Kind, t => t.Id);
        List<Edit> edits = [];
        if (texts.Count == 0)
        {
            return new Dictionary<Guid, Guid>();
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (byKind[NewsTargets.Reason].Distinct().ToList() is { Count: > 0 } reasons)
        {
            edits.AddRange(await db.Reasons.AsNoTracking().Where(r => reasons.Contains(r.Id) && r.EditedAt != null)
                .Select(r => new Edit(r.Id, r.FirstPublicAt ?? r.CreatedAt, r.EditedAt)).ToListAsync(cancellationToken));
        }

        if (byKind[NewsTargets.Comment].Distinct().ToList() is { Count: > 0 } comments)
        {
            edits.AddRange(await db.Comments.AsNoTracking().Where(c => comments.Contains(c.Id) && c.EditedAt != null)
                .Select(c => new Edit(c.Id, c.CreatedAt, c.EditedAt)).ToListAsync(cancellationToken));
        }

        if (byKind[NewsTargets.Statement].Distinct().ToList() is { Count: > 0 } statements)
        {
            edits.AddRange(await db.OrganisationStatements.AsNoTracking().Where(s => statements.Contains(s.Id) && s.EditedAt != null)
                .Select(s => new Edit(s.Id, s.FirstPublicAt ?? s.PublishedAt, s.EditedAt)).ToListAsync(cancellationToken));
        }

        if (byKind[NewsTargets.Response].Distinct().ToList() is { Count: > 0 } responses)
        {
            edits.AddRange(await db.MpResponses.AsNoTracking().Where(r => responses.Contains(r.Id) && r.EditedAt != null)
                .Select(r => new Edit(r.Id, r.PublishedAt, r.EditedAt)).ToListAsync(cancellationToken));
        }

        return edits.Select(e => (e.Id, Revision: SeenTexts.RevisionOf(e.Id, e.PublicAt, e.EditedAt))).Where(e => e.Revision is not null).ToDictionary(e => e.Id, e => e.Revision!.Value);
    }

    public async Task<IReadOnlyDictionary<string, BillNewsCounts>> CountsAsync(Guid userId, IReadOnlyDictionary<string, DateTimeOffset> since, SeenTexts seen, CancellationToken cancellationToken)
    {
        var moments = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        foreach (var (number, at) in since)
        {
            moments[AppealReads.NormaliseBillNumber(number)] = at;
        }

        var items = await ReadAsync(userId, moments, seen, cancellationToken);
        return items.GroupBy(i => i.BillNumber, StringComparer.Ordinal).ToDictionary(
            g => g.Key,
            g => new BillNewsCounts(
                g.Count(i => i.Kind == CommentKinds.Reason),
                g.Count(i => i.Kind == Kinds.Comment),
                g.Count(i => i.Kind == CommentKinds.Statement),
                g.Count(i => i.Kind == CommentKinds.Response)),
            StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<PublishedArgument>> ArgumentsAsync(
        IReadOnlyCollection<string> billNumbers, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        if (billNumbers.Count == 0)
        {
            return [];
        }

        var numbers = billNumbers.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (
                from r in db.Reasons.AsNoTracking()
                join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                where r.Status == ReasonStatuses.Published && numbers.Contains(a.BillNumber)
                      && (r.FirstPublicAt ?? r.CreatedAt) > since && (r.FirstPublicAt ?? r.CreatedAt) <= until
                select new PublishedArgument(r.Id, a.BillNumber, r.FirstPublicAt ?? r.CreatedAt, r.AuthorUserId))
            .ToListAsync(cancellationToken);
    }

    /// <summary>The new texts on the bills, each since its own moment, the member's own left out.</summary>
    private async Task<List<Item>> ReadAsync(Guid userId, IReadOnlyDictionary<string, DateTimeOffset> since, SeenTexts seen, CancellationToken ct)
    {
        if (since.Count == 0)
        {
            return [];
        }

        var numbers = since.Keys.ToList();
        var earliest = since.Values.Min();
        await using var db = await contexts.CreateDbContextAsync(ct);
        var hiddenBills = (await db.BillRecords.AsNoTracking()
                .Where(a => numbers.Contains(a.BillNumber) && a.Status == BillRecordStatuses.Rejected)
                .Select(a => a.BillNumber).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var represented = (await db.OrganisationRepresentatives.AsNoTracking()
                .Where(r => r.UserId == userId && r.EndedAt == null).Select(r => r.OrganisationId).ToListAsync(ct))
            .ToHashSet();
        long? speaksFor = (await links.SpeaksForAsync([userId], ct)).TryGetValue(userId, out var person) ? person : null;

        // Candidates after the earliest moment, then each bill's own moment and the member's own texts, in memory.
        var reasons = await (
                from r in db.Reasons.AsNoTracking()
                join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                where r.Status == ReasonStatuses.Published
                      && numbers.Contains(a.BillNumber) && ((r.FirstPublicAt ?? r.CreatedAt) > earliest || r.EditedAt > earliest)
                select new { r.Id, a.BillNumber, At = r.FirstPublicAt ?? r.CreatedAt, r.EditedAt, r.AuthorUserId })
            .ToListAsync(ct);
        var statements = await db.OrganisationStatements.AsNoTracking().Shown(db.Organisations)
            .Where(s => numbers.Contains(s.BillNumber) && ((s.FirstPublicAt ?? s.PublishedAt) > earliest || s.EditedAt > earliest))
            .Select(s => new { s.Id, s.BillNumber, At = s.FirstPublicAt ?? s.PublishedAt, s.EditedAt, s.OrganisationId, s.WrittenByUserId })
            .ToListAsync(ct);
        var responses = await db.MpResponses.AsNoTracking()
            .Where(r => r.Status == ResponseStatuses.Published && numbers.Contains(r.BillNumber) && (r.PublishedAt > earliest || r.EditedAt > earliest))
            .Select(r => new { r.Id, r.BillNumber, r.PublishedAt, r.EditedAt, r.SeimasPersonId, r.WrittenByUserId })
            .ToListAsync(ct);
        var comments = await db.Comments.AsNoTracking()
            .Where(c => c.Status == CommentStatuses.Published && numbers.Contains(c.BillNumber) && (c.CreatedAt > earliest || c.EditedAt > earliest))
            .Select(c => new { c.Id, c.BillNumber, c.CreatedAt, c.EditedAt, c.TargetKind, c.TargetId, c.AuthorUserId, c.OrganisationId, c.SeimasPersonId })
            .ToListAsync(ct);
        var shownTargets = await ShownTargetsAsync(db, comments.Select(c => (c.TargetKind, c.TargetId)).ToList(), ct);

        bool New(Guid id, string bill, DateTimeOffset at, DateTimeOffset? changed, bool own) =>
            !hiddenBills.Contains(bill) && since.TryGetValue(bill, out var from) && NewsRules.IsNew(at, changed, from, own)
            && !seen.Has(id, SeenTexts.RevisionOf(id, at, changed));

        var items = new List<Item>();
        items.AddRange(reasons.Where(r => New(r.Id, r.BillNumber, r.At, r.EditedAt, r.AuthorUserId == userId))
            .Select(r => new Item(CommentKinds.Reason, r.Id, r.BillNumber, null, null, SeenTexts.RevisionOf(r.Id, r.At, r.EditedAt))));
        items.AddRange(statements.Where(s => New(s.Id, s.BillNumber, s.At, s.EditedAt, NewsRules.OwnStatement(s.WrittenByUserId, s.OrganisationId, userId, represented)))
            .Select(s => new Item(CommentKinds.Statement, s.Id, s.BillNumber, null, null, SeenTexts.RevisionOf(s.Id, s.At, s.EditedAt))));
        items.AddRange(responses.Where(r => New(r.Id, r.BillNumber, r.PublishedAt, r.EditedAt, NewsRules.OwnResponse(r.WrittenByUserId, r.SeimasPersonId, userId, speaksFor)))
            .Select(r => new Item(CommentKinds.Response, r.Id, r.BillNumber, null, null, SeenTexts.RevisionOf(r.Id, r.PublishedAt, r.EditedAt))));
        items.AddRange(comments
            .Where(c => shownTargets.Contains(c.TargetId)
                        && New(c.Id, c.BillNumber, c.CreatedAt, c.EditedAt, NewsRules.OwnComment(c.AuthorUserId, c.OrganisationId, c.SeimasPersonId, userId, represented, speaksFor)))
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new Item(Kinds.Comment, c.Id, c.BillNumber, c.TargetKind, c.TargetId, SeenTexts.RevisionOf(c.Id, c.CreatedAt, c.EditedAt))));
        return items;
    }

    /// <summary>
    /// Of the comments' targets, those the bill's page shows, so their comments are shown (design 8.23.7,
    /// <see cref="CommentRules.Target"/>).
    /// </summary>
    private static async Task<HashSet<Guid>> ShownTargetsAsync(AppealsDb db, IReadOnlyList<(string Kind, Guid Id)> targets, CancellationToken ct) =>
        (await CommentTargets.ReadManyAsync(db, targets, ct)).Where(t => t.Value.Shown).Select(t => t.Key.Id).ToHashSet();

    private static class Kinds
    {
        public const string Comment = "comment";
    }

    /// <summary>A new text: its kind (<c>reason</c>, <c>statement</c>, <c>response</c>, <c>comment</c>), a comment's target, and the code of what it says now when it was edited.</summary>
    private sealed record Item(string Kind, Guid Id, string BillNumber, string? TargetKind, Guid? TargetId, Guid? Revision);

    private sealed record Edit(Guid Id, DateTimeOffset PublicAt, DateTimeOffset? EditedAt);
}
