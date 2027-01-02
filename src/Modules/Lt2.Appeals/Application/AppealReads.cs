using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>The two threshold settings (design 8.12.2): the default of all bills and the administrator's minimum.</summary>
internal sealed record ThresholdSettings(int Default, int Minimum);

/// <summary>A bill's row as every list of bills shows it (design 8.12.5): the counts, the threshold and the published arguments.</summary>
internal sealed record RowState(SideCounts Counts, ThresholdInfo Threshold, int Arguments);

/// <summary>
/// The rows' states that <see cref="AppealReads.RowStatesAsync"/> read for a set of records; <see cref="Of"/> answers for one of
/// them, for a bill without a record (zeros and the default threshold), or for a hidden record (no numbers).
/// </summary>
internal sealed class RowStates(Dictionary<Guid, SideCounts> counts, Dictionary<Guid, int> arguments, ThresholdSettings threshold)
{
    public RowState Of(BillRecord? record)
    {
        var shown = record is null ? SideCounts.None : counts.GetValueOrDefault(record.Id) ?? SideCounts.None;
        return new RowState(shown, AppealReads.Threshold(record, shown, threshold), record is null ? 0 : arguments.GetValueOrDefault(record.Id));
    }
}

/// <summary>Query filters used by every read of bills' records.</summary>
internal static class RecordQueries
{
    /// <summary>The records the site shows: open or closed, not hidden (<see cref="RecordRules.IsShown"/>).</summary>
    public static IQueryable<BillRecord> Shown(this IQueryable<BillRecord> records) => records.Where(a => a.Status != BillRecordStatuses.Rejected);
}

