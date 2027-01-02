using System.Globalization;
using System.Text.Json;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Lt2.Parliament.Application;

/// <summary>
/// <see cref="IDebateSummaries"/> (design 8.29.2, 8.29.4): a debate's summaries saved or removed under the agenda item's row
/// lock, the audit entry in the same transaction; and the moderators' "Kalbos be santraukų".
/// </summary>
internal sealed class DebateWrites(IDbContextFactory<ParliamentDb> contexts, IBillCatalogue bills, IAuditLog audit, TimeProvider clock) : IDebateSummaries
{
    /// <summary>The sitting's page on lrs.lt, which links its "Stenograma" (design 8.29.4).</summary>
    internal const string SittingPage = "https://www.lrs.lt/sip/portal.show?p_r=35727&p_k=1&p_a=sale_fakt_pos&p_fakt_pos_id=";

    private static readonly Error VoteNotFound = Error.NotFound("vote.not-found");
    private static readonly Error NoDebate = Error.NotFound("debate.none");

    public async Task<Result<DebateModerationState>> StateAsync(long voteId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var row = await VoteItemAsync(db, voteId, cancellationToken);
        if (row is null)
        {
            return VoteNotFound;
        }

        var debate = await ParliamentQueries.DebateAsync(db, row.Value.ItemId, voteId, cancellationToken);
        return debate is null
            ? NoDebate
            : new DebateModerationState(voteId, row.Value.ItemId, SittingPage + row.Value.SittingId.ToString(CultureInfo.InvariantCulture), debate);
    }

    public Task<Result<Unit>> SaveAsync(
        long voteId, string? stenogramUrl, IReadOnlyList<DebateSpeakerSummary> speakers, bool writtenByAi, StaffActor? moderator, CancellationToken cancellationToken) =>
        WriteAsync(voteId, stenogramUrl, speakers, writtenByAi, moderator, rewritten: null, cancellationToken);

    public Task<Result<Unit>> RewriteAsync(
        long voteId, DateTimeOffset writtenAt, string? stenogramUrl, IReadOnlyList<DebateSpeakerSummary> speakers, CancellationToken cancellationToken) =>
        WriteAsync(voteId, stenogramUrl, speakers, writtenByAi: true, moderator: null, writtenAt, cancellationToken);

    /// <param name="rewritten">When the summaries the server writes over were written; null when it may write over none.</param>
    private async Task<Result<Unit>> WriteAsync(
        long voteId, string? stenogramUrl, IReadOnlyList<DebateSpeakerSummary> speakers, bool writtenByAi, StaffActor? moderator, DateTimeOffset? rewritten,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(speakers);
        if (!DebateRules.IsStenogramUrl(stenogramUrl))
        {
            return Error.Validation("stenogram-url.invalid", "stenogramUrl");
        }

        if (speakers.Any(s => s.Motive is not null && !DebateMotives.All.Contains(s.Motive)))
        {
            return Error.Validation("debate.motive-invalid", "speakers");
        }

        if (speakers.Any(s => (s.Text?.Trim().Length ?? 0) > DebateRules.TextMaxLength || (s.Reply?.Trim().Length ?? 0) > DebateRules.TextMaxLength))
        {
            return Error.Validation("debate.text-too-long", "speakers");
        }

        if (speakers.All(s => string.IsNullOrWhiteSpace(s.Text)))
        {
            return Error.Validation("debate.empty", "speakers");
        }

        if (speakers.Select(s => s.Key).Distinct(StringComparer.Ordinal).Count() != speakers.Count)
        {
            return Error.Validation("debate.speaker-unknown", "speakers");
        }

        return await ChangeAsync(voteId, moderator, async (db, itemId, debate) =>
        {
            var keys = DebateRules.Speakers(await SpeechLinesAsync(db, itemId, cancellationToken)).Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
            if (keys.Count == 0)
            {
                return NoDebate;
            }

            if (speakers.Any(s => !keys.Contains(s.Key)))
            {
                return Error.Validation("debate.speaker-unknown", "speakers");
            }

            if (speakers.Any(s => !DebateRules.IsReply(s.Key, s.Text, s.Reply, s.RepliedBy, keys)))
            {
                return Error.Validation("debate.reply-invalid", "speakers");
            }

            // The server's reader never writes over summaries someone saved, or in place of ones removed, while it was reading
            // (design 8.29.4).
            if (moderator is null
                && (debate?.WrittenAt != rewritten
                    || (debate is null && await db.DebateAttempts.AnyAsync(a => a.AgendaItemId == itemId && a.Outcome == DebateAttemptOutcomes.Removed, cancellationToken))))
            {
                return Error.Conflict(debate is null ? "debate.no-summaries" : "debate.exists");
            }

            var source = DebateRules.SourceAfterSave(debate?.Source, writtenByAi);
            if (debate is null)
            {
                debate = new Debate { AgendaItemId = itemId };
                db.Debates.Add(debate);
            }
            else
            {
                await db.DebateSpeakers.Where(d => d.AgendaItemId == itemId).ExecuteDeleteAsync(cancellationToken);
            }

            debate.StenogramUrl = DebateRules.NormaliseUrl(stenogramUrl);
            debate.Source = source;
            debate.WrittenAt = clock.GetUtcNow();
            debate.WrittenBy = moderator?.UserId;
            db.DebateSpeakers.AddRange(speakers
                .Where(s => !string.IsNullOrWhiteSpace(s.Text) || s.Motive is not null)
                .Select(s => new DebateSpeaker
                {
                    AgendaItemId = itemId,
                    SpeakerKey = s.Key,
                    Motive = s.Motive,
                    Text = s.Text?.Trim() ?? "",
                    Reply = string.IsNullOrWhiteSpace(s.Reply) ? null : s.Reply.Trim(),
                    RepliedBy = string.IsNullOrWhiteSpace(s.Reply) ? null : s.RepliedBy,
                }));
            return ("debate.summary.written", source);
        }, cancellationToken);
    }

