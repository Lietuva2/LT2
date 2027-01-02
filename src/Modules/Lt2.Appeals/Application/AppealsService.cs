using System.Globalization;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.Appeals.Screening;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Lt2.Appeals.Application;

/// <summary>
/// What members do on a bill (design 8.12.1, 8.2): take or change a side, write and endorse arguments, report. Every active
/// bill is open: the first side or argument creates the bill's record (<see cref="BillRecords"/>). Every action of one
/// person runs under that person's lock (<see cref="AdvisoryLocks.PersonAsync"/>), so the limits per person and the consent
/// check cannot be raced. Taking part ends for everyone when a final vote or confirmed rejection is recorded (design 6.8).
/// </summary>
internal sealed class AppealsService(
    IDbContextFactory<AppealsDb> contexts,
    AppealReads reads,
    BillRecords records,
    IParticipants participants,
    IPublicProfiles profiles,
    IBillCatalogue bills,
    IBillCards cards,
    IPreScreening screening,
    IPlannedAgenda agenda,
    ISettings settings,
    IAuditLog audit,
    IMpLinks links,
    ReportNotices notices,
    IFollowerCounts followers,
    RecordsOfRequest recordsOfRequest,
    DescriptionCheckReads descriptionChecks,
    TimeProvider clock) : IAppealsModule
{
    private const int PageSize = 20;

    /// <summary>The most bills one list answer holds (owner, 2026-11-18: <c>/projektai</c> grows in place up to this many).</summary>
    private const int MaxPageSize = 200;

    /// <summary>"Planuojami artimiausiu metu" (design 8.12.5): a planned date within this many days from today.</summary>
    private const int SoonDays = 14;

    public Task<AppealRulesInfo> RulesAsync(CancellationToken cancellationToken) => reads.RulesAsync(cancellationToken);

    public async Task<BillListPage> ListAsync(BillListQuery query, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var offset = int.TryParse(query.Cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? o : 0;
        var size = Math.Clamp(query.Limit ?? PageSize, 1, MaxPageSize);

        // The one search of bills (design 8.12.5): the numbers it keeps, or null for no search; each list then filters by them.
        var searched = (await cards.SearchAsync(query.Search, cancellationToken))?.ToHashSet(StringComparer.Ordinal);

        // Design 8.32.4: the committee filters narrow the list as the search does.
        var found = Narrowed(searched, query.Only);

        // Design 8.13.4: the marked bills; each tab counts both them and every bill, whichever it shows.
        var marked = await BroadInterestMarks.OfAsync(db, cancellationToken);
        // "Uždarytuose rasta: n →" (design 8.12.5) is for a search, or "Mano" with another filter: counted with only the filters its link carries.
        var otherCounted = searched is not null || query.CountOther;
        var other = otherCounted ? Narrowed(Narrowed(searched, query.OtherOnly), query.BroadInterestOnly ? marked : null) : null;

        if (query.Closed)
        {
            // The closed tab (design 8.12.5): records the Seimas finished, the latest decision first or by activity, with their frozen counts.
            var (closedPage, ends, total) = await ClosedPageAsync(db, query.BroadInterestOnly ? Narrowed(found, marked) : found, BillSorts.OfClosed(query.Sort), offset, size, cancellationToken);
            var beside = await ClosedRecords(db, query.BroadInterestOnly ? found : Narrowed(found, marked)).CountAsync(cancellationToken);
            var closedFacts = await reads.BillsAsync(closedPage.Select(a => a.BillNumber).ToList(), cancellationToken);
            var closedStates = await reads.RowStatesAsync(db, closedPage, cancellationToken);
            var closedItems = closedPage.Select(a =>
            {
                var state = closedStates.Of(a);
                return new BillListItem(a.Id, closedFacts.GetValueOrDefault(a.BillNumber) ?? new BillFacts(a.BillNumber, a.BillNumber), a.Status, state.Counts,
                    state.Threshold, null, state.Arguments, PlainTitle: a.PlainTitle, BroadInterest: AppealReads.BroadInterestOf(a) is not null)
                {
                    End = ends.GetValueOrDefault(a.BillNumber),
                    Tags = BillTags.Of(a),
                };
            }).ToList();

            // The same search's count in the active tab: only which bills are open, none of their numbers.
            var activeTotal = otherCounted ? (await OpenActiveAsync(db, other, cancellationToken)).Bills.Count : (int?)null;
            return new BillListPage(closedItems, total, Next(offset, closedPage.Count, total))
            {
                OtherTotal = activeTotal,
                AllTotal = query.BroadInterestOnly ? beside : total,
                MarkedTotal = query.BroadInterestOnly ? total : beside,
            };
        }

        // Active bills (design 8.12.1): in the catalogue and not finished; a bill whose record is hidden or closed is not
        // offered here. Composed in memory, not paged in the database: the bills, their titles and planned dates are the
        // Parliament module's and the sides and arguments this module's, and no module reads another's tables (AGENTS.md).
        // Every order and its ties (design 8.12.5) need each bill's participants, arguments, followers, planned date and last
        // activity, so those are read for every active bill the search keeps; only the requested page becomes rows.
        var (offered, recordsOnBills) = await OpenActiveAsync(db, found, cancellationToken);
        var planned = await agenda.ForBillsAsync(offered.Select(b => b.Number).ToList(), cancellationToken);
        var soon = VilniusTime.Today(clock).AddDays(SoonDays);
        var all = offered.Where(b => !query.PlannedOnly || (planned.TryGetValue(b.Number, out var p) && p.Date <= soon)).ToList();

        // "Aktualūs (n) · Visi (m)" (design 8.12.5): both counted, whichever is shown.
        var ofInterest = all.Where(b => recordsOnBills.TryGetValue(b.Number, out var r) && AppealReads.BroadInterestOf(r) is not null).ToList();
        var open = query.BroadInterestOnly ? ofInterest : all;
        var numbers = open.Select(b => b.Number).ToList();
        var states = await reads.RowStatesAsync(db, numbers.Select(n => recordsOnBills.GetValueOrDefault(n)).OfType<BillRecord>().ToList(), cancellationToken);

        // Followers count into a bill's activity (design 8.12.5, 8.11.2; owner, 2026-11-25), a bill without a record too; the
        // number orders the list and is in no row.
        var following = await followers.BillsAsync(numbers, cancellationToken);
        var candidates = open
            .Select(b =>
            {
                var record = recordsOnBills.GetValueOrDefault(b.Number);
                return new ActiveRow(b, record, states.Of(record), following.GetValueOrDefault(b.Number), planned.GetValueOrDefault(b.Number));
            });
        var ordered = BillListRules.Order(
            candidates, BillSorts.Of(query.Sort), r => r.State.Counts.Total, r => r.State.Arguments, r => r.Followers, r => r.Planned?.Date, r => r.Bill.Number,
            r => r.Record?.LastActivityAt);
        var page = ordered.Skip(Math.Min(offset, ordered.Count)).Take(size)
            .Select(r => new BillListItem(
                r.Record?.Id, r.Bill, BillRecordStatuses.Open, r.State.Counts, r.State.Threshold, r.Planned, r.State.Arguments,
                r.Record?.LastActivityAt, r.Record?.PlainTitle, r.Record is { } marks && AppealReads.BroadInterestOf(marks) is not null)
            {
                Tags = r.Record is { } tagged ? BillTags.Of(tagged) : [],
            })
            .ToList();

        // The same search's count in the closed tab, counted in the database.
        var closedTotal = otherCounted ? await ClosedRecords(db, other).CountAsync(cancellationToken) : (int?)null;
        return new BillListPage(page, ordered.Count, Next(offset, page.Count, ordered.Count))
        {
            OtherTotal = closedTotal,
            AllTotal = all.Count,
            MarkedTotal = ofInterest.Count,
        };
    }

    /// <summary>The bills a search keeps (null: every bill) narrowed to <paramref name="only"/> (null: no narrowing).</summary>
    private static HashSet<string>? Narrowed(HashSet<string>? searched, IReadOnlySet<string>? only) =>
        only is null ? searched
        : searched is null ? only.ToHashSet(StringComparer.Ordinal)
        : searched.Where(only.Contains).ToHashSet(StringComparer.Ordinal);

    /// <summary>An active bill as the list orders it: what every order and its ties need (design 8.12.5), before it is a row.</summary>
    private sealed record ActiveRow(BillFacts Bill, BillRecord? Record, RowState State, int Followers, PlannedDate? Planned);

    /// <summary>
    /// The active bills the list offers (design 8.12.1), kept by the search (<paramref name="found"/>, null for no search): in the
    /// catalogue, not finished, and without a hidden or closed record; with the open records among them, by bill number.
    /// </summary>
    private async Task<(List<BillFacts> Bills, Dictionary<string, BillRecord> OpenRecords)> OpenActiveAsync(
        AppealsDb db, HashSet<string>? found, CancellationToken ct)
    {
        var active = (await records.ActiveAsync(db, ct)).Where(b => found is null || found.Contains(b.Number)).ToList();
        var numbers = active.Select(b => b.Number).ToList();
        var recordsOnBills = await db.BillRecords.AsNoTracking()
            .Where(a => numbers.Contains(a.BillNumber))
            .ToDictionaryAsync(a => a.BillNumber, StringComparer.Ordinal, ct);
        var open = active.Where(b => !recordsOnBills.TryGetValue(b.Number, out var r) || r.Status == BillRecordStatuses.Open).ToList();
        var openRecords = recordsOnBills.Values.Where(a => a.Status == BillRecordStatuses.Open).ToDictionary(a => a.BillNumber, StringComparer.Ordinal);
        return (open, openRecords);
    }

    /// <summary>The closed records, narrowed to the bills a search kept (<paramref name="numbers"/>, null for no search).</summary>
    private static IQueryable<BillRecord> ClosedRecords(AppealsDb db, IReadOnlyCollection<string>? numbers)
    {
        var closed = db.BillRecords.AsNoTracking().Where(a => a.Status == BillRecordStatuses.Closed);
        return numbers is null ? closed : closed.Where(a => numbers.Contains(a.BillNumber));
    }

    /// <summary>
    /// One page of the closed tab with how the Seimas finished each bill, the latest decision first or the most active
    /// (<paramref name="sort"/>, <see cref="BillSorts.OfClosed"/>), and how many there are. A final vote's day is the Parliament
    /// module's, so the order is made here, of only what it needs, and the page's records are then read whole; a search first
    /// narrows the closed records to the bills it kept (<paramref name="numbers"/>, null for none).
    /// </summary>
    private async Task<(List<BillRecord> Page, IReadOnlyDictionary<string, BillEnd> Ends, int Total)> ClosedPageAsync(
        AppealsDb db, IReadOnlyCollection<string>? numbers, string sort, int offset, int size, CancellationToken ct)
    {
        var closed = await ClosedRecords(db, numbers)
            .Select(a => new BillRecord { Id = a.Id, BillNumber = a.BillNumber, Status = a.Status, ClosedReason = a.ClosedReason, ClosedDecidedOn = a.ClosedDecidedOn, ClosedAt = a.ClosedAt })
            .ToListAsync(ct);
        var ends = await records.EndsAsync(closed.ToDictionary(a => a.BillNumber, a => (BillRecord?)a, StringComparer.Ordinal), ct);
        var activity = sort == BillSorts.Activity ? await ClosedActivityAsync(db, numbers, ct) : null;
        var page = BillListRules.OrderClosed(
                closed, a => ends.GetValueOrDefault(a.BillNumber)?.Day, a => a.ClosedAt, a => a.BillNumber, activity is null ? null : a => activity.GetValueOrDefault(a.Id))
            .Skip(offset).Take(size).Select(a => a.Id).ToList();
        var whole = await db.BillRecords.AsNoTracking().Where(a => page.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        return (page.Where(whole.ContainsKey).Select(id => whole[id]).ToList(), ends, closed.Count);
    }

    /// <summary>Each closed record's activity (<see cref="BillListRules.Activity"/>) of the counts its row shows, as an active bill's.</summary>
    private async Task<Dictionary<Guid, int>> ClosedActivityAsync(AppealsDb db, IReadOnlyCollection<string>? numbers, CancellationToken ct)
    {
        var closed = await ClosedRecords(db, numbers).ToListAsync(ct);
        var states = await reads.RowStatesAsync(db, closed, ct);
        var following = await followers.BillsAsync(closed.Select(a => a.BillNumber).ToList(), ct);
        return closed.ToDictionary(a => a.Id, a =>
        {
            var state = states.Of(a);
            return BillListRules.Activity(state.Counts.Total, state.Arguments, following.GetValueOrDefault(a.BillNumber));
        });
    }

    private static string? Next(int offset, int taken, int total) =>
        offset + taken < total ? (offset + taken).ToString(CultureInfo.InvariantCulture) : null;

    public async Task<Result<BillRecordInfo>> GetAsync(string billNumber, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await recordsOfRequest.FindAsync(db, billNumber, cancellationToken) is { } record)
        {
            return await InfoAsync(db, record, cancellationToken);
        }

        // No record: an active bill is open with zero counts (design 8.12.1). A finished bill without one has nothing to
        // show here (not found); its page shows the bill from the Parliament module.
        var bill = await records.ActiveBillAsync(billNumber, cancellationToken);
        if (!bill.IsSuccess)
        {
            return bill.Error!.Code == "record.not-open" ? Error.NotFound("record.not-found") : bill.Error!;
        }

        var threshold = await reads.ThresholdSettingsAsync(cancellationToken);
        return new BillRecordInfo(
            null, bill.Value, BillRecordStatuses.Open, "", null, null, null, SideCounts.None, AppealReads.Threshold(null, SideCounts.None, threshold), [], null, null, null,
            (await agenda.ForBillsAsync([bill.Value.Number], cancellationToken)).GetValueOrDefault(bill.Value.Number), null);
    }

    public async Task<Result<RecordDescription>> RecordDescriptionAsync(string billNumber, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await recordsOfRequest.FindAsync(db, billNumber, cancellationToken) is { } record)
        {
            if (record.Status == BillRecordStatuses.Rejected)
            {
                return new RecordDescription(record.Status, "", null, null, false);
            }

            var described = record.Description.Length > 0;
            return new RecordDescription(
                record.Status,
                record.Description,
                described ? record.DescriptionSource : null,
                described ? record.PlainTitle : null,
                described && await DescriptionReportedAsync(db, record.Id, cancellationToken));
        }

        // As GetAsync: an active bill without a record is open and undescribed; a finished one is not found.
        var bill = await records.ActiveBillAsync(billNumber, cancellationToken);
        return bill.IsSuccess
            ? new RecordDescription(BillRecordStatuses.Open, "", null, null, false)
            : bill.Error!.Code == "record.not-open" ? Error.NotFound("record.not-found") : bill.Error!;
    }

    /// <summary>
    /// Design 8.13.1, "Off the site" (owner, 2026-11-26): whether a report about the record's description is open; while one is,
    /// the link preview carries neither the description nor the readable title. Only that there is one, never what or by whom.
    /// </summary>
    private static Task<bool> DescriptionReportedAsync(AppealsDb db, Guid recordId, CancellationToken ct) =>
        db.Reports.AsNoTracking().AnyAsync(r => r.Status == "open" && r.TargetId == recordId, ct);

    public async Task<Result<IReadOnlyList<DescriptionRevision>>> HistoryAsync(string billNumber, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var record = await recordsOfRequest.FindAsync(db, billNumber, cancellationToken);
        if (record is null)
        {
            var bill = await bills.FindAsync(AppealReads.NormaliseBillNumber(billNumber), cancellationToken);
            return bill is null
                ? Error.NotFound("bill.not-found")
                : Result<IReadOnlyList<DescriptionRevision>>.Success([]);
        }

        if (record.Status == BillRecordStatuses.Rejected)
        {
            return Error.NotFound("record.not-found");
        }

        string[] fields = ["description", "plain_title", "description_url", "description_source", "description_check", "statement"];
        var rows = await db.Revisions.AsNoTracking()
            .Where(r => r.EntityKind == "record" && r.EntityId == record.Id && fields.Contains(r.Field))
            .OrderBy(r => r.ChangedAt)
            .Select(r => new { r.ChangedAt, r.Field, r.OldValue, r.NewValue })
            .ToListAsync(cancellationToken);

        // One action writes its rows with one time (design 8.13.1): the rows of a time are one entry. A moderator's entry
        // carries their public statement, and may be only an address's change or a confirmation (design 8.13).
        var entries = rows.GroupBy(r => r.ChangedAt).OrderBy(g => g.Key).Select(g =>
        {
            var text = g.FirstOrDefault(r => r.Field == "description");
            var title = g.FirstOrDefault(r => r.Field == "plain_title");
            var url = g.FirstOrDefault(r => r.Field == "description_url");
            var confirmed = g.Any(r => r.Field == "description_source" && r.NewValue == DescriptionSources.AiDraft && r.OldValue == DescriptionSources.Ai);
            var statement = g.FirstOrDefault(r => r.Field == "statement")?.NewValue;
            var check = g.FirstOrDefault(r => r.Field == "description_check")?.NewValue;
            return new DescriptionRevision(
                g.Key, text?.OldValue, text?.NewValue, text is not null, title?.OldValue, title?.NewValue, title is not null,
                url?.OldValue, url?.NewValue, url is not null, confirmed, statement, check);
        }).ToList();
        return Result<IReadOnlyList<DescriptionRevision>>.Success(entries);
    }

    public async Task<IReadOnlyDictionary<string, PlainTitleInfo>> PlainTitlesAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        if (billNumbers.Count == 0)
        {
            return new Dictionary<string, PlainTitleInfo>();
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var found = await db.BillRecords.AsNoTracking().Shown()
            .Where(r => billNumbers.Contains(r.BillNumber) && r.PlainTitle != null)
            .Select(r => new { r.BillNumber, r.PlainTitle, r.DescriptionSource })
            .ToListAsync(cancellationToken);
        return found.ToDictionary(r => r.BillNumber, r => new PlainTitleInfo(r.PlainTitle!, r.DescriptionSource ?? DescriptionSources.Moderator), StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<DescriptionWrite>> DescriptionWritesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from v in db.Revisions.AsNoTracking()
                          join r in db.BillRecords.AsNoTracking().Shown() on v.EntityId equals r.Id
                          where v.EntityKind == "record" && v.Field == "description" && v.ChangedAt >= @from && v.ChangedAt < to
                          orderby v.ChangedAt
                          select new { r.BillNumber, v.ChangedAt, v.OldValue, v.NewValue, r.DescriptionSource })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new DescriptionWrite(
            r.BillNumber,
            r.ChangedAt,
            r.NewValue is null ? ImportLogEntryKinds.DescriptionRemoved
                : r.OldValue is null ? ImportLogEntryKinds.DescriptionWritten : ImportLogEntryKinds.DescriptionChanged,
            r.NewValue is null ? null : r.DescriptionSource)).ToList();
    }

    public async Task<Result<MyBillRecord>> MineAsync(string billNumber, Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var record = await recordsOfRequest.FindAsync(db, billNumber, cancellationToken);
        var facts = await participants.FindAsync(userId, cancellationToken);
        var reasonLimit = await settings.GetAsync(SettingKeys.AppealsReasonsPerPerson, cancellationToken);
        var endorsementLimit = await settings.GetAsync(SettingKeys.AppealsEndorsementsPerPerson, cancellationToken);
        if (record is null || record.Status == BillRecordStatuses.Rejected)
        {
            // Nothing of the person's on a bill without a record; on a hidden one nothing is shown (design 8.12.3).
            var bill = await bills.FindAsync(AppealReads.NormaliseBillNumber(billNumber), cancellationToken);
            return bill is null
                ? Error.NotFound("bill.not-found")
                : new MyBillRecord(null, [], AppealRules.Left(0, endorsementLimit), [], AppealRules.Left(0, reasonLimit), facts?.HasPositionConsent == true)
                {
                    HasPublishedReason = await PublishedAnyAsync(db, userId, cancellationToken),
                };
        }

        var side = await db.Positions.AsNoTracking()
            .Where(p => p.RecordId == record.Id && p.UserId == userId)
            .Select(p => p.Side)
            .FirstOrDefaultAsync(cancellationToken);
        var endorsed = await db.Endorsements.AsNoTracking()
            .Where(e => e.RecordId == record.Id && e.UserId == userId)
            .Select(e => e.ReasonId)
            .ToListAsync(cancellationToken);
        var mine = await db.Reasons.AsNoTracking()
            .Where(r => r.RecordId == record.Id && r.AuthorUserId == userId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
        var names = await reads.NamesAsync([userId], cancellationToken);
        var mineIds = mine.Select(r => r.Id).ToList();
        var endorsements = await AppealReads.EndorsementCountsAsync(db, mineIds, cancellationToken);
        var mentioned = await reads.MentionedAsync(mine, cancellationToken);

        // Owner, 2026-11-18: the person's own marks that do not count now (no side, or the other side's argument), for the
        // short note beside them; only ever the caller's own.
        var uncounted = (await db.Reasons.AsNoTracking()
                .Where(r => endorsed.Contains(r.Id))
                .Select(r => new { r.Id, r.Side })
                .ToListAsync(cancellationToken))
            .Where(r => !AppealRules.MarkCounts(side, r.Side))
            .Select(r => r.Id)
            .ToList();
        return new MyBillRecord(
            side,
            endorsed,
            AppealRules.Left(endorsed.Count, endorsementLimit),
            mine.Select(r => AppealReads.ToInfo(r, names, endorsements, mentioned: mentioned)).ToList(),
            AppealRules.Left(mine.Count(r => AppealRules.CountedReasonStatuses.Contains(r.Status)), reasonLimit),
            facts?.HasPositionConsent == true)
        {
            Editable = await EditableAsync(db, record, userId, facts, mine, cancellationToken),
            HiddenStatements = await HideStatementsAsync(db, ReportTargets.Reason, mine.Where(r => r.Status == ReasonStatuses.Hidden).Select(r => r.Id).ToList(), cancellationToken),
            Uncounted = uncounted,
            SupportedProposals = await db.ProposalSupports.AsNoTracking()
                .Where(s => s.RecordId == record.Id && s.UserId == userId).Select(s => s.ProposalId).ToListAsync(cancellationToken),
            HasPublishedReason = mine.Any(r => r.Status == ReasonStatuses.Published) || await PublishedAnyAsync(db, userId, cancellationToken),
        };
    }

    private static Task<bool> PublishedAnyAsync(AppealsDb db, Guid userId, CancellationToken cancellationToken) =>
        db.Reasons.AsNoTracking().AnyAsync(r => r.AuthorUserId == userId && r.Status == ReasonStatuses.Published, cancellationToken);

    /// <summary>
    /// The moderator's statement of the latest hiding of each given target (design 8.3: the one emailed to its author), for the
    /// author's own answer only (owner, 2026-11-17: the author sees their hidden text with it). Never who hid it.
    /// </summary>
    /// <param name="kind">The targets' kind (<see cref="ReportTargets"/>), so the lookup uses the actions' index on kind and target.</param>
    internal static async Task<IReadOnlyDictionary<Guid, string>> HideStatementsAsync(AppealsDb db, string kind, List<Guid> targetIds, CancellationToken ct)
    {
        if (targetIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var hides = await db.ModerationActions.AsNoTracking()
            .Where(m => m.TargetKind == kind && targetIds.Contains(m.TargetId) && m.Action == "hide")
            .Select(m => new { m.TargetId, m.Statement, m.CreatedAt })
            .ToListAsync(ct);
        return hides.GroupBy(h => h.TargetId)
            .Select(g => g.OrderByDescending(h => h.CreatedAt).First())
            .Where(h => !string.IsNullOrWhiteSpace(h.Statement))
            .ToDictionary(h => h.TargetId, h => h.Statement!);
    }

    /// <summary>
    /// The person's own arguments they may edit now (design 8.2, owner 2026-11-17), by the rules the edit is checked by: the
    /// record open, no writing restriction, and nobody reacted (comments counted whatever their state; every "Man svarbu",
    /// counted or not, owner 2026-11-18).
    /// </summary>
    private async Task<IReadOnlyList<Guid>> EditableAsync(
        AppealsDb db, BillRecord record, Guid userId, ParticipantFacts? facts, List<Reason> mine, CancellationToken ct)
    {
        if (mine.Count == 0 || facts is null || MpAccounts.Refusal(facts) is not null || await NotOpenAsync(record, ct) is not null
            || await RestrictedAsync(db, userId, ct) is not null)
        {
            return [];
        }

        var ids = mine.Select(r => r.Id).ToList();
        var endorsements = await AppealReads.ReactionCountsAsync(db, ids, ct);
        var comments = await db.Comments.AsNoTracking()
            .Where(c => c.TargetKind == CommentKinds.Reason && ids.Contains(c.TargetId))
            .GroupBy(c => c.TargetId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return mine.Where(r => AppealRules.CheckEdit(r.Status, isAuthor: true, endorsements.GetValueOrDefault(r.Id), comments.GetValueOrDefault(r.Id)) is null)
            .Select(r => r.Id).ToList();
    }

    public async Task<Result<bool>> TakePositionAsync(string billNumber, Guid userId, string side, CancellationToken cancellationToken)
    {
        if (AppealRules.CheckSide(side) is { } invalid)
        {
            return RuleErrors.Of(invalid);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.PersonAsync(db, userId, cancellationToken);

        // Read after the lock: a consent withdrawn a moment ago is seen here (IPositionErasure takes the same lock).
        var participant = await participants.FindAsync(userId, cancellationToken);
        if (participant is null)
        {
            return Error.Forbidden("member.required");
        }

        // Design 8.5.4: the MP's own account takes no side.
        if (MpAccounts.Refusal(participant) is { } mpAccount)
        {
            return mpAccount;
        }

        if (!participant.HasPositionConsent)
        {
            return Error.Conflict("consent.required");
        }

        var record = await OpenRecordAsync(db, billNumber, cancellationToken);
        if (!record.IsSuccess)
        {
            return record.Error!;
        }

        var now = clock.GetUtcNow();
        var position = await db.Positions.FirstOrDefaultAsync(p => p.RecordId == record.Value.Id && p.UserId == userId, cancellationToken);
        if (position is null)
        {
            db.Positions.Add(new Position
            {
                RecordId = record.Value.Id,
                UserId = userId,
                Side = side,
                CreatedAt = now,
                ChangedAt = now,
                MemberSince = participant.MemberSince,
            });
        }
        else if (position.Side != side)
        {
            // Overwritten in place: no earlier side is kept anywhere (design 5.3). The person's "Man svarbu" marks stay; which
            // of them count follows the new side when they are counted (owner, 2026-11-18, AppealRules.MarkCounts).
            position.Side = side;
            position.ChangedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        if (position is null || position.ChangedAt == now)
        {
            // Design 8.12.5: a side taken or changed is the bill's activity (the time only, never who).
            await RecordActivity.TouchAsync(db, record.Value.Id, now, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return position is null;
    }

    public async Task<Result<Unit>> ClearPositionAsync(string billNumber, Guid userId, string? side, CancellationToken cancellationToken)
    {
        if (side is not null && AppealRules.CheckSide(side) is { } invalid)
        {
            return RuleErrors.Of(invalid);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.PersonAsync(db, userId, cancellationToken);

        // Clearing creates nothing: on a bill without a record there is no side to clear.
        var record = await AppealReads.FindRecordAsync(db, billNumber, tracking: false, cancellationToken);
        if (record is null)
        {
            return await bills.FindAsync(AppealReads.NormaliseBillNumber(billNumber), cancellationToken) is null ? Error.NotFound("bill.not-found") : Result.Ok();
        }

        if (await NotOpenAsync(record, cancellationToken) is { } notOpen)
        {
            return notOpen;
        }

        // Owner, 2026-11-18: withdrawing a side deletes no "Man svarbu" (they stop counting until a side is taken again), and
        // a withdrawal of a side the person no longer has (a late second press, another tab) changes nothing.
        var current = await db.Positions.Where(p => p.RecordId == record.Id && p.UserId == userId).Select(p => p.Side).FirstOrDefaultAsync(cancellationToken);
        if (AppealRules.WithdrawalApplies(current, side)
            && await db.Positions.Where(p => p.RecordId == record.Id && p.UserId == userId && p.Side == current).ExecuteDeleteAsync(cancellationToken) > 0)
        {
            // Design 8.12.5: a side withdrawn is the bill's activity too.
            await RecordActivity.TouchAsync(db, record.Id, clock.GetUtcNow(), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task<IReadOnlyList<PublicProfileFacts>> MentionableWritersAsync(string billNumber, Guid reader, CancellationToken cancellationToken)
    {
        // Enough of the latest texts to find them among; a long discussion is not read whole.
        const int latest = 200;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var number = AppealReads.NormaliseBillNumber(billNumber);
        var written = await (from r in db.Reasons.AsNoTracking()
                             join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                             where a.BillNumber == number && r.Status == ReasonStatuses.Published && r.AuthorUserId != reader
                             orderby r.CreatedAt descending
                             select new { User = r.AuthorUserId, At = r.CreatedAt }).Take(latest).ToListAsync(cancellationToken);
        var said = await MemberTexts.ShownOfAsync(
            db,
            await db.Comments.AsNoTracking()
                .Where(c => c.BillNumber == number && c.Status == CommentStatuses.Published && c.SpeaksAs == CommentVoices.Person && c.AuthorUserId != null && c.AuthorUserId != reader)
                .OrderByDescending(c => c.CreatedAt).Take(latest).ToListAsync(cancellationToken),
            cancellationToken);
        var people = written.Concat(said.Select(c => new { User = c.AuthorUserId!.Value, At = c.CreatedAt })).OrderByDescending(t => t.At).Select(t => t.User).Distinct().ToList();
        var known = await profiles.ForAccountsAsync(people, cancellationToken);
        return people.Select(id => known.GetValueOrDefault(id)).OfType<PublicProfileFacts>().Where(p => p.Mentionable).Take(PersonMentionLimits.OnBill).ToList();
    }

    public async Task<Result<IReadOnlyList<ReasonInfo>>> FindSimilarAsync(string billNumber, NewReason request, CancellationToken cancellationToken)
    {
        if (await ReasonTextErrorAsync(request, cancellationToken) is { } broken)
        {
            return broken;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var record = await recordsOfRequest.FindAsync(db, billNumber, cancellationToken);
        if (record is null)
        {
            // An active bill nobody wrote on has nothing similar yet.
            var bill = await records.ActiveBillAsync(billNumber, cancellationToken);
            return bill.IsSuccess ? Result<IReadOnlyList<ReasonInfo>>.Success([]) : bill.Error!;
        }

        if (record.Status != BillRecordStatuses.Open)
        {
            return Error.Conflict("record.not-open");
        }

        var existing = await db.Reasons.AsNoTracking()
            .Where(r => r.RecordId == record.Id && r.Side == request.Side && r.Status == ReasonStatuses.Published)
            .ToListAsync(cancellationToken);
        var similar = ReasonSimilarity.MostSimilar(AppealRules.NormaliseText(request.Text), existing, r => r.Text);
        var names = await reads.NamesAsync(similar.Select(r => r.AuthorUserId), cancellationToken);
        var endorsements = await AppealReads.EndorsementCountsAsync(db, similar.Select(r => r.Id).ToList(), cancellationToken);
        var mentioned = await reads.MentionedAsync(similar, cancellationToken);
        return Result<IReadOnlyList<ReasonInfo>>.Success(similar.Select(r => AppealReads.ToInfo(r, names, endorsements, mentioned: mentioned)).ToList());
    }

    /// <summary>
    /// What pre-screening finds in an argument (design 8.3): the rules every screened text has, and an argument with fewer words
    /// than <c>Appeals:MinReasonWords</c> is too short (owner, 2026-11-17: arguments only). Any flag makes it wait for a moderator.
    /// </summary>
    private async Task<IReadOnlyList<string>> ReasonFlagsAsync(string text, CancellationToken ct)
    {
        var flags = (await screening.ScreenAsync(text, ct)).ToList();
        if (ReasonWords.TooShort(text, await settings.GetAsync(SettingKeys.AppealsMinReasonWords, ct)))
        {
            flags.Add(ScreeningFlags.TooShort);
        }

        return flags;
    }

    /// <summary>
    /// The side and the text of an argument against the rules, with the length the setting allows now (design 8.2, 6.8:
    /// checked here for every caller); a too-long text's error names that number.
    /// </summary>
    private async Task<Error?> ReasonTextErrorAsync(NewReason request, CancellationToken cancellationToken)
    {
        var maxLength = await settings.GetAsync(SettingKeys.TextsMaxLength, cancellationToken);
        return FirstBroken(AppealRules.CheckSide(request.Side), AppealRules.CheckReasonText(request.Text, maxLength)) switch
        {
            null => null,
            "reason.too-long" => RuleErrors.Of("reason.too-long") with { Numbers = [MemberTextLength.Allowed(maxLength)] },
            var broken => RuleErrors.Of(broken),
        };
    }

    public async Task<Result<ReasonCreated>> WriteReasonAsync(string billNumber, Guid userId, NewReason request, CancellationToken cancellationToken)
    {
        if (await ReasonTextErrorAsync(request, cancellationToken) is { } broken)
        {
            return broken;
        }

        var text = AppealRules.NormaliseText(request.Text);
        var flags = await ReasonFlagsAsync(text, cancellationToken);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.PersonAsync(db, userId, cancellationToken);
        var author = await participants.FindAsync(userId, cancellationToken);
        if (author is null)
        {
            return Error.Forbidden("member.required");
        }

        // Design 8.5.4: the MP's own account writes no argument; the MP speaks through the response.
        if (MpAccounts.Refusal(author) is { } mpAccount)
        {
            return mpAccount;
        }

        if (await RestrictedAsync(db, userId, cancellationToken) is { } restricted)
        {
            return restricted;
        }

        var record = await OpenRecordAsync(db, billNumber, cancellationToken);
        if (!record.IsSuccess)
        {
            return record.Error!;
        }

        var named = await reads.NameableProposalsAsync(request.ProposalIds, record.Value.BillNumber, cancellationToken);
        if (!named.IsSuccess)
        {
            return named.Error!;
        }

        var mentioned = await reads.MentionablePeopleAsync(userId, request.MpSlugs, request.ProfileIds, [], cancellationToken);
        if (!mentioned.IsSuccess)
        {
            return mentioned.Error!;
        }

        // Either side, whatever the author's own (design 8.2): the position is not read, and writing never stores one.
        var counted = AppealRules.CountedReasonStatuses.ToList();
        var written = await db.Reasons.CountAsync(r => r.RecordId == record.Value.Id && r.AuthorUserId == userId && counted.Contains(r.Status), cancellationToken);
        var limit = await settings.GetAsync(SettingKeys.AppealsReasonsPerPerson, cancellationToken);
        if (AppealRules.CheckNewReason(request.Side, written, limit) is { } refused)
        {
            return RuleErrors.Of(refused);
        }

        var reason = new Reason
        {
            Id = Ids.New(clock),
            RecordId = record.Value.Id,
            Side = request.Side,
            AuthorUserId = userId,
            Text = text,
            ProposalIds = named.Value,
            MpIds = mentioned.Value.MpIds,
            ProfileIds = mentioned.Value.ProfileIds,
            Status = flags.Count > 0 ? ReasonStatuses.Pending : ReasonStatuses.Published,
            ScreeningFlags = [.. flags],
            CreatedAt = clock.GetUtcNow(),
        };
        reason.FirstPublicAt = reason.Status == ReasonStatuses.Published ? reason.CreatedAt : null;
        db.Reasons.Add(reason);
        await db.SaveChangesAsync(cancellationToken);
        if (reason.FirstPublicAt is { } published)
        {
            // Design 8.12.5: an argument published is the bill's activity; one waiting for a moderator is not yet.
            await RecordActivity.TouchAsync(db, record.Value.Id, published, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new ReasonCreated(reason.Id, reason.Status);
    }

    /// <summary>
    /// The author edits their argument's text, side and named proposals (design 8.2, 8.33.7, owner 2026-11-17) while the record is open and nobody has
    /// reacted to it (<see cref="AppealRules.CheckEdit"/>), checked under the argument's lock, which "Man svarbu" and a comment
    /// under it take too. The new text keeps the rules of writing (the length, pre-screening: a flagged edit waits for a
    /// moderator again); the moderator's "seen" goes, since nobody has seen these words; the similar arguments are not asked
    /// again. No earlier text is kept; the audit says that an edit happened, never the text or the side.
    /// </summary>
    public async Task<Result<ReasonCreated>> EditReasonAsync(Guid reasonId, Guid userId, NewReason request, CancellationToken cancellationToken)
    {
        if (await ReasonTextErrorAsync(request, cancellationToken) is { } broken)
        {
            return broken;
        }

        var text = AppealRules.NormaliseText(request.Text);
        var flags = await ReasonFlagsAsync(text, cancellationToken);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.PersonAsync(db, userId, cancellationToken);
        await AdvisoryLocks.ReasonAsync(db, reasonId, cancellationToken);
        var author = await participants.FindAsync(userId, cancellationToken);
        if (author is null)
        {
            return Error.Forbidden("member.required");
        }

        if (MpAccounts.Refusal(author) is { } mpAccount)
        {
            return mpAccount;
        }

        var reason = await db.Reasons.FirstOrDefaultAsync(r => r.Id == reasonId, cancellationToken);
        if (reason is null)
        {
            return RuleErrors.Of("reason.not-found");
        }

        // Whose and in what state first (the reactions are counted once the record is known to be open).
        if (AppealRules.CheckEdit(reason.Status, reason.AuthorUserId == userId, endorsements: 0, comments: 0) is { } refused)
        {
            return RuleErrors.Of(refused);
        }

        if (await RestrictedAsync(db, userId, cancellationToken) is { } restricted)
        {
            return restricted;
        }

        var record = await db.BillRecords.AsNoTracking().FirstAsync(a => a.Id == reason.RecordId, cancellationToken);
        if (await NotOpenAsync(record, cancellationToken) is { } notOpen)
        {
            return notOpen;
        }

        var endorsements = await db.Endorsements.CountAsync(e => e.ReasonId == reasonId, cancellationToken);
        var comments = await db.Comments.CountAsync(c => c.TargetKind == CommentKinds.Reason && c.TargetId == reasonId, cancellationToken);
        if (AppealRules.CheckEdit(reason.Status, isAuthor: true, endorsements, comments) is { } reacted)
        {
            return RuleErrors.Of(reacted);
        }

        var named = await reads.NameableProposalsAsync(request.ProposalIds, record.BillNumber, cancellationToken);
        if (!named.IsSuccess)
        {
            return named.Error!;
        }

        var mentioned = await reads.MentionablePeopleAsync(userId, request.MpSlugs, request.ProfileIds, reason.MpIds, cancellationToken);
        if (!mentioned.IsSuccess)
        {
            return mentioned.Error!;
        }

        var now = clock.GetUtcNow();
        reason.Side = request.Side;
        reason.Text = text;
        reason.ProposalIds = named.Value;
        reason.MpIds = mentioned.Value.MpIds;
        reason.ProfileIds = mentioned.Value.ProfileIds;
        reason.ScreeningFlags = [.. flags];
        reason.Status = AppealRules.StatusAfterEdit(reason.Status, flags.Count > 0);
        reason.SeenAt = null;
        reason.EditedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        if (reason.Status == ReasonStatuses.Published)
        {
            // Design 8.12.5: an argument changed in public is the bill's activity; one waiting for a moderator is not.
            await RecordActivity.TouchAsync(db, record.Id, now, cancellationToken);
        }

        await audit.WriteAsync(
            new AuditEntry(
                "reason.edited", userId, "member", "reason:" + reasonId,
                System.Text.Json.JsonSerializer.SerializeToElement(new { bill = record.BillNumber }, System.Text.Json.JsonSerializerOptions.Web),
                null),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new ReasonCreated(reason.Id, reason.Status);
    }

    public async Task<Result<string>> EndorseAsync(Guid reasonId, Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.PersonAsync(db, userId, cancellationToken);

        // Under the argument's lock, which its author's edit takes: a mark never crosses an edit (design 8.2).
        await AdvisoryLocks.ReasonAsync(db, reasonId, cancellationToken);

        // Read after the lock: a consent withdrawn a moment ago is seen here (IPositionErasure takes the same lock).
        var participant = await participants.FindAsync(userId, cancellationToken);
        if (participant is null)
        {
            return Error.Forbidden("member.required");
        }

        // Design 8.5.4: the MP's own account gives no "Man svarbu".
        if (MpAccounts.Refusal(participant) is { } mpAccount)
        {
            return mpAccount;
        }

        var reason = await db.Reasons.AsNoTracking().FirstOrDefaultAsync(r => r.Id == reasonId && r.Status == ReasonStatuses.Published, cancellationToken);
        var record = reason is null ? null : await db.BillRecords.AsNoTracking().FirstOrDefaultAsync(a => a.Id == reason.RecordId, cancellationToken);
        if (reason is null || record is null || record.Status != BillRecordStatuses.Open)
        {
            return Error.NotFound("reason.not-found");
        }

        if (await NotOpenAsync(record, cancellationToken) is { } notOpen)
        {
            return notOpen;
        }

        if (await db.Endorsements.AnyAsync(e => e.ReasonId == reasonId && e.UserId == userId, cancellationToken))
        {
            return record.BillNumber;
        }

        // Either side, with or without one's own (owner, 2026-11-18): the side decides only whether the mark counts, when the
        // marks are counted. The limit counts every mark of the person on the bill.
        var already = await db.Endorsements.CountAsync(e => e.RecordId == record.Id && e.UserId == userId, cancellationToken);
        var limit = await settings.GetAsync(SettingKeys.AppealsEndorsementsPerPerson, cancellationToken);
        if (AppealRules.CheckEndorsement(reason.AuthorUserId == userId, participant.HasPositionConsent, already, limit) is { } refused)
        {
            return RuleErrors.Of(refused);
        }

        db.Endorsements.Add(new Endorsement { ReasonId = reasonId, UserId = userId, RecordId = record.Id, CreatedAt = clock.GetUtcNow() });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return record.BillNumber;
    }

    public async Task<Result<string>> RemoveEndorsementAsync(Guid reasonId, Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.PersonAsync(db, userId, cancellationToken);
        var recordId = await db.Reasons.Where(r => r.Id == reasonId).Select(r => (Guid?)r.RecordId).FirstOrDefaultAsync(cancellationToken);
        if (recordId is null)
        {
            return Error.NotFound("reason.not-found");
        }

        var record = await db.BillRecords.AsNoTracking().FirstAsync(a => a.Id == recordId, cancellationToken);
        if (await NotOpenAsync(record, cancellationToken) is { } notOpen)
        {
            return notOpen;
        }

        await db.Endorsements.Where(e => e.ReasonId == reasonId && e.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return record.BillNumber;
    }

    /// <summary>
    /// The author withdraws their own argument (design 8.2, decided 2026-11-13), while the bill is open: the row is
    /// deleted with its "Man svarbu" marks, arguments once merged into it stay merged but point nowhere, and open reports
    /// on it are closed. A summary already made keeps its frozen text. The audit entry names the bill, not the text or
    /// the side. Someone else's argument: <c>reason.author-only</c>; a hidden, merged or unknown one: not found; on a
    /// record that is not open (closed or hidden) or a finished bill: <c>record.not-open</c>.
    /// </summary>
    public async Task<Result<Unit>> WithdrawReasonAsync(Guid reasonId, Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.PersonAsync(db, userId, cancellationToken);

        // Under the argument's lock, which "Man svarbu", a comment under it and a moderator's action take too: none of them
        // lands after the withdrawal deleted what it would attach to (design 8.2).
        await AdvisoryLocks.ReasonAsync(db, reasonId, cancellationToken);
        var counted = AppealRules.CountedReasonStatuses.ToList();
        var reason = await db.Reasons.FirstOrDefaultAsync(r => r.Id == reasonId && counted.Contains(r.Status), cancellationToken);
        if (reason is null)
        {
            return Error.NotFound("reason.not-found");
        }

        if (reason.AuthorUserId != userId)
        {
            return Error.Forbidden("reason.author-only");
        }

        var record = await db.BillRecords.AsNoTracking().FirstAsync(a => a.Id == reason.RecordId, cancellationToken);
        if (await NotOpenAsync(record, cancellationToken) is { } notOpen)
        {
            return notOpen;
        }

        var now = clock.GetUtcNow();
        await db.Endorsements.Where(e => e.ReasonId == reasonId).ExecuteDeleteAsync(cancellationToken);
        await db.Reasons.Where(r => r.MergedIntoId == reasonId).ExecuteUpdateAsync(s => s.SetProperty(r => r.MergedIntoId, (Guid?)null), cancellationToken);
        // Owner, 2026-11-17: whoever reported it, or a comment under it, is told it was withdrawn or went with it.
        await notices.TellAsync(db, transaction, reasonId, ReportOutcomes.Withdrawn, null, cancellationToken);
        await notices.TellForCommentsUnderAsync(db, transaction, CommentKinds.Reason, [reasonId], cancellationToken);
        await ModerationRecorder.CloseReportsAsync(db, reasonId, now, cancellationToken);

        // Design 8.23.7: its discussion goes with it, as its "Man svarbu" marks do.
        await CommentCascade.DeleteForTargetsAsync(db, CommentKinds.Reason, [reasonId], now, cancellationToken);
        db.Reasons.Remove(reason);
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(
            new AuditEntry(
                "reason.withdrawn", userId, "member", "reason:" + reasonId,
                System.Text.Json.JsonSerializer.SerializeToElement(new { bill = record.BillNumber }, System.Text.Json.JsonSerializerOptions.Web),
                null),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task<MyRestriction?> MyRestrictionAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var holding = (await WritingRestrictionReads.HoldingAsync(db, userId, clock.GetUtcNow(), cancellationToken))
            .OrderBy(w => w.EndsAt is null ? 0 : 1)
            .ThenByDescending(w => w.EndsAt)
            .FirstOrDefault();
        return holding is null ? null : new MyRestriction(WritingRules.Until(holding.EndsAt), holding.Statement);
    }

    /// <summary>The MP the account speaks for (the MP's own account or an office member), if any.</summary>
    private async Task<long?> SpeaksForAsync(Guid userId, CancellationToken ct) =>
        (await links.SpeaksForAsync([userId], ct)).TryGetValue(userId, out var person) ? person : null;

    /// <summary>
    /// A moderator's restriction on writing (design 8.3) blocks what the person writes for others to read: arguments and
    /// date flags. Never sides, marks, reports or anything about the account.
    /// </summary>
    private async Task<Error?> RestrictedAsync(AppealsDb db, Guid userId, CancellationToken ct) =>
        await WritingRestrictionReads.IsRestrictedAsync(db, userId, clock.GetUtcNow(), ct) ? Error.Forbidden("writing.restricted") : null;

    public async Task<Result<Unit>> ReportAsync(Guid userId, NewReport request, CancellationToken cancellationToken)
    {
        if (!ReportGrounds.For(request.TargetKind).Contains(request.Ground))
        {
            return Error.Validation("report.ground", "ground");
        }

        var text = string.IsNullOrWhiteSpace(request.Text) ? null : AppealRules.NormaliseText(request.Text);
        if (text is { Length: > ReportLimits.TextMaxLength })
        {
            return Error.Validation("report.too-long", "text");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        Guid? recordId;

        // Owner, 2026-11-17: nobody reports their own text: an argument or a comment they wrote, the statement of an organisation
        // they represent, the response of the MP they speak for, a comment in either voice. (An organisation is not a text.)
        var own = false;
        var represented = await db.OrganisationRepresentatives.AsNoTracking()
            .Where(r => r.UserId == userId && r.EndedAt == null).Select(r => r.OrganisationId).ToListAsync(cancellationToken);
        switch (request.TargetKind)
        {
            case ReportTargets.Record:
                // What is reported on a bill's record is its description (design 8.13): a record without one has nothing to report.
                var record = await db.BillRecords.AsNoTracking().FirstOrDefaultAsync(a => a.Id == request.TargetId, cancellationToken);
                if (record is null || !RecordRules.IsShown(record.Status) || record.Description.Length == 0)
                {
                    return Error.NotFound("report.target-not-found");
                }

                recordId = record.Id;
                break;
            case ReportTargets.Reason:
                var reason = await db.Reasons.AsNoTracking().FirstOrDefaultAsync(r => r.Id == request.TargetId && r.Status == ReasonStatuses.Published, cancellationToken);
                if (reason is null)
                {
                    return Error.NotFound("report.target-not-found");
                }

                recordId = reason.RecordId;
                own = reason.AuthorUserId == userId;
                break;
            case ReportTargets.Organisation:
                // Design 8.14.14: an organisation shown on the site; a blocked or closed one is shown nowhere.
                if (!await db.Organisations.AnyAsync(o => o.Id == request.TargetId && o.Status == OrganisationStatuses.Active, cancellationToken))
                {
                    return Error.NotFound("report.target-not-found");
                }

                recordId = null;
                break;
            case ReportTargets.Statement:
                if (await db.OrganisationStatements.Shown(db.Organisations).FirstOrDefaultAsync(s => s.Id == request.TargetId, cancellationToken) is not { } statement)
                {
                    return Error.NotFound("report.target-not-found");
                }

                recordId = null;
                own = statement.WrittenByUserId == userId || represented.Contains(statement.OrganisationId);
                break;
            case ReportTargets.Comment:
                // Design 8.23.8: a comment that is shown (published, its target shown, its bill's record not hidden).
                if (!await CommentsService.IsShownAsync(db, request.TargetId, cancellationToken))
                {
                    return Error.NotFound("report.target-not-found");
                }

                recordId = null;
                var comment = await db.Comments.AsNoTracking().FirstAsync(c => c.Id == request.TargetId, cancellationToken);
                own = NewsRules.OwnComment(comment.AuthorUserId, comment.OrganisationId, comment.SeimasPersonId, userId, represented.ToHashSet(), await SpeaksForAsync(userId, cancellationToken));
                break;
            case ReportTargets.Response:
                // Design 8.5.5: an MP's response that is shown (published, or withdrawn with its versions).
                if (await db.MpResponses.AsNoTracking().FirstOrDefaultAsync(r => r.Id == request.TargetId && (r.Status == ResponseStatuses.Published || r.Status == ResponseStatuses.Withdrawn), cancellationToken) is not { } response)
                {
                    return Error.NotFound("report.target-not-found");
                }

                recordId = null;
                own = NewsRules.OwnResponse(response.WrittenByUserId, response.SeimasPersonId, userId, await SpeaksForAsync(userId, cancellationToken));
                break;
            default:
                return Error.Validation("report.target", "targetKind");
        }

        if (await participants.FindAsync(userId, cancellationToken) is null)
        {
            return Error.Forbidden("member.required");
        }

        if (AppealRules.CheckReport(own) is { } ownText)
        {
            return RuleErrors.Of(ownText);
        }

        // One open report per person and target; reporting again changes nothing.
        if (await db.Reports.AnyAsync(r => r.TargetId == request.TargetId && r.ReporterUserId == userId && r.Status == "open", cancellationToken))
        {
            return Result.Ok();
        }

        db.Reports.Add(new Report
        {
            Id = Ids.New(clock),
            TargetKind = request.TargetKind,
            TargetId = request.TargetId,
            RecordId = recordId,
            ReporterUserId = userId,
            Ground = request.Ground,
            Text = text,
            CreatedAt = clock.GetUtcNow(),
        });

        // The same person reported the same thing twice at once: one report stands.
        await SaveIgnoringDuplicateAsync(db, cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<Unit>> FlagDateAsync(string billNumber, Guid userId, NewFlag request, CancellationToken cancellationToken)
    {
        if (!FlagKinds.All.Contains(request.Kind))
        {
            return Error.Validation("flag.kind", "kind");
        }

        if (!FlagKinds.IsLink(request.Link))
        {
            return Error.Validation("flag.link", "link");
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : AppealRules.NormaliseText(request.Note);
        if (note is { Length: > 1000 })
        {
            return Error.Validation("flag.note", "note");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // Participants only (design 8.4): someone with a side on the bill, so a bill without a record has none.
        var record = await AppealReads.FindRecordAsync(db, billNumber, tracking: false, cancellationToken);
        if (record is null)
        {
            return await bills.FindAsync(AppealReads.NormaliseBillNumber(billNumber), cancellationToken) is null
                ? Error.NotFound("bill.not-found")
                : Error.Conflict("flag.participants-only");
        }

        if (record.Status != BillRecordStatuses.Open)
        {
            return Error.Conflict("record.not-open");
        }

        if (!await db.Positions.AnyAsync(p => p.RecordId == record.Id && p.UserId == userId, cancellationToken))
        {
            return Error.Conflict("flag.participants-only");
        }

        if (await RestrictedAsync(db, userId, cancellationToken) is { } restricted)
        {
            return restricted;
        }

        if (await db.Flags.AnyAsync(f => f.RecordId == record.Id && f.ReporterUserId == userId && f.Status == "open", cancellationToken))
        {
            return Result.Ok();
        }

        db.Flags.Add(new Flag
        {
            Id = Ids.New(clock),
            RecordId = record.Id,
            Kind = request.Kind,
            Link = request.Link.Trim(),
            Note = note,
            ProposedDate = request.Date,
            ReporterUserId = userId,
            CreatedAt = clock.GetUtcNow(),
        });

        // One open flag per person and bill (a unique index): a second sent at the same moment changes nothing.
        await SaveIgnoringDuplicateAsync(db, cancellationToken);
        return Result.Ok();
    }

    /// <summary>Saves; a row refused by a unique index (the same thing sent twice at once) is dropped, as if sent once.</summary>
    private static async Task SaveIgnoringDuplicateAsync(AppealsDb db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// The bill's open record for a member taking part, created if the bill is active and has none (design 8.12.1). A
    /// closed or hidden record and a finished bill refuse with <c>record.not-open</c>.
    /// </summary>
    private async Task<Result<BillRecord>> OpenRecordAsync(AppealsDb db, string billNumber, CancellationToken ct)
    {
        var record = await records.EnsureAsync(db, billNumber, ct);
        if (!record.IsSuccess)
        {
            return record.Error!;
        }

        return await NotOpenAsync(record.Value, ct) is { } notOpen ? notOpen : record.Value;
    }

    /// <summary>
    /// Taking part on an existing record (design 8.12.1, 6.8): refused with <c>record.not-open</c> unless the record is
    /// open and the Seimas has not finished the bill, whether or not the hourly job has closed the record yet.
    /// </summary>
    private async Task<Error?> NotOpenAsync(BillRecord record, CancellationToken ct) =>
        RecordRules.CheckParticipation(record.Status, await records.IsFinishedAsync(record, record.BillNumber, ct)) is { } refused
            ? RuleErrors.Of(refused)
            : null;

    private async Task<BillRecordInfo> InfoAsync(AppealsDb db, BillRecord record, CancellationToken ct)
    {
        var bill = await reads.BillAsync(record.BillNumber, ct);
        var threshold = await reads.ThresholdSettingsAsync(ct);
        if (record.Status == BillRecordStatuses.Rejected)
        {
            // Taking part is closed by the moderators (design 8.12.3): the bill and the statement, nothing of the record.
            var statement = await db.ModerationActions.AsNoTracking()
                .Where(m => m.TargetKind == ReportTargets.Record && m.TargetId == record.Id && m.Action == "hide")
                .OrderByDescending(m => m.CreatedAt)
                .Select(m => m.Statement)
                .FirstOrDefaultAsync(ct);
            return new BillRecordInfo(
                record.Id, bill, record.Status, "", null, null, null, SideCounts.None, AppealReads.Threshold(null, SideCounts.None, threshold), [], null, null, null, null,
                statement ?? "");
        }

        var counts = (await reads.ShownCountsAsync(db, [record], ct))[record.Id];

        // Owner, 2026-11-19: the answer carries each side's first page only (two, design 8.12.1) and how many each side has; the
        // rest is read a page at a time (ReasonsAsync), so a bill with many arguments is not sent whole. Both sides come from
        // one list of the record's arguments and one count of its marks, and their rows, names, profiles and comment counts are
        // read once for both pages.
        var order = await ReasonOrderAsync(db, record.Id, side: null, ct);
        var pages = await ReasonPagesAsync(db, order, [Sides.For, Sides.Against], 0, ReasonPages.First, ct);
        var (forPage, againstPage) = (pages[0], pages[1]);

        var reported = record.Description.Length > 0 && await DescriptionReportedAsync(db, record.Id, ct);
        var fromNote = record.Description.Length > 0 && RecordRules.IsFromExplanatoryNote(record.DescriptionUrl, record.ExplanatoryNoteUrl);

        return new BillRecordInfo(
            record.Id,
            bill,
            record.Status,
            record.Description,
            record.Description.Length == 0 ? null : record.DescriptionSource,
            record.Description.Length == 0 ? null : record.DescriptionUrl,
            record.Description.Length == 0 ? null : record.DescriptionAt,
            counts,
            AppealReads.Threshold(record, counts, threshold),
            [.. forPage.Items, .. againstPage.Items],
            record.Status == BillRecordStatuses.Open ? await reads.SurgeAsync(db, record.Id, ct) : null,
            record.ClosingVoteId,
            record.ClosedAt,
            record.Status == BillRecordStatuses.Closed ? null : (await agenda.ForBillsAsync([record.BillNumber], ct)).GetValueOrDefault(record.BillNumber),
            null,
            forPage.Cards,
            new ReasonTotals(forPage.Total, againstPage.Total),
            record.Status == BillRecordStatuses.Closed ? record.ClosedReason : null,
            record.Status == BillRecordStatuses.Closed ? record.ClosedDecidedOn : null,
            record.Status == BillRecordStatuses.Closed ? record.ClosedSourceUrl : null,
            record.Description.Length == 0 ? null : record.PlainTitle,
            reported,
            record.Description.Length == 0 ? null : record.DescriptionCheckedAt,
            AppealReads.BroadInterestOf(record))
        {
            DescriptionFromNote = fromNote,
            DescriptionCompared = await descriptionChecks.IsComparedAsync(db, record, ct),
            Tags = BillTags.Of(record),
        };
    }

    public async Task<Result<ReasonPage>> ReasonsAsync(string billNumber, string side, string? cursor, int? limit, CancellationToken cancellationToken)
    {
        if (!Sides.IsSide(side))
        {
            return Error.Validation("side.invalid", "side");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // Only a shown record's arguments (a hidden one shows nothing of itself, design 8.12.3); a bill nobody took part in has none.
        if (await recordsOfRequest.FindAsync(db, billNumber, cancellationToken) is not { } record || record.Status == BillRecordStatuses.Rejected)
        {
            return Error.NotFound("record.not-found");
        }

        return (await ReasonPagesAsync(db, await ReasonOrderAsync(db, record.Id, side, cancellationToken), [side], ReasonPages.Offset(cursor), ReasonPages.Limit(limit), cancellationToken))[0];
    }

    public async Task<Result<ReasonOnBill>> ReasonAsync(Guid reasonId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var found = await (from r in db.Reasons.AsNoTracking()
                           join a in db.BillRecords.AsNoTracking().Shown() on r.RecordId equals a.Id
                           where r.Id == reasonId && r.Status == ReasonStatuses.Published
                           select new { Reason = r, a.BillNumber })
            .FirstOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            // The same answer for a hidden, waiting, withdrawn and unknown argument, and one on a hidden record.
            return Error.NotFound("reason.not-found");
        }

        var (items, cards) = await ReasonInfosAsync(db, [found.Reason], cancellationToken);
        return new ReasonOnBill(found.BillNumber, items[0], cards);
    }

    /// <summary>
    /// The order of a record's published arguments (owner, 2026-11-19), of one side or of both: the counted "Man svarbu" marks
    /// (<see cref="AppealReads.CountedMarksOnRecordAsync"/>: the giver's current side is the argument's), most first, then the
    /// oldest first, then by id (ordinal, as PostgreSQL orders a uuid), so pages follow on without a gap while nothing
    /// changes. Two queries however many arguments and marks the record has: the arguments' ids and times, and the marks
    /// counted once for all of them (a bill page used to count them again for every page it read).
    /// </summary>
    private static async Task<ReasonOrder> ReasonOrderAsync(AppealsDb db, Guid recordId, string? side, CancellationToken ct)
    {
        var shown = db.Reasons.AsNoTracking().Where(r => r.RecordId == recordId && r.Status == ReasonStatuses.Published);
        if (side is not null)
        {
            shown = shown.Where(r => r.Side == side);
        }

        var rows = await shown.Select(r => new ReasonOrderRow(r.Id, r.Side, r.CreatedAt)).ToListAsync(ct);
        var marks = rows.Count == 0 ? [] : await AppealReads.CountedMarksOnRecordAsync(db, recordId, ct);
        var ordered = rows
            .OrderByDescending(r => marks.GetValueOrDefault(r.Id))
            .ThenBy(r => r.CreatedAt)
            .ThenBy(r => r.Id.ToString("D"), StringComparer.Ordinal)
            .ToList();
        return new ReasonOrder(ordered, marks);
    }

    /// <summary>
    /// The same page of each side's published arguments in <paramref name="order"/>, one per side in the order given; only the
    /// pages' own rows are read in full, together, with their names, profiles and comment counts read once for all of them.
    /// Every page carries the cards of all the pages' authors.
    /// </summary>
    private async Task<IReadOnlyList<ReasonPage>> ReasonPagesAsync(AppealsDb db, ReasonOrder order, IReadOnlyList<string> sides, int offset, int limit, CancellationToken ct)
    {
        var ofSides = sides.Select(side => order.Rows.Where(r => r.Side == side).ToList()).ToList();
        var idsOf = ofSides.Select(rows => rows.Skip(offset).Take(limit).Select(r => r.Id).ToList()).ToList();
        var ids = idsOf.SelectMany(i => i).ToList();
        var found = ids.Count == 0 ? [] : await db.Reasons.AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        var (items, cards) = await ReasonInfosAsync(db, ids.Where(found.ContainsKey).Select(id => found[id]).ToList(), ct, order.Marks);
        var itemOf = items.ToDictionary(i => i.Id);
        return sides.Select((side, i) =>
            {
                var page = idsOf[i].Where(itemOf.ContainsKey).Select(id => itemOf[id]).ToList();
                var total = ofSides[i].Count;
                return new ReasonPage(side, page, total, ReasonPages.NextCursor(offset, page.Count, total), cards);
            })
            .ToList();
    }

    private sealed record ReasonOrderRow(Guid Id, string Side, DateTimeOffset CreatedAt);

    /// <summary>A record's published arguments in their order, and their counted marks.</summary>
    private sealed record ReasonOrder(IReadOnlyList<ReasonOrderRow> Rows, IReadOnlyDictionary<Guid, int> Marks);

    /// <summary>The arguments as the public answers show them, in the given order, with their marks, comments, names and cards.</summary>
    /// <param name="marks">The counted marks, when the caller has already counted them for the record.</param>
    private async Task<(IReadOnlyList<ReasonInfo> Items, IReadOnlyList<AuthorCard> Cards)> ReasonInfosAsync(
        AppealsDb db, List<Reason> reasons, CancellationToken ct, IReadOnlyDictionary<Guid, int>? marks = null)
    {
        if (reasons.Count == 0)
        {
            return ([], []);
        }

        var ids = reasons.Select(r => r.Id).ToList();
        var endorsements = marks ?? await AppealReads.EndorsementCountsAsync(db, ids, ct);
        var shown = await reads.ShownNamesAsync(reasons.Select(r => r.AuthorUserId), ct);
        var names = shown.ToDictionary(n => n.Key, n => n.Value.Name);
        var profiles = await reads.ProfilesAsync(reasons.Select(r => r.AuthorUserId), ct);
        var comments = await CommentCascade.CountsAsync(db, CommentKinds.Reason, ids, ct);
        var mentioned = await reads.MentionedAsync(reasons, ct);
        var items = reasons.Select(r => AppealReads.ToInfo(r, names, endorsements, profiles, mentioned) with
        {
            Comments = comments.GetValueOrDefault(r.Id),
            NameConfirmed = shown.GetValueOrDefault(r.AuthorUserId) is { Confirmed: true },
        }).ToList();
        var cards = profiles.Values.OrderBy(p => p.ProfileId, StringComparer.Ordinal).Select(p => new AuthorCard(p.ProfileId, p.DisplayName, p.About)).ToList();
        return (items, cards);
    }

    public async Task<IReadOnlyDictionary<string, BillEnd>> BillEndsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        var numbers = billNumbers.Select(AppealReads.NormaliseBillNumber).Distinct().ToList();
        if (numbers.Count == 0)
        {
            return new Dictionary<string, BillEnd>(StringComparer.Ordinal);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var recordsOnBills = await db.BillRecords.AsNoTracking()
            .Where(a => numbers.Contains(a.BillNumber))
            .ToDictionaryAsync(a => a.BillNumber, StringComparer.Ordinal, cancellationToken);
        return await records.EndsAsync(numbers.ToDictionary(n => n, n => recordsOnBills.GetValueOrDefault(n), StringComparer.Ordinal), cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, BillRecordState>> BillStatesAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        var numbers = billNumbers.Select(AppealReads.NormaliseBillNumber).Distinct().ToList();
        if (numbers.Count == 0)
        {
            return new Dictionary<string, BillRecordState>(StringComparer.Ordinal);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var known = await reads.BillsAsync(numbers, cancellationToken);
        var recordsOnBills = await db.BillRecords.AsNoTracking()
            .Where(a => numbers.Contains(a.BillNumber))
            .ToDictionaryAsync(a => a.BillNumber, StringComparer.Ordinal, cancellationToken);
        var states = await reads.RowStatesAsync(db, recordsOnBills.Values, cancellationToken);
        var following = await followers.BillsAsync(numbers.Where(known.ContainsKey).ToList(), cancellationToken);
        return numbers.Where(known.ContainsKey).ToDictionary(
            n => n,
            n =>
            {
                var record = recordsOnBills.GetValueOrDefault(n);
                var state = states.Of(record);
                if (record is null)
                {
                    return new BillRecordState(
                        n, null, BillRecordStatuses.Open, state.Counts, state.Threshold,
                        Activity: BillListRules.Activity(0, 0, following.GetValueOrDefault(n)));
                }

                // A hidden record shows no numbers and no readable title (design 8.12.3), and has no activity to order by.
                var hidden = record.Status == BillRecordStatuses.Rejected;
                return new BillRecordState(
                    n, record.Id, record.Status, state.Counts, state.Threshold, state.Arguments,
                    hidden ? 0 : BillListRules.Activity(state.Counts.Total, state.Arguments, following.GetValueOrDefault(n)),
                    hidden ? null : record.PlainTitle,
                    !hidden && AppealReads.BroadInterestOf(record) is not null)
                {
                    Tags = hidden ? [] : BillTags.Of(record),
                };
            },
            StringComparer.Ordinal);
    }

    public async Task<IReadOnlySet<string>> BroadInterestBillsAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await BroadInterestMarks.OfAsync(db, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> TagsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await BillTags.Tagged(db).Where(r => billNumbers.Contains(r.BillNumber)).Select(r => new { r.BillNumber, r.Tags }).ToListAsync(cancellationToken))
            .ToDictionary(r => r.BillNumber, r => (IReadOnlyList<string>)r.Tags, StringComparer.Ordinal);
    }

    public async Task<IReadOnlyDictionary<string, string>> MySidesAsync(Guid userId, IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        var numbers = billNumbers.Select(AppealReads.NormaliseBillNumber).Distinct().ToList();
        if (numbers.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from p in db.Positions.AsNoTracking()
                      join r in db.BillRecords.AsNoTracking().Shown() on p.RecordId equals r.Id
                      where p.UserId == userId && numbers.Contains(r.BillNumber)
                      select new { r.BillNumber, p.Side })
            .ToDictionaryAsync(x => x.BillNumber, x => x.Side, StringComparer.Ordinal, cancellationToken);
    }

    public async Task<IReadOnlyList<ClosedRecordFacts>> ClosedRecordsAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var closed = await db.BillRecords.AsNoTracking()
            .Where(r => r.Status == BillRecordStatuses.Closed && r.ClosingVoteId != null && r.ClosedAt != null)
            .OrderByDescending(r => r.ClosedAt).ThenBy(r => r.BillNumber)
            .ToListAsync(cancellationToken);
        var counts = await reads.ShownCountsAsync(db, closed, cancellationToken);
        return closed.Select(r => new ClosedRecordFacts(r.BillNumber, r.ClosingVoteId!.Value, r.ClosedAt!.Value, counts[r.Id], r.PlainTitle)).ToList();
    }

    public async Task<string> ClosedRecordsVersionAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var closed = db.BillRecords.AsNoTracking().Where(r => r.Status == BillRecordStatuses.Closed);
        var count = await closed.CountAsync(cancellationToken);
        var last = await closed.MaxAsync(r => (DateTimeOffset?)r.ChangedAt, cancellationToken);
        return count.ToString(CultureInfo.InvariantCulture) + "/" + (last?.UtcTicks.ToString(CultureInfo.InvariantCulture) ?? "-");
    }

    public async Task<IReadOnlyList<MyClosedSide>> MyClosedSidesAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from p in db.Positions.AsNoTracking()
                      join r in db.BillRecords.AsNoTracking() on p.RecordId equals r.Id
                      where p.UserId == userId && r.Status == BillRecordStatuses.Closed && r.ClosingVoteId != null
                      orderby r.BillNumber
                      select new MyClosedSide(r.BillNumber, r.ClosingVoteId!.Value, p.Side))
            .ToListAsync(cancellationToken);
    }

    internal static Revision Revise(string kind, Guid id, string field, string? oldValue, string? newValue, Guid? by, DateTimeOffset at) => new()
    {
        Id = Guid.CreateVersion7(at),
        EntityKind = kind,
        EntityId = id,
        Field = field,
        OldValue = oldValue,
        NewValue = newValue,
        ChangedByUserId = by,
        ChangedAt = at,
    };

    internal static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? FirstBroken(params string?[] codes) => codes.FirstOrDefault(c => c is not null);
}

/// <summary>
/// A report (design 8.3, Digital Services Act notice and action): its grounds are <see cref="ReportGrounds"/>.
/// </summary>
internal static class ReportLimits
{
    public const int TextMaxLength = 1000;
}
