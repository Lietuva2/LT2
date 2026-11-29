using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// Where comments' targets stand (design 8.23.3, 8.23.7), read for every caller in one query per kind however many targets
/// are asked for: the threads of a bill's page, a comment's place, the moderators' comment queue, the bill's news, a member's
/// public texts and the follow job's comments on arguments. Whether a target is shown and takes comments is decided by
/// <see cref="CommentRules.Target"/> alone; this reads only what it needs. An unknown target is missing from the answer.
/// </summary>
internal static class CommentTargets
{
    /// <summary>The given targets of one kind, by id.</summary>
    public static async Task<Dictionary<Guid, CommentTarget>> ReadAsync(AppealsDb db, string kind, IReadOnlyCollection<Guid> targetIds, CancellationToken ct)
    {
        var ids = targetIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        switch (kind)
        {
            case CommentKinds.Reason:
                var reasons = await (from r in db.Reasons.AsNoTracking()
                                     join a in db.BillRecords.AsNoTracking() on r.RecordId equals a.Id
                                     where ids.Contains(r.Id)
                                     select new { r.Id, r.Status, r.Text, r.AuthorUserId, a.BillNumber, RecordStatus = a.Status })
                    .ToListAsync(ct);
                return reasons.ToDictionary(
                    r => r.Id,
                    r => new CommentTarget(r.BillNumber, CommentRules.Target(kind, r.Status, r.RecordStatus), null, null, null, r.Text, r.AuthorUserId));
            case CommentKinds.Statement:
                var statements = await (from s in db.OrganisationStatements.AsNoTracking()
                                        join o in db.Organisations.AsNoTracking() on s.OrganisationId equals o.Id
                                        where ids.Contains(s.Id)
                                        select new { s.Id, s.Status, s.Text, s.BillNumber, s.OrganisationId, OrganisationStatus = o.Status, OrganisationName = o.Name })
                    .ToListAsync(ct);
                return statements.ToDictionary(
                    s => s.Id,
                    s => new CommentTarget(
                        s.BillNumber, CommentRules.Target(kind, s.Status, s.OrganisationStatus), s.OrganisationId, s.OrganisationName, null, s.Text, null));
            case CommentKinds.Response:
                var responses = await db.MpResponses.AsNoTracking()
                    .Where(r => ids.Contains(r.Id))
                    .Select(r => new { r.Id, r.Status, r.Text, r.BillNumber, r.SeimasPersonId })
                    .ToListAsync(ct);

                return responses.ToDictionary(
                    r => r.Id,
                    r => new CommentTarget(
                        r.BillNumber, CommentRules.Target(kind, r.Status, null), null, null, r.SeimasPersonId, r.Status == ResponseStatuses.Published ? r.Text : null, null));
            default:
                return [];
        }
    }

    /// <summary>One target, or null when it is unknown.</summary>
    public static async Task<CommentTarget?> ReadOneAsync(AppealsDb db, string kind, Guid targetId, CancellationToken ct) =>
        (await ReadAsync(db, kind, [targetId], ct)).GetValueOrDefault(targetId);

    /// <summary>Targets of any kinds, by kind and id: one query per kind asked for.</summary>
    public static async Task<Dictionary<(string Kind, Guid Id), CommentTarget>> ReadManyAsync(
        AppealsDb db, IEnumerable<(string Kind, Guid Id)> targets, CancellationToken ct)
    {
        var found = new Dictionary<(string Kind, Guid Id), CommentTarget>();
        foreach (var group in targets.GroupBy(t => t.Kind, StringComparer.Ordinal))
        {
            foreach (var (id, target) in await ReadAsync(db, group.Key, group.Select(t => t.Id).ToList(), ct))
            {
                found[(group.Key, id)] = target;
            }
        }

        return found;
    }
}

/// <summary>
/// Where a comment's target stands (design 8.23.3, 8.23.7): the bill it is on, whether it is shown and takes comments
/// (<see cref="CommentRules.Target"/>), and for a statement or a response whose it is.
/// </summary>
/// <param name="Text">The target's text as the moderators' queue shows it beside the comment: none for a withdrawn response.</param>
/// <param name="ReasonAuthorUserId">For an argument, its author (whose name the moderators' queue shows).</param>
internal sealed record CommentTarget(
    string BillNumber, TargetVisibility Visibility, Guid? OrganisationId, string? OrganisationName, long? SeimasPersonId, string? Text, Guid? ReasonAuthorUserId)
{
    /// <summary>The target is shown, so its comments are.</summary>
    public bool Shown => Visibility.Shown;

    /// <summary>The target takes new comments (a withdrawn response does not).</summary>
    public bool Writable => Visibility.Writable;
}