    public Task<Result<Unit>> RemoveAsync(long voteId, StaffActor moderator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moderator);
        return ChangeAsync(voteId, moderator, async (db, itemId, debate) =>
        {
            if (debate is null)
            {
                return Error.Conflict("debate.no-summaries");
            }

            await db.DebateSpeakers.Where(d => d.AgendaItemId == itemId).ExecuteDeleteAsync(cancellationToken);
            db.Debates.Remove(debate);

            // The server does not summarise the item again (design 8.29.4), also when a try of its own was to be followed by another.
            var attempt = await db.DebateAttempts.FirstOrDefaultAsync(a => a.AgendaItemId == itemId, cancellationToken);
            if (attempt is null)
            {
                attempt = new DebateAttempt { AgendaItemId = itemId, TriedAt = clock.GetUtcNow() };
                db.DebateAttempts.Add(attempt);
            }

            (attempt.Outcome, attempt.NextAt) = (DebateAttemptOutcomes.Removed, null);
            return ("debate.summary.removed", debate.Source);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<DebateQueueItem>> QueueAsync(CancellationToken cancellationToken) => WithoutSummariesAsync(older: false, cancellationToken);

    public async Task<IReadOnlyList<DebateQueueItem>> OlderAsync(CancellationToken cancellationToken)
    {
        var older = await WithoutSummariesAsync(older: true, cancellationToken);
        if (older.Count == 0)
        {
            return older;
        }

        var open = (await bills.ActiveAsync(cancellationToken)).Select(b => b.Number).ToHashSet(StringComparer.Ordinal);
        open.IntersectWith(older.Select(d => d.BillNumber).OfType<string>());
        open.ExceptWith((await bills.DecisionsAsync(open, cancellationToken)).Keys);
        return older.Where(d => d.BillNumber is { } number && open.Contains(number)).ToList();
    }

    private async Task<IReadOnlyList<DebateQueueItem>> WithoutSummariesAsync(bool older, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var since = clock.GetUtcNow().AddDays(-DebateRules.QueueDays);
        var items = await (from i in db.AgendaItems.AsNoTracking()
                           join s in db.Sittings on i.SittingId equals s.Id
                           where (older ? s.StartsAt < since : s.StartsAt >= since)
                               && db.Speeches.Any(x => x.AgendaItemId == i.Id)
                               && !db.Debates.Any(d => d.AgendaItemId == i.Id)
                               && !db.DebateAttempts.Any(a => a.AgendaItemId == i.Id && a.Outcome == DebateAttemptOutcomes.NobodySpoke)
                           select new { i.Id, i.Title }).ToListAsync(cancellationToken);
        return (await QueueItemsAsync(db, items.Select(i => (i.Id, i.Title)).ToList(), cancellationToken)).Select(q => q.Item).ToList();
    }

    public async Task<IReadOnlyList<DebateRewriteItem>> RewritesAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var written = await (from d in db.Debates.AsNoTracking()
                             join i in db.AgendaItems on d.AgendaItemId equals i.Id
                             where d.Source == DescriptionSources.Ai && d.WrittenAt < DebateRules.AnswersSince
                                 && db.Speeches.Any(x => x.AgendaItemId == i.Id)
                             select new { i.Id, i.Title, d.Source, d.WrittenAt, d.StenogramUrl }).ToListAsync(cancellationToken);
        var writtenIds = written.Select(w => w.Id).ToList();
        var texts = (await db.DebateSpeakers.AsNoTracking().Where(s => writtenIds.Contains(s.AgendaItemId)).ToListAsync(cancellationToken))
            .ToLookup(s => s.AgendaItemId, s => (s.Text, s.Reply));
        var rewritten = written.Where(w => DebateRules.IsRewritten(w.Source, w.WrittenAt, texts[w.Id].ToList())).ToDictionary(w => w.Id);
        return (await QueueItemsAsync(db, rewritten.Values.Select(w => (w.Id, w.Title)).ToList(), cancellationToken))
            .Select(q => new DebateRewriteItem(q.Item, rewritten[q.ItemId].WrittenAt, rewritten[q.ItemId].StenogramUrl))
            .ToList();
    }

    /// <summary>The agenda items that have a vote, each with the vote its debate stands on (<see cref="DebateRules.VoteOf"/>); newest first.</summary>
    private static async Task<List<(long ItemId, DebateQueueItem Item)>> QueueItemsAsync(
        ParliamentDb db, List<(long Id, string Title)> items, CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return [];
        }

        var ids = items.Select(i => i.Id).ToList();
        var votes = (await (from v in db.Votes.AsNoTracking()
                            join b in db.Bills on v.BillId equals b.Id into bs
                            from b in bs.DefaultIfEmpty()
                            where ids.Contains(v.AgendaItemId)
                            select new { v.Id, v.AgendaItemId, v.HeldAt, v.Kind, v.Stage, Number = b == null ? null : b.Number }).ToListAsync(cancellationToken))
            .ToLookup(v => v.AgendaItemId);
        var speeches = (await db.Speeches.AsNoTracking().Where(s => ids.Contains(s.AgendaItemId)).ToListAsync(cancellationToken)).ToLookup(s => s.AgendaItemId);
        return items
            .Where(i => votes[i.Id].Any())
            .Select(i =>
            {
                var vote = DebateRules.VoteOf(votes[i.Id], v => (v.Kind, v.HeldAt, v.Id));
                var count = DebateRules.Speakers(speeches[i.Id].Select(Line)).Count;
                return (ItemId: i.Id, Item: new DebateQueueItem(vote.Id, vote.HeldAt, i.Title, vote.Number, Codes.Of(vote.Stage), count));
            })
            .OrderByDescending(q => q.Item.HeldAt).ThenByDescending(q => q.Item.VoteId)
            .ToList();
    }

