using System.Text.Json;
using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.MpMail;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Lt2.Notifications.Digests;

/// <summary>
/// The summaries (design 8.4, 8.7, 8.19; owner 2026-11-17: reviewed a day ahead). A weekly, before-vote or before-committee summary is
/// prepared <c>Digest:ReviewHours</c> before its time: which bills (eligible and not held then) and, per bill and side, which
/// arguments (the most endorsed published ones) are fixed, and every moderator and administrator is told. Moderators may hide
/// an argument (the next of its side comes in), hold a bill (it drops out), approve it ("Patvirtinti": reviewed, it still goes at
/// its time) or decline it ("Nesiųsti"); if nobody acts it goes at its time as prepared. When it goes every number is read
/// then and the snapshot and public copy are made: a dry run while sending is off (<c>Digest:Sending</c>, or a lock of 8.19.1),
/// otherwise each MP's email is queued with its address from the Parliament module's one call for sending. Every summary is
/// prepared, changed and let go under one lock, one at a time.
/// </summary>
internal sealed class DigestService(
    IDbContextFactory<NotificationsDb> contexts,
    IDigestSource source,
    IMpDirectory mps,
    ISettings settings,
    IAuditLog audit,
    IOutbox outbox,
    IStaffAddresses staff,
    IMpLinks links,
    MpSender sender,
    MailKeys keys,
    MailLocks locks,
    IMpTags tags,
    TimeProvider clock) : IDigests
{
    /// <summary>Summaries are made one at a time, so the weekly ceiling, "one urgent a week" and one send hold (design 6.8).</summary>
    internal const string LockSql = "SELECT pg_advisory_xact_lock(hashtextextended('lt2.digests', 0))";

    /// <summary>The moderators' summaries screen (<c>DigestRoutes.ModerationPage</c> in the contracts; a unit test pins them).</summary>
    internal const string ReviewPath = "/moderavimas/suvestines";

    /// <summary>
    /// The committees as a summary's sending reads them (design 8.32.5): each MP's committees by address, on the summary's
    /// preparation day, each bill's main committee, and the bills Monday's summary held for each MP (<see cref="MondayView"/>).
    /// </summary>
    private sealed record CommitteeView(IReadOnlyDictionary<long, IReadOnlySet<string>> Memberships, IReadOnlyDictionary<string, string> Leads, MondayView Monday)
    {
        private static readonly IReadOnlySet<string> None = new HashSet<string>();

        public IReadOnlySet<string> Of(MpRecipient mp) => Memberships.GetValueOrDefault(mp.SeimasPersonId) ?? None;

        public bool Gets(MpRecipient mp, DigestItem item) =>
            SendingRules.Gets(item.BillNumber, item.CommitteeOnly ? item.Committee : null, Of(mp), Monday.CoveredFor(mp.SeimasPersonId));

        public IReadOnlyList<DigestItemInfo> ItemsOf(MpRecipient mp, IEnumerable<DigestItemInfo> items) =>
            SendingRules.ItemsForMp(items, Of(mp), Monday.CoveredFor(mp.SeimasPersonId));

        /// <summary>Whether the bill has anyone to go to: one there only for its committee day needs a member of that committee who gets it.</summary>
        public bool HasRecipient(DigestItem item, IReadOnlyCollection<MpRecipient> recipients) => !item.CommitteeOnly || recipients.Any(mp => Gets(mp, item));

        /// <summary>The bills whose main committee is one of the MP's.</summary>
        public HashSet<string> LedBy(MpRecipient mp, IEnumerable<DigestItemInfo> items)
        {
            var mine = Of(mp);
            return items.Where(i => Leads.TryGetValue(i.BillNumber, out var lead) && mine.Contains(lead)).Select(i => i.BillNumber).ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// The week's Monday summary as the one before a committee's sitting reads it (design 8.32.5): its bills, the committees of
    /// each MP when it was prepared, and each MP's delivery of it (<paramref name="Everyone"/> in place of the missing ones when
    /// it has not gone yet and would be a dry run).
    /// </summary>
    private sealed record MondayView(
        IReadOnlyList<DigestItem> Items, IReadOnlyDictionary<long, IReadOnlySet<string>> Memberships, IReadOnlyDictionary<long, string> Deliveries, string? Everyone)
    {
        public static readonly MondayView None = new([], new Dictionary<long, IReadOnlySet<string>>(), new Dictionary<long, string>(), null);

        private static readonly IReadOnlySet<string> Nothing = new HashSet<string>();

        /// <summary>The numbers of the bills it held for the MP, unless the MP missed it (<see cref="SendingRules.MissedSummary"/>).</summary>
        public IReadOnlySet<string> CoveredFor(long person) =>
            Items.Count == 0 || SendingRules.MissedSummary(DeliveryOf(person)) ? Nothing : Items.Where(i => WasFor(person, i)).Select(i => i.BillNumber).ToHashSet(StringComparer.Ordinal);

        private string? DeliveryOf(long person) => Deliveries.GetValueOrDefault(person) ?? Everyone;

        private bool WasFor(long person, DigestItem item) => !item.CommitteeOnly || (Memberships.GetValueOrDefault(person)?.Contains(item.Committee!) ?? false);
    }

    /// <summary>The statuses of a summary that has gone or was declined, which the public copy shows.</summary>
    private static readonly string[] PublicStatuses = [DigestRunStatuses.DryRun, DigestRunStatuses.Sent, DigestRunStatuses.Cancelled];

    public async Task<IReadOnlyList<DigestRunInfo>> RunDueAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        now = now.ToUniversalTime();
        var today = VilniusTime.DateOf(now);
        var reviewHours = await settings.GetAsync(SettingKeys.DigestReviewHours, cancellationToken);
        var weeklyAt = DigestRules.TimeOf(await settings.GetAsync(SettingKeys.DigestWeekly, cancellationToken));
        var beforeVoteAt = DigestRules.TimeOf(await settings.GetAsync(SettingKeys.DigestBeforeVote, cancellationToken));
        var beforeCommitteeAt = DigestRules.TimeOf(await settings.GetAsync(SettingKeys.DigestBeforeCommittee, cancellationToken));
        var touched = new List<Guid>();

        await using (var db = await contexts.CreateDbContextAsync(cancellationToken))
        {
            var sendingOn = (await StateAsync(db, cancellationToken)).On;
            IReadOnlyList<DigestCandidate>? candidates = null;

            // The weekly summary: the coming Monday's (today's on a Monday), in a week when the Seimas sits, once a week. "Already
            // made" counts a summary of any status: a declined one is not made again that week.
            if (weeklyAt is { } weeklyTime)
            {
                var monday = DigestRules.WeeklySendingDay(today);
                var sendAt = DigestRules.At(monday, weeklyTime);
                Task<bool> WeeklyMadeAsync() =>
                    db.DigestRuns.AnyAsync(r => r.Kind == DigestRules.Weekly && r.RunDate >= monday && r.RunDate < monday.AddDays(7), cancellationToken);
                if (DigestRules.PreparationDue(now, sendAt, reviewHours, await WeeklyMadeAsync())
                    && (await mps.SittingDaysAsync(monday, monday.AddDays(6), cancellationToken)).Count > 0)
                {
                    candidates ??= await source.CandidatesAsync(cancellationToken);
                    var last = await LastParticipantsAsync(db, sendingOn, cancellationToken);
                    var notable = await settings.GetAsync(SettingKeys.DigestNotableChange, cancellationToken);

                    // Design 8.32.5: an eligible bill with a committee day that week, as the main committee, is in it too; one there
                    // for that alone goes only to the committee's members.
                    var plans = await mps.CommitteePlansAsync(
                        candidates.Where(DigestRules.Eligible).Select(c => c.BillNumber).ToList(), monday, monday.AddDays(6), cancellationToken);
                    var items = DigestRules.WeeklyItems(candidates, monday, last, notable, plans.Keys.ToHashSet(StringComparer.Ordinal));
                    DigestItemCommittee? CommitteeOf(DigestCandidate c) =>
                        plans.TryGetValue(c.BillNumber, out var plan)
                            ? new DigestItemCommittee(plan.Committee, plan.CommitteeName, plan.Day, plan.StartsAt, !DigestRules.ForEveryone(c, monday, last, notable))
                            : null;
                    if (DigestRules.OnPreparation(items.Count) == DigestPreparation.Drop)
                    {
                        await DropUnpreparedAsync(db, DigestRules.Weekly, monday, null, sendAt, now, async () => !await WeeklyMadeAsync(), cancellationToken);
                    }
                    else if (await PrepareAsync(db, DigestRules.Weekly, monday, null, sendAt, items, now, null, async () => !await WeeklyMadeAsync(), cancellationToken, CommitteeOf) is { } weekly)
                    {
                        touched.Add(weekly.Id);
                    }
                }
            }

            // The before-vote summary: on the working day before a sitting, once per sitting.
            if (beforeVoteAt is { } beforeVoteTime)
            {
                foreach (var sitting in await mps.SittingDaysAsync(today.AddDays(1), today.AddDays(10), cancellationToken))
                {
                    var day = DigestRules.WorkingDayBefore(sitting);
                    var sendAt = DigestRules.At(day, beforeVoteTime);
                    Task<bool> ExistsAsync() => db.DigestRuns.AnyAsync(r => r.Kind == DigestRules.BeforeVote && r.SittingDate == sitting, cancellationToken);
                    if (!DigestRules.PreparationDue(now, sendAt, reviewHours, await ExistsAsync()))
                    {
                        continue;
                    }

                    candidates ??= await source.CandidatesAsync(cancellationToken);
                    var covered = await CoveredByMondayAsync(db, DigestRules.WeekStart(sitting), sitting, sendingOn, cancellationToken);
                    var items = DigestRules.BeforeVoteItems(candidates, sitting, covered);
                    if (DigestRules.OnPreparation(items.Count) == DigestPreparation.Drop)
                    {
                        await DropUnpreparedAsync(db, DigestRules.BeforeVote, day, sitting, sendAt, now, async () => !await ExistsAsync(), cancellationToken);
                    }
                    else if (await PrepareAsync(db, DigestRules.BeforeVote, day, sitting, sendAt, items, now, null, async () => !await ExistsAsync(), cancellationToken) is { } beforeVote)
                    {
                        touched.Add(beforeVote.Id);
                    }
                }
            }

            // The summary before a committee's sitting (design 8.32.5): on the working day before, one a committee day for all the
            // committees sitting then, in weeks without a plenary too. Each bill goes only to its committee's members.
            if (beforeCommitteeAt is { } beforeCommitteeTime)
            {
                foreach (var committeeDay in Enumerable.Range(1, 10).Select(n => today.AddDays(n)).Where(DigestRules.IsWorkingDay))
                {
                    var day = DigestRules.WorkingDayBefore(committeeDay);
                    var sendAt = DigestRules.At(day, beforeCommitteeTime);
                    Task<bool> ExistsAsync() => db.DigestRuns.AnyAsync(r => r.Kind == DigestRules.BeforeCommittee && r.SittingDate == committeeDay, cancellationToken);
                    if (!DigestRules.PreparationDue(now, sendAt, reviewHours, await ExistsAsync()))
                    {
                        continue;
                    }

                    candidates ??= await source.CandidatesAsync(cancellationToken);
                    var plans = await mps.CommitteePlansAsync(
                        candidates.Where(c => !c.Held).Select(c => c.BillNumber).ToList(), committeeDay, committeeDay, cancellationToken);
                    var minimum = await settings.GetAsync(SettingKeys.DigestProposalBringsBill, cancellationToken);
                    var brought = (await source.ProposalsAsync(plans.Keys.ToList(), now, await MinimumsAsync(null, cancellationToken), cancellationToken))
                        .Where(p => DigestRules.BroughtByProposal(p.Value, minimum)).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
                    var nobody = await WithoutRecipientAsync(db, DigestRules.WeekStart(committeeDay), today, candidates, plans, sendingOn, cancellationToken);
                    var items = DigestRules.BeforeCommitteeItems(candidates, plans.Keys.ToHashSet(StringComparer.Ordinal), brought, nobody);
                    DigestItemCommittee? CommitteeOf(DigestCandidate c)
                    {
                        var plan = plans[c.BillNumber];
                        return new DigestItemCommittee(plan.Committee, plan.CommitteeName, plan.Day, plan.StartsAt, Only: true);
                    }

                    if (DigestRules.OnPreparation(items.Count) == DigestPreparation.Drop)
                    {
                        await DropUnpreparedAsync(db, DigestRules.BeforeCommittee, day, committeeDay, sendAt, now, async () => !await ExistsAsync(), cancellationToken);
                    }
                    else if (await PrepareAsync(
                        db, DigestRules.BeforeCommittee, day, committeeDay, sendAt, items, now, null, async () => !await ExistsAsync(), cancellationToken, CommitteeOf) is { } beforeCommittee)
                    {
                        touched.Add(beforeCommittee.Id);
                    }
                }
            }

            // Every prepared summary whose time has come goes, as prepared: nobody approves it.
            var due = await db.DigestRuns.AsNoTracking()
                .Where(r => r.Status == DigestRunStatuses.Prepared && (r.DueAt == null || r.DueAt <= now))
                .OrderBy(r => r.DueAt).Select(r => r.Id).ToListAsync(cancellationToken);
            foreach (var id in due)
            {
                await GoAsync(id, now, cancellationToken);
                touched.Add(id);
            }
        }

        await using var read = await contexts.CreateDbContextAsync(cancellationToken);
        var ids = touched.Distinct().ToList();
        var runs = await read.DigestRuns.AsNoTracking().Where(r => ids.Contains(r.Id)).OrderBy(r => r.CreatedAt).ToListAsync(cancellationToken);
        return await InfoAsync(read, runs, cancellationToken);
    }

    public async Task<Result<DigestRunInfo>> UrgentAsync(Guid recordId, string statement, StaffActor moderator, CancellationToken cancellationToken)
    {
        // The moderator's statement is checked where it is stored (design 6.8), not only by the form.
        if (StaffStatements.Check(statement) is { } invalid)
        {
            return invalid;
        }

        var now = clock.GetUtcNow();
        var today = VilniusTime.DateOf(now);
        var candidate = await source.CandidateAsync(recordId, cancellationToken);
        if (candidate is null)
        {
            return Error.NotFound("record.not-found");
        }

        if (candidate.Held)
        {
            return Error.Conflict("digest.held");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var weekStart = DigestRules.WeekStart(today);

        // Checked again under the lock, so two moderators approving at once make one urgent summary. Approving it is its
        // review (design 8.4): it is prepared and goes at once.
        var prepared = await PrepareAsync(
            db, DigestRules.Urgent, today, null, now, [candidate], now, (moderator, statement.Trim()),
            async () => !await (from r in db.DigestRuns
                                join i in db.DigestItems on r.Id equals i.RunId
                                where r.Kind == DigestRules.Urgent && i.RecordId == recordId && r.RunDate >= weekStart && r.RunDate < weekStart.AddDays(7)
                                select r.Id).AnyAsync(cancellationToken),
            cancellationToken);
        if (prepared is null)
        {
            return Error.Conflict("digest.urgent-already");
        }

        await GoAsync(prepared.Id, now, cancellationToken, moderator);
        var run = await db.DigestRuns.AsNoTracking().FirstAsync(r => r.Id == prepared.Id, cancellationToken);
        return (await InfoAsync(db, [run], cancellationToken))[0];
    }

    public async Task<DigestSending> SendingAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var state = await StateAsync(db, cancellationToken);
        return new DigestSending(state.Mode, state.Setting, state.Lock);
    }

    public async Task<Result<DigestRunInfo>> ApproveAsync(Guid runId, StaffActor moderator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moderator);
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(LockSql, cancellationToken);
        var run = await db.DigestRuns.FirstOrDefaultAsync(r => r.Id == runId && r.Kind != SendingRules.Introduction, cancellationToken);
        if (run is null)
        {
            return Error.NotFound("digest.not-found");
        }

        // Read under the lock: a second moderator pressing at the same moment finds it approved already.
        if (run.Status != DigestRunStatuses.Prepared || run.ApprovedAt is not null)
        {
            return Error.Conflict("digest.not-prepared");
        }

        run.ApprovedBy = moderator.UserId;
        run.ApprovedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(
            new AuditEntry("digest.approved", moderator.UserId, moderator.Role, "digest:" + run.Id,
                JsonSerializer.SerializeToElement(new { kind = run.Kind, dueAt = run.DueAt }, JsonSerializerOptions.Web), moderator.IpHash),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (await InfoAsync(db, [run], cancellationToken))[0];
    }

    public async Task<Result<DigestRunInfo>> CancelAsync(Guid runId, string statement, StaffActor moderator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moderator);
        if (StaffStatements.Check(statement) is { } invalid)
        {
            return invalid;
        }

        if (statement.Trim().Length < SendingRules.CancelStatementMinimum)
        {
            return Error.Validation("statement.too-short", "statement");
        }

        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(LockSql, cancellationToken);
        var run = await db.DigestRuns.FirstOrDefaultAsync(r => r.Id == runId && r.Kind != SendingRules.Introduction, cancellationToken);
        if (run is null)
        {
            return Error.NotFound("digest.not-found");
        }

        if (run.Status != DigestRunStatuses.Prepared)
        {
            return Error.Conflict("digest.not-prepared");
        }

        // The public copy says it was not sent and shows what it held at that moment, as it would have gone then.
        await FreezeAsync(db, run, (await StateAsync(db, cancellationToken)).On, now, cancellationToken);
        run.Status = DigestRunStatuses.Cancelled;
        run.Statement = statement.Trim();
        run.CancelledBy = moderator.UserId;
        run.CancelledAt = now;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(
            new AuditEntry("digest.cancelled", moderator.UserId, moderator.Role, "digest:" + run.Id,
                JsonSerializer.SerializeToElement(new { kind = run.Kind, statement = run.Statement }, JsonSerializerOptions.Web), moderator.IpHash),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (await InfoAsync(db, [run], cancellationToken))[0];
    }

    public async Task<IReadOnlyList<DigestRunInfo>> ListAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var runs = await db.DigestRuns.AsNoTracking().Where(r => r.Kind != SendingRules.Introduction && PublicStatuses.Contains(r.Status))
            .OrderByDescending(r => r.CreatedAt).Take(200).ToListAsync(cancellationToken);
        return await InfoAsync(db, runs, cancellationToken);
    }

    public async Task<IReadOnlyList<DigestRunInfo>> OnDateAsync(DateOnly date, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var runs = await db.DigestRuns.AsNoTracking().Where(r => r.RunDate == date && r.Kind != SendingRules.Introduction && PublicStatuses.Contains(r.Status))
            .OrderBy(r => r.CreatedAt).ToListAsync(cancellationToken);
        return await InfoAsync(db, runs, cancellationToken);
    }

    public async Task<IReadOnlyList<DigestRunInfo>> ForRecordAsync(Guid recordId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var runIds = db.DigestItems.Where(i => i.RecordId == recordId).Select(i => i.RunId);
        var runs = await db.DigestRuns.AsNoTracking().Where(r => runIds.Contains(r.Id) && PublicStatuses.Contains(r.Status))
            .OrderByDescending(r => r.CreatedAt).ToListAsync(cancellationToken);
        return await InfoAsync(db, runs, cancellationToken, recordId);
    }

    public async Task<DateOnly?> NextForRecordAsync(Guid recordId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await NextDaysAsync(db, [recordId], cancellationToken)).TryGetValue(recordId, out var day) ? day : null;
    }

    /// <summary>
    /// The day the next summary holding each of the given records goes (design 8.12.2), read for all of them at once: a
    /// prepared summary's own day when one holds the record (its bills are fixed and it goes at its own time), otherwise the
    /// day <see cref="DigestRules.NextSendingDay"/> gives now. A record not open, held, or without a day known is missing.
    /// </summary>
    private async Task<Dictionary<Guid, DateOnly>> NextDaysAsync(NotificationsDb db, IReadOnlyCollection<Guid> recordIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, DateOnly>();
        var candidates = (await source.CandidatesAsync(recordIds, confirmedMinimum: null, cancellationToken)).Where(c => !c.Held).ToList();
        if (candidates.Count == 0)
        {
            return result;
        }

        var ids = candidates.Select(c => c.RecordId).ToList();
        var prepared = await (from i in db.DigestItems
                              join r in db.DigestRuns on i.RunId equals r.Id
                              where ids.Contains(i.RecordId) && r.Status == DigestRunStatuses.Prepared
                              select new { i.RecordId, At = r.DueAt ?? r.CreatedAt }).ToListAsync(cancellationToken);
        foreach (var held in prepared.GroupBy(p => p.RecordId))
        {
            result[held.Key] = VilniusTime.DateOf(held.Min(p => p.At));
        }

        var eligible = candidates.Where(c => !result.ContainsKey(c.RecordId) && DigestRules.Eligible(c)).ToList();
        if (eligible.Count == 0)
        {
            return result;
        }

        var eligibleIds = eligible.Select(c => c.RecordId).ToList();
        var now = clock.GetUtcNow();
        var today = VilniusTime.DateOf(now);
        var sendingOn = (await StateAsync(db, cancellationToken)).On;
        var statuses = SendingRules.CountingStatuses(sendingOn).ToList();
        var weekStart = DigestRules.WeekStart(today);
        var weeklyMade = (await db.DigestRuns.AsNoTracking().Where(r => r.Kind == DigestRules.Weekly && r.RunDate >= weekStart)
                .Select(r => r.RunDate).ToListAsync(cancellationToken))
            .Select(DigestRules.WeekStart).ToHashSet();
        var beforeVoteMade = (await db.DigestRuns.AsNoTracking().Where(r => r.Kind == DigestRules.BeforeVote && r.SittingDate >= today)
                .Select(r => r.SittingDate!.Value).ToListAsync(cancellationToken))
            .ToHashSet();

        // Which sittings the Monday summary of a record's planned week (a counting one, prepared or gone) holds it with: one read for every record planned, compared here.
        var plannedWeeks = eligible.SelectMany(c => c.PlannedDays).Select(p => DigestRules.WeekStart(p.Date)).Distinct().ToList();
        var mondays = new List<(Guid RecordId, DateOnly RunDate, DateOnly Sitting)>();
        if (plannedWeeks.Count > 0)
        {
            mondays = (await (from i in db.DigestItems
                              join r in db.DigestRuns on i.RunId equals r.Id
                              where eligibleIds.Contains(i.RecordId) && r.Kind == DigestRules.Weekly && plannedWeeks.Contains(r.RunDate)
                                    && i.PlannedDate != null && statuses.Contains(r.Status)
                              select new { i.RecordId, r.RunDate, Sitting = i.PlannedDate!.Value }).ToListAsync(cancellationToken))
                .Select(x => (x.RecordId, x.RunDate, x.Sitting)).ToList();
        }

        // Each record's participants in its last counting summary (none: never in one).
        var lastCounts = await LastParticipantsAsync(db, sendingOn, cancellationToken, eligibleIds);
        var sittings = (await mps.SittingDaysAsync(today, today.AddDays(DigestRules.SittingsKnownDays + 7), cancellationToken)).ToHashSet();
        var weeklyAt = DigestRules.TimeOf(await settings.GetAsync(SettingKeys.DigestWeekly, cancellationToken));
        var beforeVoteAt = DigestRules.TimeOf(await settings.GetAsync(SettingKeys.DigestBeforeVote, cancellationToken));
        var notable = await settings.GetAsync(SettingKeys.DigestNotableChange, cancellationToken);

        // The weeks each record's main committee has it on a sitting's agenda, asked only of those nothing else puts in every week.
        var inCommittee = new List<(string BillNumber, DateOnly Week)>();
        var waiting = eligible.Where(c => !DigestRules.ChangedNotably(c.For + c.Against, lastCounts.TryGetValue(c.RecordId, out var last) ? last : null, notable))
            .Select(c => c.BillNumber).ToList();
        if (weeklyAt is not null && waiting.Count > 0)
        {
            foreach (var week in DigestRules.WeeksToCome(today, sittings, weeklyMade))
            {
                inCommittee.AddRange((await mps.CommitteePlansAsync(waiting, week, week.AddDays(6), cancellationToken)).Keys.Select(b => (b, week)));
            }
        }

        foreach (var candidate in eligible)
        {
            var covered = mondays.Where(m => m.RecordId == candidate.RecordId && m.RunDate == DigestRules.WeekStart(m.Sitting)).Select(m => m.Sitting).ToHashSet();
            var day = DigestRules.NextSendingDay(candidate, new NextSummaryFacts(
                now,
                weeklyAt,
                beforeVoteAt,
                sittings,
                weeklyMade,
                beforeVoteMade,
                covered,
                inCommittee.Where(c => c.BillNumber == candidate.BillNumber).Select(c => c.Week).ToHashSet(),
                lastCounts.TryGetValue(candidate.RecordId, out var last) ? last : null,
                notable));
            if (day is { } d)
            {
                result[candidate.RecordId] = d;
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<DigestReview>> ReviewAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var prepared = await db.DigestRuns.AsNoTracking().Where(r => r.Status == DigestRunStatuses.Prepared)
            .OrderBy(r => r.DueAt).Select(r => r.Id).ToListAsync(cancellationToken);
        var result = new List<DigestReview>();
        if (prepared.Count > 0)
        {
            // Only the prepared summaries' own bills, not every open one.
            var recordIds = await db.DigestItems.AsNoTracking().Where(i => prepared.Contains(i.RunId)).Select(i => i.RecordId).Distinct().ToListAsync(cancellationToken);
            var confirmedMinimum = await settings.CommittedConfirmedMinimumAsync(cancellationToken);
            var candidates = (await source.CandidatesAsync(recordIds, confirmedMinimum, cancellationToken)).ToDictionary(c => c.RecordId);
            var state = await StateAsync(db, cancellationToken);
            var recipients = (await mps.SittingMpsAsync(cancellationToken)).Where(m => m.HasOfficialAddress).ToList();
            var maxPerWeek = await settings.GetAsync(SettingKeys.DigestMaxPerWeek, cancellationToken);
            foreach (var id in prepared)
            {
                // An argument hidden since the last look is replaced now and stays replaced, so the list shown is the one that goes.
                var pool = await ReconcileAsync(db, id, now, cancellationToken);
                if (pool is null)
                {
                    continue;
                }

                var run = await db.DigestRuns.AsNoTracking().FirstAsync(r => r.Id == id, cancellationToken);
                var items = await db.DigestItems.AsNoTracking().Where(i => i.RunId == id).OrderBy(i => i.Position).ToListAsync(cancellationToken);
                var choices = await db.DigestChoices.AsNoTracking().Where(c => c.RunId == id && c.LeftAt == null).ToListAsync(cancellationToken);
                var byId = pool.ToDictionary(r => r.Id);

                // The organisations' line as it would go now (design 8.14.4): a moderator's keep-out or block still changes it.
                var lines = DigestOrganisationRules.ByBill(
                    await source.OrganisationStatementsAsync(items.Select(i => i.BillNumber).ToList(), cancellationToken), run.CreatedAt);

                // And the supported proposals, as they would go now (design 8.33.5).
                var proposals = await source.ProposalsAsync(items.Select(i => i.BillNumber).ToList(), run.CreatedAt, await MinimumsAsync(run, confirmedMinimum, cancellationToken), cancellationToken);
                var plans = await PlansAsync(run, items, cancellationToken);
                var committees = await CommitteesAsync(db, run, [], state.On, cancellationToken);
                var leaves = items.ToDictionary(
                    i => i.Id, i => Leaves(run, i, candidates.GetValueOrDefault(i.RecordId), plans, proposals, committees.HasRecipient(i, recipients)));
                var counts = await CeilingCountsAsync(db, DigestRules.WeekStart(run.RunDate), state.On, exclude: run.Id, cancellationToken);
                // As it would go now: only the bills that stay in it, and an MP with none of them gets nothing (design 8.32.5).
                var receiving = recipients.Where(m => items.Exists(i => leaves[i.Id] is null && committees.Gets(m, i))).ToList();
                var wouldGo = state.On
                    ? (await PlanAsync(db, run.Kind, receiving, counts, maxPerWeek, cancellationToken)).Count(p => p.Official is DeliveryStatuses.Queued or DeliveryStatuses.Introduced)
                    : receiving.Count(m => DigestRules.WithinCeiling(counts.GetValueOrDefault(m.Slug), maxPerWeek, run.Kind == DigestRules.Urgent));
                result.Add(new DigestReview(
                    run.Id, run.Kind, run.RunDate, run.SittingDate, run.CreatedAt, run.DueAt, run.Status, wouldGo, 0, null, run.ApprovedAt, null,
                    items.Select(i =>
                    {
                        var c = candidates.GetValueOrDefault(i.RecordId);
                        var reasons = Sides.All
                            .SelectMany(side => choices.Where(x => x.RecordId == i.RecordId && x.Side == side && byId.ContainsKey(x.ReasonId))
                                .Select(x => (Choice: x, Reason: byId[x.ReasonId]))
                                .OrderByDescending(x => x.Reason.Endorsements).ThenBy(x => x.Choice.Place)
                                .Select(x => new DigestReviewReason(x.Reason.Id, side, x.Reason.Text, x.Reason.Endorsements, x.Choice.Replacement) { Proposals = x.Reason.Proposals }))
                            .ToList();
                        var planned = c is null ? null : DigestRules.DayOf(run.Kind, run.SittingDate, c);
                        var line = lines.GetValueOrDefault(i.BillNumber) ?? [];
                        var supported = proposals.GetValueOrDefault(i.BillNumber);
                        // A closed bill's numbers are those of the preparation, without its confirmed persons: the switch or their minimum
                        // may have changed since (design 6.6), and the bill does not go.
                        return c is null
                            ? new DigestReviewItem(i.RecordId, i.BillNumber, i.BillTitle, i.Stage, i.PlannedDate, i.ForCount, i.ForOlderThan30Days, i.AgainstCount,
                                i.AgainstOlderThan30Days, i.SurgeSharePercent, i.SurgeWindowHours, Held: false, Gone: true, reasons,
                                Published(pool, i.RecordId, Sides.For), Published(pool, i.RecordId, Sides.Against), line, supported, leaves[i.Id]) { PlainTitle = i.PlainTitle }
                            : new DigestReviewItem(i.RecordId, c.BillNumber, c.BillTitle, planned?.Stage ?? i.Stage, planned?.Date ?? i.PlannedDate, c.For,
                                c.ForOlderThan30Days, c.Against, c.AgainstOlderThan30Days, c.SurgeSharePercent, c.SurgeWindowHours, c.Held, Gone: false, reasons,
                                Published(pool, i.RecordId, Sides.For), Published(pool, i.RecordId, Sides.Against), line, supported, leaves[i.Id]) { PlainTitle = c.PlainTitle, ForConfirmed = c.ForConfirmed, AgainstConfirmed = c.AgainstConfirmed };
                    }).ToList()));
            }
        }

        // Then the latest that went or were declined, as they went; not one dropped at its preparation with no bill (8.19.2).
        var gone = await db.DigestRuns.AsNoTracking()
            .Where(r => r.Kind != SendingRules.Introduction && r.Status != DigestRunStatuses.Prepared && db.DigestItems.Any(i => i.RunId == r.Id))
            .OrderByDescending(r => r.SentAt ?? r.CancelledAt ?? r.CreatedAt).Take(30).ToListAsync(cancellationToken);
        var goneItems = await db.DigestItems.AsNoTracking().Where(i => gone.Select(r => r.Id).Contains(i.RunId)).OrderBy(i => i.Position).ToListAsync(cancellationToken);
        foreach (var run in gone)
        {
            result.Add(new DigestReview(
                run.Id, run.Kind, run.RunDate, run.SittingDate, run.CreatedAt, run.DueAt, run.Status,
                run.Status == DigestRunStatuses.Sent ? run.SentCount : run.MpCount, run.SentCount, run.SentAt, run.ApprovedAt, run.Statement,
                goneItems.Where(i => i.RunId == run.Id).Select(i => new DigestReviewItem(
                    i.RecordId, i.BillNumber, i.BillTitle, i.Stage, i.PlannedDate, i.ForCount, i.ForOlderThan30Days, i.AgainstCount,
                    i.AgainstOlderThan30Days, i.SurgeSharePercent, i.SurgeWindowHours, false, false,
                    Snapshot(i).Select(r => new DigestReviewReason(null, r.Side, r.Text, r.Endorsements, false) { Proposals = r.Proposals }).ToList(),
                    i.ForReasonCount, i.AgainstReasonCount, OrganisationsOf(i), ProposalsOf(i)) { PlainTitle = i.PlainTitle, ForConfirmed = i.ForConfirmed, AgainstConfirmed = i.AgainstConfirmed }).ToList()));
        }

        return result;
    }

    public async Task<DigestPending?> PendingAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var run = await db.DigestRuns.AsNoTracking()
            .Where(r => r.Status == DigestRunStatuses.Prepared && r.ApprovedAt == null)
            .OrderBy(r => r.DueAt).FirstOrDefaultAsync(cancellationToken);
        if (run is null)
        {
            return null;
        }

        var bills = await db.DigestItems.CountAsync(i => i.RunId == run.Id, cancellationToken);
        var reasons = await db.DigestChoices.CountAsync(c => c.RunId == run.Id && c.LeftAt == null, cancellationToken);
        return new DigestPending(run.DueAt ?? run.CreatedAt, bills, reasons);
    }

    /// <summary>
    /// Sending as it is now (design 8.19.1): the setting, the letter, and the deployment's word on invented data. The setting is read past
    /// the cache: the worker lets summaries go, and an administrator who switched sending off in the web counts on none going after that.
    /// </summary>
    private async Task<SendingState> StateAsync(NotificationsDb db, CancellationToken ct) =>
        SendingRules.State(
            await settings.GetCommittedAsync(SettingKeys.DigestSending, ct),
            await db.IntroductionLetters.AnyAsync(l => l.SentAt != null, ct),
            await locks.InventedDataAsync(ct),
            locks.MailCaught,
            locks.WithoutIntroduction);

    /// <summary>How many published arguments a side of a record has in the pool: the set the shown ones are chosen from (design 8.4).</summary>
    private static int Published(IReadOnlyList<DigestPoolReason> pool, Guid recordId, string side) => pool.Count(r => r.RecordId == recordId && r.Side == side);

    /// <summary>
    /// Prepares one summary under the summaries' lock (design 8.19.2): <paramref name="stillDue"/> is asked again under it
    /// (another worker or moderator may have made the same one meanwhile). Fixes the bills and, per bill and side, the most
    /// endorsed published arguments; tells every moderator and administrator, except for an urgent summary, which a moderator
    /// approves (<paramref name="approved"/>) and which goes at once. Null when it was made meanwhile.
    /// </summary>
    private async Task<DigestRun?> PrepareAsync(
        NotificationsDb db, string kind, DateOnly runDate, DateOnly? sitting, DateTimeOffset dueAt, IReadOnlyList<DigestCandidate> items, DateTimeOffset now,
        (StaffActor Moderator, string Statement)? approved, Func<Task<bool>> stillDue, CancellationToken ct, Func<DigestCandidate, DigestItemCommittee?>? committeeOf = null)
    {
        var pool = await source.ReasonPoolAsync(items.Select(i => i.RecordId).ToList(), now, ct);
        var chosen = ChoiceRules.Choose(pool, DigestRules.ReasonsPerSide);
        var moderators = approved is null ? (await staff.AddressesByAccountAsync(ct)).Values : [];
        var minimums = await MinimumsAsync(null, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync(LockSql, ct);
        if (!await stillDue())
        {
            return null;
        }

        var run = new DigestRun
        {
            Id = Ids.New(clock),
            Kind = kind,
            RunDate = runDate,
            SittingDate = sitting,
            CreatedAt = now.ToUniversalTime(),
            DueAt = dueAt.ToUniversalTime(),
            Status = DigestRunStatuses.Prepared,
            ApprovedBy = approved?.Moderator.UserId,
            ApprovedAt = approved is null ? null : now.ToUniversalTime(),
            ProposalMinimum = minimums.Named,
            ProposalSideMinimum = minimums.Side,
        };
        db.DigestRuns.Add(run);
        var position = 0;
        foreach (var c in items)
        {
            var committee = committeeOf?.Invoke(c);
            var planned = DigestRules.DayOf(kind, sitting, c);
            db.DigestItems.Add(new DigestItem
            {
                Committee = committee?.Committee,
                CommitteeName = committee?.CommitteeName,
                CommitteeDay = committee?.Day,
                CommitteeStartsAt = committee?.StartsAt?.ToUniversalTime(),
                CommitteeOnly = committee?.Only ?? false,
                Id = Ids.New(clock),
                RunId = run.Id,
                Position = position++,
                RecordId = c.RecordId,
                BillNumber = c.BillNumber,
                BillTitle = c.BillTitle,
                PlainTitle = c.PlainTitle,
                Stage = planned?.Stage,
                PlannedDate = planned?.Date,
                ForCount = c.For,
                ForOlderThan30Days = c.ForOlderThan30Days,
                AgainstCount = c.Against,
                AgainstOlderThan30Days = c.AgainstOlderThan30Days,
                ForConfirmed = c.ForConfirmed,
                AgainstConfirmed = c.AgainstConfirmed,
                SurgeSharePercent = c.SurgeSharePercent,
                SurgeWindowHours = c.SurgeWindowHours,
                ForReasonCount = Published(pool, c.RecordId, Sides.For),
                AgainstReasonCount = Published(pool, c.RecordId, Sides.Against),
            });
        }

        foreach (var c in chosen)
        {
            db.DigestChoices.Add(new DigestChoice { RunId = run.Id, ReasonId = c.ReasonId, RecordId = c.RecordId, Side = c.Side, Place = c.Place });
        }

        await db.SaveChangesAsync(ct);
        var dbTransaction = transaction.GetDbTransaction();
        foreach (var address in moderators)
        {
            await outbox.EnqueueAsync(
                OutboxMessage.Create(MessageKinds.DigestReviewEmail, new DigestReviewEmail(address, kind, run.DueAt!.Value, items.Count, chosen.Count, ReviewPath)),
                dbTransaction,
                ct);
        }

        await audit.WriteAsync(
            approved is { } by
                ? new AuditEntry("digest.urgent.approved", by.Moderator.UserId, by.Moderator.Role, "digest:" + run.Id,
                    JsonSerializer.SerializeToElement(new { bills = items.Select(i => i.BillNumber), statement = by.Statement }, JsonSerializerOptions.Web), by.Moderator.IpHash)
                : new AuditEntry("digest.prepared", null, null, "digest:" + run.Id,
                    JsonSerializer.SerializeToElement(new { kind, dueAt = run.DueAt, bills = items.Count, reasons = chosen.Count }, JsonSerializerOptions.Web)),
            dbTransaction,
            ct);
        await transaction.CommitAsync(ct);
        return run;
    }

    /// <summary>
    /// A summary whose preparation time came with nothing qualifying (design 8.19.2, owner 2026-12-14): recorded <c>dropped</c>
    /// with no bill, under the summaries' lock and only if <paramref name="stillDue"/>, so it counts as made and a bill that
    /// qualifies later that day waits for the next summary. Nobody is told; the audit says why.
    /// </summary>
    private async Task DropUnpreparedAsync(
        NotificationsDb db, string kind, DateOnly runDate, DateOnly? sitting, DateTimeOffset dueAt, DateTimeOffset now, Func<Task<bool>> stillDue, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync(LockSql, ct);
        if (!await stillDue())
        {
            return;
        }

        var run = new DigestRun
        {
            Id = Ids.New(clock),
            Kind = kind,
            RunDate = runDate,
            SittingDate = sitting,
            CreatedAt = now.ToUniversalTime(),
            DueAt = dueAt.ToUniversalTime(),
            Status = DigestRunStatuses.Dropped,
        };
        db.DigestRuns.Add(run);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(
            new AuditEntry("digest.dropped", null, null, "digest:" + run.Id, JsonSerializer.SerializeToElement(new { kind, reason = "nothing-qualified" }, JsonSerializerOptions.Web)),
            transaction.GetDbTransaction(),
            ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Hiding brings the next one in (design 8.19.2): in its own transaction under the lock, every chosen argument of a prepared
    /// summary no longer published leaves and the next of its side by "Man svarbu" now comes in, from the arguments public when
    /// it was prepared. Returns that pool, or null when the run is no longer prepared.
    /// </summary>
    private async Task<IReadOnlyList<DigestPoolReason>?> ReconcileAsync(NotificationsDb db, Guid runId, DateTimeOffset now, CancellationToken ct)
    {
        var run = await db.DigestRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is not { Status: DigestRunStatuses.Prepared })
        {
            return null;
        }

        var records = await db.DigestItems.AsNoTracking().Where(i => i.RunId == runId).Select(i => i.RecordId).ToListAsync(ct);
        var pool = await source.ReasonPoolAsync(records, run.CreatedAt, ct);
        var current = await db.DigestChoices.AsNoTracking().Where(c => c.RunId == runId).ToListAsync(ct);
        if (ChoiceRules.Replace(current.Select(ToChosen).ToList(), pool).IsEmpty)
        {
            return pool;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync(LockSql, ct);
        if (!await db.DigestRuns.AnyAsync(r => r.Id == runId && r.Status == DigestRunStatuses.Prepared, ct))
        {
            return null;
        }

        await ApplyReplacementsAsync(db, runId, pool, now, ct);
        await transaction.CommitAsync(ct);
        return pool;
    }

    /// <summary>Applies <see cref="ChoiceRules.Replace"/> to a run's chosen arguments, in the caller's transaction.</summary>
    private static async Task ApplyReplacementsAsync(NotificationsDb db, Guid runId, IReadOnlyList<DigestPoolReason> pool, DateTimeOffset now, CancellationToken ct)
    {
        var tracked = await db.DigestChoices.Where(c => c.RunId == runId).ToListAsync(ct);
        var change = ChoiceRules.Replace(tracked.Select(ToChosen).ToList(), pool);
        foreach (var leaving in tracked.Where(c => change.Leaving.Contains(c.ReasonId)))
        {
            leaving.LeftAt = now.ToUniversalTime();
        }

        foreach (var c in change.Coming)
        {
            db.DigestChoices.Add(new DigestChoice { RunId = runId, ReasonId = c.ReasonId, RecordId = c.RecordId, Side = c.Side, Place = c.Place, Replacement = true });
        }

        await db.SaveChangesAsync(ct);
    }

    private static ChosenReason ToChosen(DigestChoice c) => new(c.ReasonId, c.RecordId, c.Side, c.Place, c.Replacement, c.LeftAt is not null);

    /// <summary>
    /// The snapshot of a prepared summary at <paramref name="now"/>, in the caller's transaction (design 8.19.2): an argument
    /// hidden since is replaced; a bill held or no longer open drops out; every number of the rest is read now, and the chosen
    /// arguments are written in their places with their "Man svarbu" now, the planned day and stage too; a before-vote summary's
    /// bill no longer planned for its sitting drops out, and one there only for its committee day that no member is left to get.
    /// Returns the bills that stay, in their order, and who gets which of them.
    /// </summary>
    private async Task<FrozenDigest> FreezeAsync(NotificationsDb db, DigestRun run, bool sendingOn, DateTimeOffset now, CancellationToken ct)
    {
        var items = await db.DigestItems.Where(i => i.RunId == run.Id).OrderBy(i => i.Position).ToListAsync(ct);
        var recordIds = items.Select(i => i.RecordId).ToList();
        var pool = await source.ReasonPoolAsync(recordIds, run.CreatedAt, ct);
        await ApplyReplacementsAsync(db, run.Id, pool, now, ct);
        var choices = await db.DigestChoices.AsNoTracking().Where(c => c.RunId == run.Id && c.LeftAt == null).ToListAsync(ct);
        var byId = pool.ToDictionary(r => r.Id);
        var minimums = await MinimumsAsync(run, ct);
        var byRecord = (await source.CandidatesAsync(recordIds, minimums.Confirmed, ct)).ToDictionary(c => c.RecordId);

        // The organisations' line (design 8.14.4): statements public when the summary was prepared, of organisations confirmed,
        // not blocked and not kept out of summaries now.
        var lines = DigestOrganisationRules.ByBill(await source.OrganisationStatementsAsync(items.Select(i => i.BillNumber).ToList(), ct), run.CreatedAt);

        // The supported proposals (design 8.33.5): still open now, described when the summary was prepared, their numbers now.
        var proposals = await source.ProposalsAsync(items.Select(i => i.BillNumber).ToList(), run.CreatedAt, minimums, ct);
        var plans = await PlansAsync(run, items, ct);

        // Design 8.32.5: each MP's committees on the preparation day, the bills' main committees and what Monday's summary held.
        var recipients = (await mps.SittingMpsAsync(ct)).Where(m => m.HasOfficialAddress).ToList();
        var committees = await CommitteesAsync(db, run, items, sendingOn, ct);
        var kept = new List<DigestItem>();
        foreach (var item in items)
        {
            // A bill held, closed, or no longer what the summary is for does not belong in it (design 8.19.2).
            var c = byRecord.GetValueOrDefault(item.RecordId);
            if (c is null || Leaves(run, item, c, plans, proposals, committees.HasRecipient(item, recipients)) is not null)
            {
                db.DigestItems.Remove(item);
                continue;
            }

            kept.Add(item);
            if (plans.TryGetValue(item.BillNumber, out var plan))
            {
                item.CommitteeStartsAt = plan.StartsAt?.ToUniversalTime();
            }

            item.BillNumber = c.BillNumber;
            item.BillTitle = c.BillTitle;
            item.PlainTitle = c.PlainTitle;
            // The planned day and stage as they are now: none for a bill no longer on the agenda, never the one it had.
            var planned = DigestRules.DayOf(run.Kind, run.SittingDate, c);
            item.Stage = planned?.Stage;
            item.PlannedDate = planned?.Date;
            item.ForCount = c.For;
            item.ForOlderThan30Days = c.ForOlderThan30Days;
            item.AgainstCount = c.Against;
            item.AgainstOlderThan30Days = c.AgainstOlderThan30Days;
            item.ForConfirmed = c.ForConfirmed;
            item.AgainstConfirmed = c.AgainstConfirmed;
            item.SurgeSharePercent = c.SurgeSharePercent;
            item.SurgeWindowHours = c.SurgeWindowHours;
            item.ForReasonCount = Published(pool, item.RecordId, Sides.For);
            item.AgainstReasonCount = Published(pool, item.RecordId, Sides.Against);

            // In the order chosen, not sorted again by marks (owner, 2026-11-17); the count beside each is read now.
            item.Reasons = JsonSerializer.Serialize(
                Sides.All.SelectMany(side => choices.Where(x => x.RecordId == item.RecordId && x.Side == side && byId.ContainsKey(x.ReasonId))
                        .OrderBy(x => x.Place)
                        .Select(x => new DigestReason(side, byId[x.ReasonId].Text, byId[x.ReasonId].Endorsements) { Proposals = byId[x.ReasonId].Proposals }))
                    .ToList(),
                JsonSerializerOptions.Web);
            item.Organisations = JsonSerializer.Serialize(lines.GetValueOrDefault(item.BillNumber) ?? [], JsonSerializerOptions.Web);
            item.Proposals = proposals.GetValueOrDefault(item.BillNumber) is { } supported ? JsonSerializer.Serialize(supported, JsonSerializerOptions.Web) : null;
        }

        await db.SaveChangesAsync(ct);

        // An MP left with no bill (a summary of committee bills of committees the MP is not on, or of ones Monday's held for
        // the MP) gets nothing and has no delivery row.
        return new FrozenDigest(kept, recipients.Where(mp => kept.Any(i => committees.Gets(mp, i))).ToList(), committees);
    }

    /// <summary>A summary as it goes (<see cref="FreezeAsync"/>): its bills, the MPs with at least one of them, and who gets which.</summary>
    private sealed record FrozenDigest(IReadOnlyList<DigestItem> Items, IReadOnlyList<MpRecipient> Recipients, CommitteeView Committees);

    /// <summary>
    /// Lets a prepared summary go at its time (design 8.19.2), under the summaries' lock: the snapshot is made now
    /// (<see cref="FreezeAsync"/>); with no bill left, or once its sending day is over, nothing goes (<c>dropped</c>); while sending is off a dry run, otherwise each
    /// MP's delivery as things are now, the party numbers read now.
    /// </summary>
    private async Task GoAsync(Guid runId, DateTimeOffset now, CancellationToken ct, StaffActor? approvedBy = null)
    {
        var maxPerWeek = await settings.GetAsync(SettingKeys.DigestMaxPerWeek, ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync(LockSql, ct);
        var run = await db.DigestRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is not { Status: DigestRunStatuses.Prepared })
        {
            return;
        }

        // Nothing goes and nothing is public (design 8.19.1); the audit says why.
        async Task DropAsync(string reason)
        {
            run.Status = DigestRunStatuses.Dropped;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(
                new AuditEntry("digest.dropped", null, null, "digest:" + run.Id, JsonSerializer.SerializeToElement(new { kind = run.Kind, reason }, JsonSerializerOptions.Web)),
                transaction.GetDbTransaction(),
                ct);
            await transaction.CommitAsync(ct);
        }

        if (DigestRules.SendingDayPassed(now, run.DueAt))
        {
            // Design 8.19.2: on its sending day only. A summary still prepared after that day (the worker was down) does not go.
            await DropAsync("sending-day-passed");
            return;
        }

        run.SentAt = now.ToUniversalTime();
        var state = await StateAsync(db, ct);
        var (kept, recipients, committees) = await FreezeAsync(db, run, state.On, now, ct);
        if (kept.Count == 0)
        {
            await DropAsync("no-bill-left");
            return;
        }

        var counts = await CeilingCountsAsync(db, DigestRules.WeekStart(run.RunDate), state.On, exclude: run.Id, ct);
        var recordIds = kept.Select(i => i.RecordId).ToList();
        var party = await source.PartyNumbersAsync(recordIds, ct);
        string PartyJson(MpRecipient mp) => JsonSerializer.Serialize(
            mp.Party is null
                ? []
                : kept.Select(i => party.GetValueOrDefault(i.RecordId)?.FirstOrDefault(p => p.Party == mp.Party) is { } n
                        ? new DeliveryParty(i.BillNumber, n.Party, n.For, n.Against)
                        : null)
                    .OfType<DeliveryParty>()
                    .ToList(),
            JsonSerializerOptions.Web);

        run.Status = SendingRules.GoneStatus(state.Mode);
        if (run.Status == DigestRunStatuses.DryRun)
        {
            // Sending off: every MP within the ceiling would have had it.
            foreach (var mp in recipients)
            {
                var within = DigestRules.WithinCeiling(counts.GetValueOrDefault(mp.Slug), maxPerWeek, run.Kind == DigestRules.Urgent);
                db.DigestDeliveries.Add(new DigestDelivery
                {
                    RunId = run.Id,
                    MpSlug = mp.Slug,
                    SeimasPersonId = mp.SeimasPersonId,
                    Status = within ? DeliveryStatuses.DryRun : DeliveryStatuses.SkippedCeiling,
                    PartyNumbers = PartyJson(mp),
                });
                run.MpCount += within ? 1 : 0;
            }
        }
        else
        {
            var plan = await PlanAsync(db, run.Kind, recipients, counts, maxPerWeek, ct);
            run.MpCount = plan.Count(p => p.Official is DeliveryStatuses.Queued or DeliveryStatuses.Introduced);
            await db.SaveChangesAsync(ct);
            var info = (await InfoAsync(db, [run], ct))[0];
            var bySlug = recipients.ToDictionary(m => m.Slug);
            await LetGoAsync(db, run, info, recordIds, plan, slug => PartyJson(bySlug[slug]), committees, now, ct);
        }

        await db.SaveChangesAsync(ct);
        if (run.Status == DigestRunStatuses.Sent)
        {
            await audit.WriteAsync(
                new AuditEntry("digest.sent", approvedBy?.UserId, approvedBy?.Role, "digest:" + run.Id,
                    JsonSerializer.SerializeToElement(new { kind = run.Kind, mps = run.SentCount }, JsonSerializerOptions.Web), approvedBy?.IpHash),
                transaction.GetDbTransaction(),
                ct);
        }

        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Each sitting MP's delivery as things are now (design 8.19.3): the suppression list, the MP's choice, the introduction
    /// letter, the ceiling; and the confirmed extra recipient's copy.
    /// </summary>
    private async Task<IReadOnlyList<PlannedDelivery>> PlanAsync(
        NotificationsDb db, string kind, IReadOnlyList<MpRecipient> recipients, IReadOnlyDictionary<string, int> counts, int maxPerWeek, CancellationToken ct)
    {
        var addresses = await sender.AddressesAsync(recipients.Select(m => m.SeimasPersonId), ct);
        var prefs = await MpSender.PrefsAsync(db, recipients.Select(m => m.SeimasPersonId).ToList(), ct);
        var introduced = await MpSender.IntroducedAsync(db, ct);
        var letterSent = await db.IntroductionLetters.AnyAsync(l => l.SentAt != null, ct);
        var suppressed = await sender.SuppressedAsync(
            db, addresses.Values.Concat(prefs.Values.Select(p => p.ExtraAddress).OfType<string>()), ct);
        var plan = new List<PlannedDelivery>();
        foreach (var mp in recipients)
        {
            if (!addresses.TryGetValue(mp.SeimasPersonId, out var address))
            {
                continue;
            }

            var pref = prefs.GetValueOrDefault(mp.SeimasPersonId);
            var official = SendingRules.DeliveryStatus(
                sender.IsSuppressed(suppressed, address), pref?.Frequency ?? Frequencies.Default, kind,
                !SendingRules.LetterFirst(introduced.Contains(mp.SeimasPersonId), letterSent, locks.WithoutIntroduction),
                counts.GetValueOrDefault(mp.Slug), maxPerWeek);
            var extra = SendingRules.ExtraStatus(official, pref is { ExtraAddress: not null, ExtraConfirmedAt: not null }, sender.IsSuppressed(suppressed, pref?.ExtraAddress));
            plan.Add(new PlannedDelivery(mp, official, extra, address, pref));
        }

        return plan;
    }

    /// <summary>
    /// Lets a summary go in the caller's transaction: one delivery row per MP and recipient, each email queued with its
    /// address, the introduction letter to an MP who has not had it, and the records counted as summarised (design 8.12.2).
    /// </summary>
    private async Task LetGoAsync(
        NotificationsDb db, DigestRun run, DigestRunInfo info, IReadOnlyList<Guid> recordIds, IReadOnlyList<PlannedDelivery> plan, Func<string, string> partyJson,
        CommitteeView committees, DateTimeOffset now, CancellationToken ct)
    {
        var letter = await MpSender.SentLetterAsync(db, ct);
        var responses = await source.PublishedResponsesAsync(info.Items.Select(i => i.BillNumber).ToList(), ct);

        // A fixed number of round trips whatever the number of MPs: the links read in one query, the emails written in one.
        await sender.KnowTokensAsync(
            db,
            plan.Where(p => p.Official is DeliveryStatuses.Queued or DeliveryStatuses.Introduced)
                .Select(p => (p.Mp.SeimasPersonId, TokenKinds.Preferences, p.Pref?.TokenGeneration ?? 0))
                .Concat(plan.Where(p => p.Extra == DeliveryStatuses.Queued && p.Pref is { ExtraAddress: not null })
                    .Select(p => (p.Mp.SeimasPersonId, TokenKinds.ExtraStop, p.Pref!.ExtraGeneration))),
            ct);
        var emails = new List<OutboxMessage>();
        var members = await links.OfficeMembersAsync(plan.Select(p => p.Mp.SeimasPersonId).Distinct().ToList(), ct);
        var texts = await TextsAsync(db, plan, members, now, ct);
        foreach (var p in plan)
        {
            var json = partyJson(p.Mp.Slug);
            var party = JsonSerializer.Deserialize<List<DeliveryParty>>(json, JsonSerializerOptions.Web) ?? [];
            var official = p.Official;
            if (official == DeliveryStatuses.Introduced && letter is null)
            {
                // Cannot happen while sending is on (the lock of 8.19.1); kept from writing an email without its letter.
                official = DeliveryStatuses.SkippedPreference;
            }

            db.DigestDeliveries.Add(new DigestDelivery
            {
                RunId = run.Id, MpSlug = p.Mp.Slug, SeimasPersonId = p.Mp.SeimasPersonId, Recipient = Recipients.Official, Status = official, PartyNumbers = json,
            });
            if (official == DeliveryStatuses.Queued)
            {
                var token = await sender.PreferencesTokenAsync(db, p.Mp.SeimasPersonId, p.Pref?.TokenGeneration ?? 0, ct);
                emails.Add(MpSender.Message(
                    MpMailKinds.Digest,
                    Email(info, p.Mp, p.Address!, Recipients.Official, bill => party.FirstOrDefault(x => x.BillNumber == bill), responses, committees,
                        MpMailPaths.Preferences(token), MpMailPaths.OneClick(token), null, new DeliveryRef(run.Id, p.Mp.Slug, Recipients.Official))
                        with { Texts = texts(p.Mp.SeimasPersonId, Recipients.Official, Guid.Empty) }));
            }
            else if (official == DeliveryStatuses.Introduced)
            {
                emails.Add(await sender.IntroductionAsync(db, letter!, p.Mp, p.Address!, p.Pref, run.Id, ct));
            }

            if (p.Extra is { } extra && p.Pref is { ExtraAddress: { } extraAddress } pref)
            {
                db.DigestDeliveries.Add(new DigestDelivery
                {
                    RunId = run.Id, MpSlug = p.Mp.Slug, SeimasPersonId = p.Mp.SeimasPersonId, Recipient = Recipients.Extra, Status = extra, PartyNumbers = json,
                });
                if (extra == DeliveryStatuses.Queued)
                {
                    var stop = await sender.ExtraStopTokenAsync(db, p.Mp.SeimasPersonId, pref.ExtraGeneration, ct);
                    emails.Add(MpSender.Message(
                        MpMailKinds.Digest,
                        Email(info, p.Mp, extraAddress, Recipients.Extra, bill => party.FirstOrDefault(x => x.BillNumber == bill), responses, committees,
                            null, null, MpMailPaths.StopCopies(stop), new DeliveryRef(run.Id, p.Mp.Slug, Recipients.Extra))
                            with { Texts = texts(p.Mp.SeimasPersonId, Recipients.Extra, Guid.Empty) }));
                }
            }
        }

        await OfficeCopiesAsync(db, run, info, plan, members, partyJson, texts, responses, committees, emails, ct);
        await sender.EnqueueManyAsync(db, emails, ct);
        run.Status = DigestRunStatuses.Sent;
        run.SentCount = plan.Count(p => p.Official == DeliveryStatuses.Queued);
        // One committee's members having had a bill does not make it a bill MPs were told of: it neither stays eligible for that
        // nor counts for "changed notably" (design 8.32.5).
        if (run.Kind != DigestRules.BeforeCommittee)
        {
            await source.MarkSummarisedAsync(recordIds, now, db.Database.CurrentTransaction!.GetDbTransaction(), ct);
        }
    }

    /// <summary>
    /// The copies for the MPs' offices (design 8.19.3, owner 2026-11-17), added to the run's <paramref name="emails"/>: every office member linked
    /// now to an MP the summary went out for gets a copy at their own address, whatever the MP's own choice, by the member's own
    /// choice, weekly ceiling and the suppression list; one delivery row per member (never the address), the member's own
    /// one-click stop. Not counted as MPs anywhere public.
    /// </summary>
    private async Task OfficeCopiesAsync(
        NotificationsDb db, DigestRun run, DigestRunInfo info, IReadOnlyList<PlannedDelivery> plan, IReadOnlyList<OfficeMemberAddress> members, Func<string, string> partyJson,
        Func<long, string, Guid, MpDigestTexts?> texts, IReadOnlyList<MpStance> responses, CommitteeView committees, List<OutboxMessage> emails, CancellationToken ct)
    {
        var byPerson = plan.GroupBy(p => p.Mp.SeimasPersonId).ToDictionary(g => g.Key, g => g.First());
        if (members.Count == 0)
        {
            return;
        }

        var maxPerWeek = await settings.GetAsync(SettingKeys.DigestMaxPerWeek, ct);
        var users = members.Select(m => m.UserId).Distinct().ToList();
        var choices = await db.OfficeCopies.Where(c => users.Contains(c.UserId)).ToListAsync(ct);
        var suppressed = await sender.SuppressedAsync(db, members.Select(m => m.Email), ct);
        var counts = await OfficeCeilingCountsAsync(db, DigestRules.WeekStart(run.RunDate), run.Id, ct);
        foreach (var member in members)
        {
            var p = byPerson[member.SeimasPersonId];
            var choice = choices.FirstOrDefault(c => c.UserId == member.UserId && c.SeimasPersonId == member.SeimasPersonId);
            var status = SendingRules.OfficeStatus(
                sender.IsSuppressed(suppressed, member.Email), choice?.Frequency ?? Frequencies.Default, run.Kind, counts.GetValueOrDefault(member.UserId), maxPerWeek);
            var json = partyJson(p.Mp.Slug);
            db.DigestDeliveries.Add(new DigestDelivery
            {
                RunId = run.Id, MpSlug = p.Mp.Slug, SeimasPersonId = p.Mp.SeimasPersonId, Recipient = Recipients.Office, OfficeUserId = member.UserId,
                Status = status, PartyNumbers = json,
            });
            if (status != DeliveryStatuses.Queued)
            {
                continue;
            }

            if (choice is null)
            {
                choice = new OfficeCopy { UserId = member.UserId, SeimasPersonId = member.SeimasPersonId, ChangedAt = clock.GetUtcNow() };
                db.OfficeCopies.Add(choice);
                choices.Add(choice);
            }

            var token = keys.DerivedToken(member.SeimasPersonId, OfficeStopKind(member.UserId), choice.Generation);
            choice.StopTokenHash = MailKeys.TokenHash(token);
            var party = JsonSerializer.Deserialize<List<DeliveryParty>>(json, JsonSerializerOptions.Web) ?? [];
            emails.Add(MpSender.Message(
                MpMailKinds.Digest,
                Email(info, p.Mp, member.Email, Recipients.Office, bill => party.FirstOrDefault(x => x.BillNumber == bill), responses, committees,
                    null, MpMailPaths.OneClick(token), MpMailPaths.StopCopies(token), new DeliveryRef(run.Id, p.Mp.Slug, Recipients.Office, member.UserId))
                    with { Texts = texts(member.SeimasPersonId, Recipients.Office, member.UserId) }));
        }
    }

    /// <summary>
    /// The line of numbers of each recipient's email (design 8.36), by the MP, the recipient's kind and an office member's account: what was
    /// written about the MP since the last summary that recipient got, or in the last <see cref="SendingRules.TextsBefore"/> for a first one. Each
    /// has their own: a copy's reader may have had a summary the MP chose not to get.
    /// </summary>
    private async Task<Func<long, string, Guid, MpDigestTexts?>> TextsAsync(
        NotificationsDb db, IReadOnlyList<PlannedDelivery> plan, IReadOnlyList<OfficeMemberAddress> members, DateTimeOffset now, CancellationToken ct)
    {
        var mpIds = plan.Select(p => p.Mp.SeimasPersonId).Distinct().ToList();
        var last = (await (from d in db.DigestDeliveries
                           join r in db.DigestRuns on d.RunId equals r.Id
                           where mpIds.Contains(d.SeimasPersonId) && r.Kind != SendingRules.Introduction && r.Status == DigestRunStatuses.Sent && r.SentAt != null
                                 && (d.Status == DeliveryStatuses.Queued || d.Status == DeliveryStatuses.Sent)
                           group r by new { d.SeimasPersonId, d.Recipient, d.OfficeUserId } into g
                           select new { g.Key, At = g.Max(r => r.SentAt)!.Value }).ToListAsync(ct))
            .ToDictionary(x => (x.Key.SeimasPersonId, x.Key.Recipient, x.Key.OfficeUserId), x => x.At);
        MpTextsSince Asked(long mp, string recipient, Guid member) =>
            new(mp, last.TryGetValue((mp, recipient, member), out var at) ? at : now.ToUniversalTime() - SendingRules.TextsBefore);
        var counts = await tags.CountsAsync(
            plan.Where(p => p.Official == DeliveryStatuses.Queued).Select(p => Asked(p.Mp.SeimasPersonId, Recipients.Official, Guid.Empty))
                .Concat(plan.Where(p => p.Extra == DeliveryStatuses.Queued).Select(p => Asked(p.Mp.SeimasPersonId, Recipients.Extra, Guid.Empty)))
                .Concat(members.Select(m => Asked(m.SeimasPersonId, Recipients.Office, m.UserId)))
                .ToHashSet(),
            now,
            ct);
        return (mp, recipient, member) => counts.TryGetValue(Asked(mp, recipient, member), out var n) && !n.None
            ? new MpDigestTexts(VilniusTime.DateOf(Asked(mp, recipient, member).Since), n.Mentioning, n.OnOwn)
            : null;
    }

    /// <summary>The kind an office member's stop token is derived under: per account, so each member has their own.</summary>
    internal static string OfficeStopKind(Guid userId) => "office-stop:" + userId.ToString("N");

    /// <summary>How many copies each office member has this week (design 8.19.3: the ceiling per recipient).</summary>
    private static async Task<IReadOnlyDictionary<Guid, int>> OfficeCeilingCountsAsync(NotificationsDb db, DateOnly weekStart, Guid exclude, CancellationToken ct)
    {
        var runStatuses = SendingRules.CountingStatuses(sendingOn: true).ToList();
        var deliveryStatuses = SendingRules.CeilingDeliveryStatuses.ToList();
        var weekEnd = weekStart.AddDays(7);
        return await (from d in db.DigestDeliveries
                      join r in db.DigestRuns on d.RunId equals r.Id
                      where d.Recipient == Recipients.Office && runStatuses.Contains(r.Status) && deliveryStatuses.Contains(d.Status)
                            && r.RunDate >= weekStart && r.RunDate < weekEnd && r.Id != exclude
                      group d by d.OfficeUserId into g
                      select new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
    }

    /// <summary>
    /// One MP's email: the bills the MP gets (design 8.32.5) in the MP's order, those whose main committee is one of the MP's
    /// first and marked so, each with the MP's party numbers and own response.
    /// </summary>
    private static MpDigestEmail Email(
        DigestRunInfo info, MpRecipient mp, string to, string recipient, Func<string, DeliveryParty?> party, IReadOnlyList<MpStance> responses,
        CommitteeView committees, string? preferencesPath, string? unsubscribePath, string? copyStopPath, DeliveryRef? delivery)
    {
        var items = committees.ItemsOf(mp, info.Items);
        var led = committees.LedBy(mp, items);
        return new(
            to,
            recipient,
            mp.FirstName + " " + mp.LastName,
            info.Kind,
            info.RunDate,
            SendingRules.OrderForMp(items, led)
                .Select(i => new MpDigestBill(i, party(i.BillNumber), responses.FirstOrDefault(r => r.SeimasPersonId == mp.SeimasPersonId && r.BillNumber == i.BillNumber))
                {
                    InYourCommittee = led.Contains(i.BillNumber),
                })
                .ToList(),
            MpMailPaths.PublicCopy(info.RunDate),
            preferencesPath,
            unsubscribePath,
            copyStopPath,
            delivery,
            info.Id);
    }

    /// <summary>How many summaries each MP has this week, counting only the runs and deliveries of design 8.19.1.</summary>
    private static async Task<IReadOnlyDictionary<string, int>> CeilingCountsAsync(NotificationsDb db, DateOnly weekStart, bool sendingOn, Guid? exclude, CancellationToken ct)
    {
        var runStatuses = SendingRules.CountingStatuses(sendingOn).ToList();
        var deliveryStatuses = SendingRules.CeilingDeliveryStatuses.ToList();
        var weekEnd = weekStart.AddDays(7);
        return await (from d in db.DigestDeliveries
                      join r in db.DigestRuns on d.RunId equals r.Id
                      where d.Recipient == Recipients.Official && r.Kind != SendingRules.Introduction
                            && runStatuses.Contains(r.Status) && deliveryStatuses.Contains(d.Status)
                            && r.RunDate >= weekStart && r.RunDate < weekEnd && (exclude == null || r.Id != exclude)
                      group d by d.MpSlug into g
                      select new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
    }

    /// <summary>
    /// Participants (both sides) of each record in the latest counting summary that held it (design 8.19.1): one row per
    /// record, from SQL; of the given records only, when <paramref name="records"/> names them. The summary before a committee's
    /// sitting does not count: only that committee's members had it.
    /// </summary>
    private static async Task<IReadOnlyDictionary<Guid, int>> LastParticipantsAsync(
        NotificationsDb db, bool sendingOn, CancellationToken ct, IReadOnlyCollection<Guid>? records = null)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(ct);
        }

        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT DISTINCT ON (i.record_id) i.record_id, i.for_count + i.against_count
            FROM notify.digest_item i JOIN notify.digest_run r ON r.id = i.run_id
            WHERE r.status = ANY(@statuses) AND r.kind <> @committee AND (NOT @some OR i.record_id = ANY(@records))
            ORDER BY i.record_id, r.created_at DESC
            """;
        Add("statuses", SendingRules.CountingStatuses(sendingOn).ToArray());
        Add("committee", DigestRules.BeforeCommittee);
        Add("some", records is not null);
        Add("records", (records ?? []).ToArray());
        var result = new Dictionary<Guid, int>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result[reader.GetGuid(0)] = reader.GetInt32(1);
        }

        return result;

        void Add(string name, object value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
    }

    /// <summary>Records that week's Monday summary (a counting one, prepared or gone) already holds with the same sitting date.</summary>
    private static async Task<IReadOnlySet<Guid>> CoveredByMondayAsync(NotificationsDb db, DateOnly weekStart, DateOnly sitting, bool sendingOn, CancellationToken ct)
    {
        var statuses = SendingRules.CountingStatuses(sendingOn).ToList();
        return (await (from i in db.DigestItems
                       join r in db.DigestRuns on i.RunId equals r.Id
                       where r.Kind == DigestRules.Weekly && r.RunDate == weekStart && i.PlannedDate == sitting && statuses.Contains(r.Status)
                       select i.RecordId).ToListAsync(ct)).ToHashSet();
    }

    /// <summary>
    /// Records with nobody to go to before their committee's sitting (design 8.32.5): none of the committee's members has an
    /// official address, or that week's Monday summary (a counting one, prepared or gone) held them for every one who has. A
    /// bill one member missed, being new on the committee or having had the introduction letter in its place, stays; the
    /// members it was held for do not get it again (<see cref="CommitteeView.Gets"/>).
    /// </summary>
    private async Task<IReadOnlySet<Guid>> WithoutRecipientAsync(
        NotificationsDb db, DateOnly weekStart, DateOnly today, IReadOnlyList<DigestCandidate> candidates, IReadOnlyDictionary<string, DigestCommitteePlan> plans,
        bool sendingOn, CancellationToken ct)
    {
        var monday = await MondayAsync(db, weekStart, sendingOn, ct);
        var members = await mps.CommitteeMembershipsAsync(today, ct);
        var persons = (await mps.SittingMpsAsync(ct)).Where(m => m.HasOfficialAddress)
            .Select(m => (Committees: members.GetValueOrDefault(m.SeimasPersonId), Covered: monday.CoveredFor(m.SeimasPersonId))).ToList();
        return candidates
            .Where(c => plans.TryGetValue(c.BillNumber, out var plan)
                && !persons.Exists(p => SendingRules.Gets(c.BillNumber, plan.Committee, p.Committees ?? new HashSet<string>(), p.Covered)))
            .Select(c => c.RecordId).ToHashSet();
    }

    /// <summary>The week's Monday summary that counts now (<see cref="MondayView"/>); one not gone yet with the deliveries it would have.</summary>
    private async Task<MondayView> MondayAsync(NotificationsDb db, DateOnly weekStart, bool sendingOn, CancellationToken ct)
    {
        var statuses = SendingRules.CountingStatuses(sendingOn).ToList();
        var run = await db.DigestRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Kind == DigestRules.Weekly && r.RunDate == weekStart && statuses.Contains(r.Status), ct);
        if (run is null)
        {
            return MondayView.None;
        }

        var items = await db.DigestItems.AsNoTracking().Where(i => i.RunId == run.Id).ToListAsync(ct);
        var memberships = await mps.CommitteeMembershipsAsync(VilniusTime.DateOf(run.CreatedAt), ct);
        if (run.Status != DigestRunStatuses.Prepared)
        {
            var went = await db.DigestDeliveries.AsNoTracking().Where(d => d.RunId == run.Id && d.Recipient == Recipients.Official)
                .ToDictionaryAsync(d => d.SeimasPersonId, d => d.Status, ct);
            return new MondayView(items, memberships, went, null);
        }

        if (!sendingOn)
        {
            return new MondayView(items, memberships, new Dictionary<long, string>(), DeliveryStatuses.DryRun);
        }

        var recipients = (await mps.SittingMpsAsync(ct)).Where(m => m.HasOfficialAddress).ToList();
        var counts = await CeilingCountsAsync(db, weekStart, sendingOn, exclude: run.Id, ct);
        var plan = await PlanAsync(db, run.Kind, recipients, counts, await settings.GetAsync(SettingKeys.DigestMaxPerWeek, ct), ct);
        return new MondayView(items, memberships, plan.ToDictionary(p => p.Mp.SeimasPersonId, p => p.Official), null);
    }

    /// <summary>Who gets which of a run's bills (<see cref="CommitteeView"/>); the main committees of <paramref name="items"/> for the emails.</summary>
    private async Task<CommitteeView> CommitteesAsync(NotificationsDb db, DigestRun run, List<DigestItem> items, bool sendingOn, CancellationToken ct) =>
        new(
            await mps.CommitteeMembershipsAsync(VilniusTime.DateOf(run.CreatedAt), ct),
            items.Count == 0 ? new Dictionary<string, string>() : await mps.LeadCommitteesAsync(items.Select(i => i.BillNumber).ToList(), ct),
            run is { Kind: DigestRules.BeforeCommittee, SittingDate: { } day } ? await MondayAsync(db, DigestRules.WeekStart(day), sendingOn, ct) : MondayView.None);

    /// <summary>The committee day of a summary before a committee's sitting, by bill, as the committees' agendas have it now; none for the other kinds.</summary>
    private async Task<IReadOnlyDictionary<string, DigestCommitteePlan>> PlansAsync(DigestRun run, IReadOnlyList<DigestItem> items, CancellationToken ct) =>
        run is { Kind: DigestRules.BeforeCommittee, SittingDate: { } day }
            ? await mps.CommitteePlansAsync(items.Select(i => i.BillNumber).ToList(), day, day, ct)
            : new Dictionary<string, DigestCommitteePlan>();

    /// <summary><see cref="DigestRules.Leaves"/> for one bill of a prepared run.</summary>
    private static string? Leaves(
        DigestRun run, DigestItem item, DigestCandidate? now, IReadOnlyDictionary<string, DigestCommitteePlan> plans, IReadOnlyDictionary<string, DigestProposals> proposals,
        bool hasRecipient) =>
        DigestRules.Leaves(run.Kind, run.SittingDate, now, item.Committee, plans.GetValueOrDefault(item.BillNumber), proposals.GetValueOrDefault(item.BillNumber), hasRecipient);

    /// <summary>
    /// The numbers a run names proposals by: those of its preparation (design 8.4), the settings now for one being prepared or
    /// prepared before they were kept. A side's minimum raised since holds at once: it keeps small groups untold. So does the
    /// confirmed persons' switch, read past the cache: what goes is written down for good.
    /// </summary>
    private async Task<DigestProposalMinimums> MinimumsAsync(DigestRun? run, CancellationToken ct) =>
        await MinimumsAsync(run, await settings.CommittedConfirmedMinimumAsync(ct), ct);

    /// <summary><see cref="MinimumsAsync(DigestRun?, CancellationToken)"/> with the confirmed persons' minimum already read for the bills.</summary>
    private async Task<DigestProposalMinimums> MinimumsAsync(DigestRun? run, int? confirmed, CancellationToken ct) =>
        new(
            run?.ProposalMinimum ?? await settings.GetAsync(SettingKeys.DigestProposalMinimum, ct),
            Math.Max(run?.ProposalSideMinimum ?? 0, await settings.GetAsync(SettingKeys.ProposalsSideMinimum, ct)),
            confirmed);

    private static List<DigestReason> Snapshot(DigestItem i) =>
        JsonSerializer.Deserialize<List<DigestReason>>(i.Reasons, JsonSerializerOptions.Web) ?? [];

    /// <summary>The organisations' line as frozen (design 8.14.4); null for a snapshot made before it was kept.</summary>
    private static List<DigestOrganisation>? OrganisationsOf(DigestItem i) =>
        i.Organisations is { } json ? JsonSerializer.Deserialize<List<DigestOrganisation>>(json, JsonSerializerOptions.Web) ?? [] : null;

    /// <summary>The supported proposals as frozen (design 8.33.5); null when none was named.</summary>
    private static DigestProposals? ProposalsOf(DigestItem i) =>
        i.Proposals is { } json ? JsonSerializer.Deserialize<DigestProposals>(json, JsonSerializerOptions.Web) : null;

    /// <summary>The runs as their public copy shows them; with <paramref name="recordId"/>, only that record's item.</summary>
    private static async Task<IReadOnlyList<DigestRunInfo>> InfoAsync(NotificationsDb db, IReadOnlyList<DigestRun> runs, CancellationToken ct, Guid? recordId = null)
    {
        var ids = runs.Select(r => r.Id).ToList();
        var items = await db.DigestItems.AsNoTracking()
            .Where(i => ids.Contains(i.RunId) && (recordId == null || i.RecordId == recordId))
            .OrderBy(i => i.Position).ToListAsync(ct);
        return runs.Select(r => new DigestRunInfo(
                r.Id,
                r.Kind,
                r.RunDate,
                r.SittingDate,
                r.CreatedAt,
                r.Status,
                r.MpCount,
                items.Where(i => i.RunId == r.Id).Select(i => new DigestItemInfo(
                    i.BillNumber,
                    i.BillTitle,
                    i.Stage,
                    i.PlannedDate,
                    i.ForCount,
                    i.ForOlderThan30Days,
                    i.AgainstCount,
                    i.AgainstOlderThan30Days,
                    i.SurgeSharePercent,
                    i.SurgeWindowHours,
                    Snapshot(i),
                    i.ForReasonCount,
                    i.AgainstReasonCount,
                    OrganisationsOf(i),
                    i.Committee is { } committee
                        ? new DigestItemCommittee(committee, i.CommitteeName ?? committee, i.CommitteeDay!.Value, i.CommitteeStartsAt, i.CommitteeOnly)
                        : null,
                    ProposalsOf(i)) { PlainTitle = i.PlainTitle, ForConfirmed = i.ForConfirmed, AgainstConfirmed = i.AgainstConfirmed }).ToList(),
                r.SentCount,
                r.SentAt,
                r.DueAt,
                r.Status == DigestRunStatuses.Cancelled ? r.Statement : null,
                r.ApprovedAt))
            .ToList();
    }
}

/// <summary>The MP's party numbers for one bill in a delivery (groups of at least the party group minimum only).</summary>
internal sealed record DeliveryParty(string BillNumber, string Party, int? For, int? Against);