/// <summary>
/// Reads shared by the handlers: counts, thresholds, arguments with their authors' names, the bill's record. Counts are
/// aggregates read from <c>appeals.position</c>; no read here returns who took which side.
/// </summary>
internal sealed class AppealReads(
    IParticipants participants, IPublicProfiles profiles, IBillCatalogue bills, IReadableTitles titles, ISettings settings, IAiAssistant assistant, IBillTextSource texts,
    IBillProposals proposals, IMpDirectory mps, TimeProvider clock)
{
    public async Task<int> MinimumAsync(CancellationToken ct) => await settings.GetAsync(SettingKeys.DigestThresholdMinimum, ct);

    public async Task<ThresholdSettings> ThresholdSettingsAsync(CancellationToken ct) =>
        new(await settings.GetAsync(SettingKeys.DigestThresholdDefault, ct), await MinimumAsync(ct));

    public async Task<AppealRulesInfo> RulesAsync(CancellationToken ct)
    {
        var threshold = await ThresholdSettingsAsync(ct);
        return new AppealRulesInfo(
            ThresholdRules.Offered(threshold.Default, threshold.Minimum),
            threshold.Minimum,
            await settings.GetAsync(SettingKeys.TextsMaxLength, ct),
            await settings.GetAsync(SettingKeys.AppealsReasonsPerPerson, ct),
            await settings.GetAsync(SettingKeys.AppealsEndorsementsPerPerson, ct),
            AppealRules.DescriptionMaxLength,
            assistant.IsConfigured && texts.CanRead && await settings.GetAsync(SettingKeys.AiSummariesPerDay, ct) > 0)
        {
            MinReasonWords = await settings.GetAsync(SettingKeys.AppealsMinReasonWords, ct),
        };
    }

    /// <summary>The live counts of each given record: both sides, each with the count for accounts older than 30 days.</summary>
    public async Task<Dictionary<Guid, SideCounts>> CountsAsync(AppealsDb db, IReadOnlyCollection<Guid> recordIds, CancellationToken ct)
    {
        if (recordIds.Count == 0)
        {
            return [];
        }

        var cutoff = CountRules.EstablishedBefore(clock.GetUtcNow());
        var rows = await db.Positions.AsNoTracking()
            .Where(p => recordIds.Contains(p.RecordId))
            .GroupBy(p => new { p.RecordId, p.Side })
            .Select(g => new { g.Key.RecordId, g.Key.Side, Total = g.Count(), Older = g.Count(p => p.MemberSince <= cutoff) })
            .ToListAsync(ct);
        var byKey = rows.ToDictionary(r => (r.RecordId, r.Side));
        return recordIds.Distinct().ToDictionary(
            id => id,
            id =>
            {
                var forRow = byKey.GetValueOrDefault((id, Sides.For));
                var againstRow = byKey.GetValueOrDefault((id, Sides.Against));
                return CountRules.Publish(forRow?.Total ?? 0, forRow?.Older ?? 0, againstRow?.Total ?? 0, againstRow?.Older ?? 0);
            });
    }

    /// <summary>
    /// The counts each given record shows (design 8.1): frozen ones once closed, live ones before. Live counts are read only
    /// for records that have none frozen.
    /// </summary>
    public async Task<Dictionary<Guid, SideCounts>> ShownCountsAsync(AppealsDb db, IReadOnlyCollection<BillRecord> records, CancellationToken ct)
    {
        var live = await CountsAsync(db, records.Where(r => !ClosingRules.IsFrozen(r)).Select(r => r.Id).ToList(), ct);
        return WithConfirmed(
            records, records.ToDictionary(r => r.Id, r => ClosingRules.Shown(r, live.GetValueOrDefault(r.Id) ?? SideCounts.None)), await settings.ConfirmedMinimumAsync(ct));
    }

    /// <summary>
    /// The given records' counts with their confirmed persons of the last night's count (design 6.6), where the number may be shown
    /// beside the total as it is now; none while confirming is switched off (<paramref name="confirmedMinimum"/> null), closed records
    /// included.
    /// </summary>
    public static Dictionary<Guid, SideCounts> WithConfirmed(IReadOnlyCollection<BillRecord> records, Dictionary<Guid, SideCounts> counts, int? confirmedMinimum)
    {
        if (confirmedMinimum is { } minimum)
        {
            foreach (var record in records.Where(r => r.ConfirmedFor is not null || r.ConfirmedAgainst is not null))
            {
                counts[record.Id] = ConfirmedRules.Beside(counts[record.Id], record.ConfirmedFor, record.ConfirmedAgainst, minimum);
            }
        }

        return counts;
    }

    /// <summary>
    /// The state of each given record's row in a list of bills (design 8.12.5): the counts it shows, its threshold and its
    /// published arguments, read in one pass for all of them. The one composition the active list, the closed tab and
    /// <see cref="IAppealsModule.BillStatesAsync"/> share. A hidden record shows no numbers (design 8.12.3): nothing of it is read.
    /// </summary>
    public async Task<RowStates> RowStatesAsync(AppealsDb db, IReadOnlyCollection<BillRecord> records, CancellationToken ct)
    {
        var shown = records.Where(r => RecordRules.IsShown(r.Status)).ToList();
        var counts = await ShownCountsAsync(db, shown, ct);
        var arguments = shown.Count == 0 ? [] : await ArgumentCountsAsync(db, shown.Select(r => r.Id).ToList(), ct);
        return new RowStates(counts, arguments, await ThresholdSettingsAsync(ct));
    }

    /// <summary>
    /// The surge note of each given record that has one (design 6.6, three settings): records where the rule does not hold
    /// are left out. One query for all of them.
    /// </summary>
    public Task<Dictionary<Guid, SurgeInfo>> SurgesAsync(AppealsDb db, IReadOnlyCollection<Guid> recordIds, CancellationToken ct) =>
        SurgesAsync(db, recordIds, sinceKept: false, ct);

    /// <summary>
    /// The surges that bring a record into the moderators' queue (design 8.3, owner 2026-11-26): as <see cref="SurgesAsync(AppealsDb, IReadOnlyCollection{Guid}, CancellationToken)"/>,
    /// counting only positions taken after a moderator last kept the bill ("Palikti").
    /// </summary>
    public Task<Dictionary<Guid, SurgeInfo>> QueueSurgesAsync(AppealsDb db, IReadOnlyCollection<Guid> recordIds, CancellationToken ct) =>
        SurgesAsync(db, recordIds, sinceKept: true, ct);

    private async Task<Dictionary<Guid, SurgeInfo>> SurgesAsync(AppealsDb db, IReadOnlyCollection<Guid> recordIds, bool sinceKept, CancellationToken ct)
    {
        if (recordIds.Count == 0)
        {
            return [];
        }

        var hours = await settings.GetAsync(SettingKeys.SurgeWindowHours, ct);
        var share = await settings.GetAsync(SettingKeys.SurgeMinimumShare, ct);
        var minimum = await settings.GetAsync(SettingKeys.SurgeMinimumAccounts, ct);
        var since = clock.GetUtcNow() - TimeSpan.FromHours(hours);
        var positions = db.Positions.AsNoTracking().Where(p => recordIds.Contains(p.RecordId) && p.CreatedAt >= since);
        if (sinceKept)
        {
            // The queue (design 8.3, owner 2026-11-26): once a moderator kept the bill, only positions taken after that count.
            positions = positions.Where(p => db.BillRecords.Any(r => r.Id == p.RecordId && (r.SurgeKeptAt == null || p.CreatedAt > r.SurgeKeptAt)));
        }

        var rows = await positions
            .GroupBy(p => p.RecordId)
            .Select(g => new { RecordId = g.Key, Recent = g.Count(), New = g.Count(p => p.MemberSince >= since) })
            .ToListAsync(ct);
        return rows
            .Where(r => SurgeRules.IsSurge(r.Recent, r.New, share, minimum))
            .ToDictionary(r => r.RecordId, r => new SurgeInfo(SurgeRules.SharePercent(r.Recent, r.New), hours, r.Recent, r.New));
    }

    /// <summary>The surge note for a record, or <c>null</c> when the rule (design 6.6) does not hold.</summary>
    public async Task<SurgeInfo?> SurgeAsync(AppealsDb db, Guid recordId, CancellationToken ct) =>
        (await SurgesAsync(db, [recordId], ct)).GetValueOrDefault(recordId);

    /// <summary>The bill's mark "Aktualus" (design 8.13.4), beside its description; null without one.</summary>
    public static BroadInterestInfo? BroadInterestOf(BillRecord record) =>
        record is { BroadInterest: true, BroadInterestReason: { } reason, BroadInterestBy: { } by, Description.Length: > 0 } ? new(reason, by) : null;

    /// <summary>The threshold of a bill as everyone sees it; <paramref name="record"/> null for a bill without a record.</summary>
    public static ThresholdInfo Threshold(BillRecord? record, SideCounts counts, ThresholdSettings threshold)
    {
        var effective = ThresholdRules.Effective(record?.Threshold, threshold.Default, threshold.Minimum);
        return new ThresholdInfo(
            effective,
            record?.ThresholdSetBy ?? ThresholdSetters.Default,
            record?.ThresholdNote,
            counts.Total,
            ThresholdRules.Reached(counts.Total, effective, record?.FirstSummarisedAt),
            record?.FirstSummarisedAt is not null);
    }

    public async Task<IReadOnlyDictionary<Guid, string?>> NamesAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<Guid, string?>() : await participants.DisplayNamesAsync(ids, ct);
    }

    /// <summary>The names with their mark "Patvirtintas vardas" (design 6.2, "Confirmed name"), for the public arguments and comments.</summary>
    public async Task<IReadOnlyDictionary<Guid, ShownName>> ShownNamesAsync(IEnumerable<Guid> userIds, CancellationToken ct) =>
        await participants.ShownNamesAsync(userIds.Distinct().ToList(), ct);

    /// <summary>The public profiles among the given authors (design 8.25.4): the link and the card beside their names.</summary>
    public async Task<IReadOnlyDictionary<Guid, PublicProfileFacts>> ProfilesAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<Guid, PublicProfileFacts>() : await profiles.ForAccountsAsync(ids, ct);
    }

    public async Task<BillFacts> BillAsync(string number, CancellationToken ct) =>
        await bills.FindAsync(number, ct) ?? new BillFacts(number, number);

    /// <summary>The bill as members' emails name it: its readable title where one may go off the site (design 8.13.1), else the official one.</summary>
    public async Task<BillFacts> MailBillAsync(string number, CancellationToken ct) =>
        await bills.FindAsync(titles, number, ct) ?? new BillFacts(number, number);

    public async Task<IReadOnlyDictionary<string, BillFacts>> BillsAsync(IReadOnlyCollection<string> numbers, CancellationToken ct) =>
        numbers.Count == 0 ? new Dictionary<string, BillFacts>() : await bills.FindManyAsync(numbers, ct);

    /// <summary>How many published arguments each given record has (a record without any is not in the answer).</summary>
    public static async Task<Dictionary<Guid, int>> ArgumentCountsAsync(AppealsDb db, IReadOnlyCollection<Guid> recordIds, CancellationToken ct) =>
        await db.Reasons.AsNoTracking()
            .Where(r => recordIds.Contains(r.RecordId) && r.Status == ReasonStatuses.Published)
            .GroupBy(r => r.RecordId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

    /// <summary>
    /// The counted "Man svarbu" of the given arguments (owner, 2026-11-18, <see cref="AppealRules.MarkCounts"/>): only marks
    /// whose giver's current side on the bill is the argument's side, joined with the positions when read, so a changed side
    /// moves the counts and nothing stored can drift. Every figure, order and summary choice uses these. One query: the marks
    /// by the endorsement's key (reason first), the argument and the position by theirs.
    /// </summary>
    public static async Task<Dictionary<Guid, int>> EndorsementCountsAsync(AppealsDb db, IReadOnlyCollection<Guid> reasonIds, CancellationToken ct) =>
        reasonIds.Count == 0
            ? []
            : await (from e in db.Endorsements.AsNoTracking()
                     join r in db.Reasons.AsNoTracking() on e.ReasonId equals r.Id
                     join p in db.Positions.AsNoTracking() on new { e.RecordId, e.UserId } equals new { p.RecordId, p.UserId }
                     where reasonIds.Contains(e.ReasonId) && p.Side == r.Side
                     group e by e.ReasonId into g
                     select new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

    /// <summary>
    /// The counted "Man svarbu" marks of every published argument on one record (<see cref="AppealRules.MarkCounts"/>: a mark
    /// counts while the argument's side is its giver's current side), as <see cref="EndorsementCountsAsync"/> counts them, in
    /// one query that reads only this record's marks and positions (by their keys), never the whole table of positions.
    /// </summary>
    public static async Task<Dictionary<Guid, int>> CountedMarksOnRecordAsync(AppealsDb db, Guid recordId, CancellationToken ct) =>
        await (from e in db.Endorsements.AsNoTracking()
               join r in db.Reasons.AsNoTracking() on e.ReasonId equals r.Id
               join p in db.Positions.AsNoTracking() on new { e.RecordId, e.UserId } equals new { p.RecordId, p.UserId }
               where e.RecordId == recordId && p.RecordId == recordId && r.RecordId == recordId
                     && r.Status == ReasonStatuses.Published && p.Side == r.Side
               group e by e.ReasonId into g
               select new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

    /// <summary>
    /// Every "Man svarbu" of the given arguments, counted or not: any mark is a reaction to the words (design 8.2, editing
    /// until someone reacts), whether or not it counts.
    /// </summary>
    public static async Task<Dictionary<Guid, int>> ReactionCountsAsync(AppealsDb db, IReadOnlyCollection<Guid> reasonIds, CancellationToken ct) =>
        reasonIds.Count == 0
            ? []
            : await db.Endorsements.AsNoTracking()
                .Where(e => reasonIds.Contains(e.ReasonId))
                .GroupBy(e => e.ReasonId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

    /// <summary>
    /// The proposals the given texts are about (design 8.33.7), by id; any that cannot be shown is missing. Nothing is read when no
    /// text names one, as most do not.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, ProposalTitle>> NamedProposalsAsync(IEnumerable<Guid[]> ids, CancellationToken ct) =>
        await proposals.TitlesAsync(ids.SelectMany(i => i).Distinct().ToList(), ct);

    /// <summary>What the given texts mention, the proposals (design 8.33.7), the MPs and the members (design 8.36), read together.</summary>
    public async Task<MentionedInTexts> MentionedAsync(IReadOnlyCollection<IMentioningText> texts, CancellationToken ct)
    {
        var people = texts.SelectMany(t => t.MpIds).Distinct().ToList();
        return new MentionedInTexts(
            await NamedProposalsAsync(texts.Select(t => t.ProposalIds), ct),
            people.Count == 0 ? new Dictionary<long, MpFacts>() : await mps.MpsAsync(people, ct),
            await MentionableMembersAsync(texts.SelectMany(t => t.ProfileIds).Distinct().ToList(), ct));
    }

    /// <summary>
    /// The proposals a text on <paramref name="billNumber"/> names, each once (design 8.33.7): none, or up to
    /// <see cref="ProposalMentionLimits.PerText"/> (<c>proposal.too-many</c>) listed and described proposals to the same bill, still
    /// considered or not; anything else is <c>proposal.not-found</c>.
    /// </summary>
    public async Task<Result<Guid[]>> NameableProposalsAsync(IReadOnlyList<Guid> proposalIds, string billNumber, CancellationToken ct)
    {
        var ids = proposalIds.Distinct().ToArray();
        if (ids.Length > ProposalMentionLimits.PerText)
        {
            return Error.Validation("proposal.too-many");
        }

        var found = await proposals.TitlesAsync(ids, ct);
        return ids.All(id => found.GetValueOrDefault(id)?.BillNumber == billNumber) ? ids : Error.NotFound("proposal.not-found");
    }

    /// <summary>
    /// The MPs and the members a text by <paramref name="author"/> mentions, each once (design 8.36): up to
    /// <see cref="PersonMentionLimits.PerText"/> together (<c>mention.too-many</c>). An MP's mandate has not ended, or an edited text
    /// mentioned them <paramref name="already"/>; else <c>mp-mention.not-found</c>. A member may be mentioned now
    /// (<see cref="PublicProfileFacts.Mentionable"/>) and is not the author; else <c>member-mention.not-found</c>, whatever the reason.
    /// </summary>
    public async Task<Result<MentionedPeople>> MentionablePeopleAsync(Guid author, IReadOnlyList<string> slugs, IReadOnlyList<string> profileIds, long[] already, CancellationToken ct)
    {
        var wanted = slugs.Distinct(StringComparer.Ordinal).ToList();
        var members = profileIds.Distinct(StringComparer.Ordinal).ToArray();
        if (wanted.Count + members.Length > PersonMentionLimits.PerText)
        {
            return Error.Validation("mention.too-many");
        }

        long[] people = [];
        if (wanted.Count > 0)
        {
            var found = (await mps.SittingMpsAsync(ct)).Where(m => wanted.Contains(m.Slug)).Select(m => (m.Slug, m.SeimasPersonId)).ToList();
            if (found.Count < wanted.Count && already.Length > 0)
            {
                found = found.Union((await mps.MpsAsync(already, ct)).Values.Select(m => (m.Slug, m.SeimasPersonId))).ToList();
            }

            people = wanted.SelectMany(slug => found.Where(m => m.Slug == slug).Select(m => m.SeimasPersonId).Take(1)).ToArray();
            if (people.Length < wanted.Count)
            {
                return Error.NotFound("mp-mention.not-found");
            }
        }

        var known = await MentionableMembersAsync(members, ct);
        return members.All(id => known.TryGetValue(id, out var member) && member.UserId != author)
            ? new MentionedPeople(people, members)
            : Error.NotFound("member-mention.not-found");
    }

    /// <summary>Of the given public profiles, those whose person others may mention now; most texts mention nobody, and then nothing is read.</summary>
    private async Task<IReadOnlyDictionary<string, PublicProfileFacts>> MentionableMembersAsync(IReadOnlyCollection<string> ids, CancellationToken ct) =>
        ids.Count == 0
            ? new Dictionary<string, PublicProfileFacts>()
            : (await profiles.PublicByIdsAsync(ids, ct)).Where(p => p.Value.Mentionable).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    public static ReasonInfo ToInfo(
        Reason r, IReadOnlyDictionary<Guid, string?> names, IReadOnlyDictionary<Guid, int> endorsements, IReadOnlyDictionary<Guid, PublicProfileFacts>? profiles = null,
        MentionedInTexts? mentioned = null) =>
        new(r.Id, r.Side, r.Text, names.GetValueOrDefault(r.AuthorUserId), endorsements.GetValueOrDefault(r.Id), r.Status, r.CreatedAt,
            profiles?.GetValueOrDefault(r.AuthorUserId)?.ProfileId)
        {
            Revision = SeenTexts.RevisionOf(r.Id, r.FirstPublicAt ?? r.CreatedAt, r.EditedAt),
            Proposals = mentioned?.ProposalsOf(r) ?? [],
            Mps = mentioned?.MpsOf(r) ?? [],
            Members = mentioned?.MembersOf(r) ?? [],
        };

    /// <summary>The bill's record (open, closed or hidden), at most one (design 8.12.1); null while the bill has none.</summary>
    public static Task<BillRecord?> FindRecordAsync(AppealsDb db, string billNumber, bool tracking, CancellationToken ct)
    {
        var number = NormaliseBillNumber(billNumber);
        var query = tracking ? db.BillRecords : db.BillRecords.AsNoTracking();
        return query.FirstOrDefaultAsync(a => a.BillNumber == number, ct);
    }

    public static string NormaliseBillNumber(string number) => number.Trim().ToUpperInvariant();
}

/// <summary>What a page of texts mentions, as read by <see cref="AppealReads.MentionedAsync"/>; each text's own in its order, those that can be shown.</summary>
internal sealed record MentionedInTexts(IReadOnlyDictionary<Guid, ProposalTitle> Proposals, IReadOnlyDictionary<long, MpFacts> Mps, IReadOnlyDictionary<string, PublicProfileFacts> Members)
{
    public IReadOnlyList<ProposalTitle> ProposalsOf(IMentioningText text) => Proposals.Of(text.ProposalIds);

    public IReadOnlyList<MpFacts> MpsOf(IMentioningText text) =>
        text.MpIds.Length == 0 ? [] : text.MpIds.Select(id => Mps.GetValueOrDefault(id)).OfType<MpFacts>().ToList();

    public IReadOnlyList<PublicProfileFacts> MembersOf(IMentioningText text) =>
        text.ProfileIds.Length == 0 ? [] : text.ProfileIds.Select(id => Members.GetValueOrDefault(id)).OfType<PublicProfileFacts>().ToList();
}

/// <summary>The MPs (by person number) and the members (by the public profile's id) a text may mention, in the order its author chose them.</summary>
internal sealed record MentionedPeople(long[] MpIds, string[] ProfileIds);

internal static class NamedProposals
{
    /// <summary>The proposals a text names, in its order, among those read (<see cref="AppealReads.NamedProposalsAsync"/>).</summary>
    public static IReadOnlyList<ProposalTitle> Of(this IReadOnlyDictionary<Guid, ProposalTitle>? named, Guid[] proposalIds) =>
        named is null || proposalIds.Length == 0 ? [] : proposalIds.Select(id => named.GetValueOrDefault(id)).OfType<ProposalTitle>().ToList();
}

/// <summary>
/// Finding or creating a bill's record (design 8.12.1). The record is created when first needed, under the bill's lock and
/// behind the unique index, so two people arriving at the same moment land on one row. Nothing about who caused it is kept.
/// </summary>
internal sealed class BillRecords(IBillCatalogue bills, TimeProvider clock)
{
    /// <summary>
    /// The bill's record, created as an open one if the bill is active and has none. Must run inside a transaction (the
    /// bill's lock is held until it ends). <c>bill.not-found</c> for a bill not in the catalogue, <c>record.not-open</c>
    /// for a finished bill without a record. An existing record is returned whatever its status; the caller checks it.
    /// With <paramref name="forWrite"/> the bill's lock is taken first and the record comes back tracked: the caller
    /// changes it, and writes to one bill's record are serialised (design 6.8). With <paramref name="finishedClosed"/> a
    /// finished bill without a record gets one too, created closed as the closing job would have closed it, with nobody's
    /// side in it (a moderator describes a finished bill, design 8.12.3; owner, 2026-11-26).
    /// </summary>
    public async Task<Result<BillRecord>> EnsureAsync(AppealsDb db, string billNumber, CancellationToken ct, bool forWrite = false, bool finishedClosed = false)
    {
        var number = AppealReads.NormaliseBillNumber(billNumber);
        if (forWrite)
        {
            await AdvisoryLocks.BillAsync(db, number, ct);
        }

        if (await AppealReads.FindRecordAsync(db, number, tracking: forWrite, ct) is { } existing)
        {
            return existing;
        }

        var bill = await bills.FindAsync(number, ct);
        if (bill is null)
        {
            return Error.NotFound("bill.not-found");
        }

        var isFinished = await IsFinishedAsync(null, bill.Number, ct);
        if (!finishedClosed && RecordRules.CheckParticipation(null, isFinished) is { } finished)
        {
            return RuleErrors.Of(finished);
        }

        // Only creating, or writing, takes the bill's lock, so taking part on a bill that has its record is never serialised
        // per bill.
        if (!forWrite)
        {
            await AdvisoryLocks.BillAsync(db, number, ct);
            if (await AppealReads.FindRecordAsync(db, number, tracking: false, ct) is { } meanwhile)
            {
                return meanwhile;
            }
        }

        var now = clock.GetUtcNow();
        var record = new BillRecord
        {
            Id = Ids.New(clock),
            BillNumber = bill.Number,
            Status = BillRecordStatuses.Open,
            OpenedAt = now,
            PublishedAt = now,
            ChangedAt = now,
            ThresholdSetBy = ThresholdSetters.Default,
        };
        if (isFinished)
        {
            // As AppealsMaintenance closes an open record: the final vote, or a rejection the open data holds.
            var final = await bills.FinalVoteAsync(bill.Number, ct);
            var rejection = final is null ? await PendingRejectionAsync(null, bill.Number, ct) : null;
            record.LastAutomaticRejectionAt = rejection?.HeldAt;
            ClosingRules.Close(
                record, new SideCounts(0, 0, 0, 0), now, rejection is null ? ClosingReasons.Vote : ClosingReasons.Rejected, final?.VoteId ?? rejection?.VoteId,
                rejection is null ? null : VilniusTime.DateOf(rejection.HeldAt), rejection?.SourceUrl);
        }

        db.BillRecords.Add(record);
        await db.SaveChangesAsync(ct);
        if (!forWrite)
        {
            db.Entry(record).State = EntityState.Detached;
        }

        return record;
    }

    /// <summary>Whether the bill is active: in the catalogue and not finished by the Seimas (design 8.12.1).</summary>
    public async Task<Result<BillFacts>> ActiveBillAsync(string billNumber, CancellationToken ct)
    {
        var bill = await bills.FindAsync(AppealReads.NormaliseBillNumber(billNumber), ct);
        if (bill is null)
        {
            return Error.NotFound("bill.not-found");
        }

        return await IsFinishedAsync(null, bill.Number, ct) ? Error.Conflict("record.not-open") : bill;
    }

    public async Task<IReadOnlyList<BillFacts>> ActiveAsync(AppealsDb db, CancellationToken ct)
    {
        var active = await bills.ActiveAsync(ct);
        var rejections = await bills.RejectionsAsync(active.Select(b => b.Number).ToList(), ct);
        if (rejections.Count == 0)
        {
            return active;
        }

        var numbers = rejections.Keys.ToList();
        var records = await db.BillRecords.AsNoTracking().Where(r => numbers.Contains(r.BillNumber))
            .ToDictionaryAsync(r => r.BillNumber, ct);
        var now = clock.GetUtcNow();
        return active.Where(b => !IsPendingRejection(records.GetValueOrDefault(b.Number), rejections.GetValueOrDefault(b.Number), now)).ToList();
    }

    /// <summary>Whether the bill has finished, including between the import and the hourly closing job (<see cref="FinishedAsync"/>).</summary>
    public async Task<bool> IsFinishedAsync(BillRecord? record, string billNumber, CancellationToken ct)
    {
        var number = AppealReads.NormaliseBillNumber(billNumber);
        return (await FinishedAsync(new Dictionary<string, BillRecord?>(StringComparer.Ordinal) { [number] = record }, ct)).Contains(number);
    }

    /// <summary>
    /// Which of the given bills (normalised numbers, each with its record or null) the Seimas has finished, including between the
    /// import and the hourly closing job: the record is closed, the bill has a final vote, or a rejection is pending
    /// (<see cref="RecordRules.IsFinished"/>). Two queries at most however many bills: the final votes of the bills whose record
    /// is not closed, then the rejections of those without one. Asks the catalogue only for these bills, never for the whole
    /// active list.
    /// </summary>
    public async Task<IReadOnlySet<string>> FinishedAsync(IReadOnlyDictionary<string, BillRecord?> recordsOf, CancellationToken ct)
    {
        var finished = recordsOf.Where(r => RecordRules.IsFinished(r.Value?.Status, finalVoteRecorded: false)).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var undecided = recordsOf.Keys.Where(n => !finished.Contains(n)).ToList();
        if (undecided.Count == 0)
        {
            return finished;
        }

        var finals = await bills.FinalVotesAsync(undecided, ct);
        finished.UnionWith(undecided.Where(finals.ContainsKey));
        var rest = undecided.Where(n => !finals.ContainsKey(n)).ToList();
        if (rest.Count == 0)
        {
            return finished;
        }

        var rejections = await bills.RejectionsAsync(rest, ct);
        var now = clock.GetUtcNow();
        finished.UnionWith(rest.Where(n => IsPendingRejection(recordsOf[n], rejections.GetValueOrDefault(n), now)));
        return finished;
    }

    /// <summary>
    /// How the Seimas finished each of the given bills (normalised numbers, each with its record or null), by
    /// <see cref="RecordRules.EndOf"/>: two queries at most however many bills, the final votes (for their day, also on a
    /// record the job closed), then the rejections of the bills neither closed nor voted. Unfinished bills are missing.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, BillEnd>> EndsAsync(IReadOnlyDictionary<string, BillRecord?> recordsOf, CancellationToken ct)
    {
        var ends = new Dictionary<string, BillEnd>(StringComparer.Ordinal);
        if (recordsOf.Count == 0)
        {
            return ends;
        }

        var finals = await bills.FinalVotesAsync(recordsOf.Keys.ToList(), ct);
        var rest = recordsOf.Where(r => r.Value?.Status != BillRecordStatuses.Closed && !finals.ContainsKey(r.Key)).Select(r => r.Key).ToList();
        var rejections = rest.Count == 0 ? new Dictionary<string, BillRejection>() : await bills.RejectionsAsync(rest, ct);
        var now = clock.GetUtcNow();
        foreach (var (number, record) in recordsOf)
        {
            var rejection = rejections.GetValueOrDefault(number);
            var end = RecordRules.EndOf(
                record?.Status, record?.ClosedReason, record?.ClosedDecidedOn, record?.ClosedAt, finals.GetValueOrDefault(number)?.HeldAt,
                IsPendingRejection(record, rejection, now) ? rejection!.HeldAt : null);
            if (end is not null)
            {
                ends[number] = end;
            }
        }

        return ends;
    }

    public async Task<BillRejection?> PendingRejectionAsync(BillRecord? record, string billNumber, CancellationToken ct)
    {
        var number = AppealReads.NormaliseBillNumber(billNumber);
        var decision = (await bills.RejectionsAsync([number], ct)).GetValueOrDefault(number);
        return IsPendingRejection(record, decision, clock.GetUtcNow()) ? decision : null;
    }

    /// <summary>
    /// The explicit rejection the open data holds for the bill now, applied or not; null when there is none. A moderator's
    /// reopen records it as handled (<see cref="ClosingRules.Reopen"/>), so the hourly job does not close the record again on
    /// it, also when a moderator had closed the record by hand before the import brought the vote.
    /// </summary>
    public async Task<BillRejection?> RejectionAsync(string billNumber, CancellationToken ct)
    {
        var number = AppealReads.NormaliseBillNumber(billNumber);
        var decision = (await bills.RejectionsAsync([number], ct)).GetValueOrDefault(number);
        return decision is not null && decision.HeldAt <= clock.GetUtcNow() ? decision : null;
    }

    public async Task<IReadOnlyList<BillRecord>> WithoutPendingRejectionsAsync(IReadOnlyList<BillRecord> records, CancellationToken ct)
    {
        var rejections = await bills.RejectionsAsync(records.Select(r => r.BillNumber).ToList(), ct);
        var now = clock.GetUtcNow();
        return records.Where(r => !IsPendingRejection(r, rejections.GetValueOrDefault(r.BillNumber), now)).ToList();
    }

    private static bool IsPendingRejection(BillRecord? record, BillRejection? decision, DateTimeOffset now) =>
        ClosingRules.IsPendingRejection(record?.LastAutomaticRejectionAt, decision, now);
}