    private static SpeechLine Line(Speech s) => new(s.SeimasPersonId, s.SpeakerName, s.SpeakerRole, s.StartsAt, s.Id);

    private static async Task<List<SpeechLine>> SpeechLinesAsync(ParliamentDb db, long itemId, CancellationToken cancellationToken) =>
        (await db.Speeches.AsNoTracking().Where(s => s.AgendaItemId == itemId).ToListAsync(cancellationToken)).Select(Line).ToList();

    private static async Task<(long ItemId, long SittingId)?> VoteItemAsync(ParliamentDb db, long voteId, CancellationToken cancellationToken)
    {
        var row = await (from v in db.Votes.AsNoTracking()
                         join i in db.AgendaItems on v.AgendaItemId equals i.Id
                         where v.Id == voteId
                         select new { i.Id, i.SittingId }).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : (row.Id, row.SittingId);
    }

    /// <summary>The agenda item's row lock, held until the caller's transaction ends.</summary>
    internal static Task LockAsync(ParliamentDb db, long itemId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<long>($"SELECT id AS \"Value\" FROM parliament.agenda_item WHERE id = {itemId} FOR UPDATE").ToListAsync(cancellationToken);

    /// <summary>
    /// One change under the agenda item's row lock: <paramref name="change"/> refuses, or writes and names the audit action and
    /// the source; the audit entry carries the vote, the item and the source, never a text.
    /// </summary>
    private async Task<Result<Unit>> ChangeAsync(
        long voteId, StaffActor? moderator, Func<ParliamentDb, long, Debate?, Task<Result<(string Action, string Source)>>> change, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var row = await VoteItemAsync(db, voteId, cancellationToken);
        if (row is null)
        {
            return VoteNotFound;
        }

        var itemId = row.Value.ItemId;
        await LockAsync(db, itemId, cancellationToken);
        var debate = await db.Debates.FirstOrDefaultAsync(d => d.AgendaItemId == itemId, cancellationToken);
        var outcome = await change(db, itemId, debate);
        if (!outcome.IsSuccess)
        {
            return outcome.Error!;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(
            new AuditEntry(outcome.Value.Action, moderator?.UserId, moderator?.Role, "vote:" + voteId.ToString(CultureInfo.InvariantCulture),
                JsonSerializer.SerializeToElement(new { agendaItem = itemId, source = outcome.Value.Source }, JsonSerializerOptions.Web),
                moderator?.IpHash),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }
}
