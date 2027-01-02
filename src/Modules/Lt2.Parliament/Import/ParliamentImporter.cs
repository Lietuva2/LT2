using System.Globalization;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.BillTexts;
using Lt2.Parliament.Import.Client;
using Lt2.Parliament.Import.Parsing;
using Lt2.Parliament.Infrastructure;
using Lt2.Parliament.Statistics;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lt2.Parliament.Import;

/// <summary>
/// Design 7.2. Walks the chain terms → MPs → sessions → sittings → agenda → proceedings → vote results, then the day's TAIS
/// projects (<c>p2b.tais_docs</c>), which only create bills and fill a missing title or link, and last the proposals to bills
/// from data.gov.lt, a second source (<see cref="ImportProposalsAsync"/>), and the Seimas's acts in the Register of Legal Acts,
/// a third (<see cref="ImportLegalActsAsync"/>). For each request:
/// fetch, store the raw response (deduplicated by hash), then parse the stored body and upsert by Seimas identifiers,
/// committing the data and "parsed" together. What was parsed and is old enough not to change is not asked again, so a
/// run that broke off is resumed by the next one, and a second run over unchanged data changes nothing. An administrator's
/// manual job forces parts of the walk (<see cref="ImportParts"/>): their requests are asked again however fresh.
/// </summary>
internal sealed class ParliamentImporter(
    ParliamentDb db,
    ISeimasClient client,
    IProposalsClient proposalsClient,
    ILegalActsClient legalActsClient,
    IOptions<SeimasOptions> options,
    IOptions<ProposalsOptions> proposalsOptions,
    IOptions<LegalActsOptions> legalActsOptions,
    IParliamentStatistics statistics,
    Application.CommitteeWork committees,
    TimeProvider clock,
    ILogger<ParliamentImporter> logger) : IParliamentImport
{
    /// <summary>Raise when a parser or an upsert changes, so stored responses are applied again.</summary>
    internal const int ParserVersion = 19;

    /// <summary>Only one import at a time, across worker instances.</summary>
    internal const long LockKey = 0x4C54_3250_4152_4C;

    private static readonly TimeSpan Daily = TimeSpan.FromHours(24);

    private ImportRun _run = new();

    /// <summary>Where each request stands, read once per run and kept current as requests are applied.</summary>
    private Dictionary<string, FetchState> _states = new(StringComparer.Ordinal);

    /// <summary>The parts this run forces (design 7.2: an administrator's manual job); none for the scheduled run.</summary>
    private ImportParts _force;

    /// <summary>
    /// The term's MPs and faction memberships, which every vote result matches its ballots to: read once per run, at the first
    /// result, and dropped when the MPs are applied (<see cref="ApplyMembers"/>), so a result never sees them out of date.
    /// </summary>
    private TermMps? _termMps;

    /// <summary>
    /// Set by an apply that must not be marked parsed yet (<see cref="ApplyVoteResult"/>: a ballot row matching no MP before the
    /// MP list was read again), so the next run applies the same answer again; reset for every apply.
    /// </summary>
    private bool _keepUnparsed;

    /// <summary>The per-sitting and per-vote answers of this run that could not be read (<see cref="ImportEachAsync"/>).</summary>
    private readonly List<string> _unreadable = [];

    public async Task<ImportDue> DueAsync(CancellationToken cancellationToken)
    {
        var lastSuccess = await db.ImportRuns.Where(r => r.Status == ImportStatuses.Succeeded).MaxAsync(r => (DateTimeOffset?)r.StartedAt, cancellationToken);
        var lastStart = await db.ImportRuns.MaxAsync(r => (DateTimeOffset?)r.StartedAt, cancellationToken);
        var now = clock.GetUtcNow();
        var today = VilniusTime.DateOf(now);
        var todayStart = VilniusTime.StartOf(today);
        var tomorrowStart = VilniusTime.StartOf(today.AddDays(1));
        // A sitting dated today by its agenda makes it a sitting day before it starts (design 7.2).
        var sittingToday = await db.Sittings.AnyAsync(
            s => (s.StartsAt ?? s.PlannedStartsAt) >= todayStart && (s.StartsAt ?? s.PlannedStartsAt) < tomorrowStart, cancellationToken);
        return new ImportDue(ImportSchedule.IsDue(now, lastSuccess, lastStart, sittingToday), lastStart);
    }

    public async Task<ImportOutcome> RunAsync(ImportParts force, CancellationToken cancellationToken)
    {
        _force = force;
        _termMps = null;
        _unreadable.Clear();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (!await TryLockAsync(cancellationToken))
            {
                logger.LogInformation("Parliament import skipped: another import is running (forced: {Forced})", ImportSchedule.Describe(force));
                return new ImportOutcome(null, ImportStatuses.Skipped, 0, 0, false, null);
            }

            try
            {
                return await RunLockedAsync(cancellationToken);
            }
            finally
            {
                await UnlockAsync();
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<ImportOutcome> RunLockedAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (settings.BaseAddress?.IdnHost == "apps.lrs.lt"
            && (await db.RawDocuments.AnyAsync(d => d.Synthetic, cancellationToken)
                || await db.AgendaSnapshots.AnyAsync(d => d.Synthetic, cancellationToken)))
        {
            const string error = "The database holds stand-in Seimas data. Start with a clean database or reset the invented parliament data before importing from apps.lrs.lt.";
            logger.LogError("{Error}", error);
            return new ImportOutcome(null, ImportStatuses.Failed, 0, 0, true, error);
        }

        // A run still "running" while this one holds the lock was cut off (the process died): it did not succeed, and what it
        // stored is not in the statistics yet.
        var cutOff = await db.ImportRuns.Where(r => r.Status == ImportStatuses.Running)
            .ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Status, ImportStatuses.Failed).SetProperty(r => r.Error, ImportRunProblems.Abandoned).SetProperty(r => r.FinishedAt, clock.GetUtcNow()),
                cancellationToken);
        _run = new ImportRun { Id = Ids.New(clock), StartedAt = clock.GetUtcNow(), Source = ImportSchedule.RunSource(settings.BaseAddress?.ToString() ?? "", _force) };
        db.ImportRuns.Add(_run);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        logger.LogInformation("Parliament import {RunId} started from {Source}", _run.Id, _run.Source);

        try
        {
            // The proposals and the acts come from other sources (data.gov.lt, the data portal): a Seimas outage or unreadable
            // answer does not keep them from the bills already stored, and the run still fails for it afterwards.
            ExceptionDispatchInfo? seimasFailure = null;
            try
            {
                await WalkAsync(settings, cancellationToken);
            }
            catch (Exception ex) when (ex is SeimasUnavailableException or SeimasFormatException)
            {
                seimasFailure = ExceptionDispatchInfo.Capture(ex);
                db.ChangeTracker.Clear();
            }

            await ImportProposalsAsync(settings.TermId, clock.GetUtcNow(), cancellationToken);
            await ImportLegalActsAsync(settings.TermId, clock.GetUtcNow(), cancellationToken);
            seimasFailure?.Throw();
            if (_unreadable.Count == 0)
            {
                _run.Status = ImportStatuses.Succeeded;
            }
            else
            {
                // Each unreadable answer was passed over so the rest could be read; the run still fails, for the log and the alerts.
                _run.Status = ImportStatuses.Failed;
                _run.Error = ImportRunProblems.SomeUnreadableError(_unreadable);
                logger.LogError("Parliament import {RunId} read everything else but {Count} answer(s) it could not read", _run.Id, _unreadable.Count);
            }
        }
        catch (Exception ex) when (ex is SeimasUnavailableException or SeimasFormatException)
        {
            // The site keeps showing what is stored; the next run resumes from here. The error's form tells /seimo-duomenys why.
            _run.Status = ImportStatuses.Failed;
            _run.Error = ex is SeimasFormatException ? ImportRunProblems.UnreadablePrefix + ex.Message : ex.Message;
            logger.LogError(ex, "Parliament import {RunId} failed after {Requests} requests", _run.Id, _run.Requests);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The worker is stopping (a deploy): cut off as a process that died is, no problem of the Seimas's or of ours.
            _run.Status = ImportStatuses.Failed;
            _run.Error = ImportRunProblems.Abandoned;
            throw;
        }
        catch (Exception ex)
        {
            // Anything else (the database, a bug) is not ours to swallow, but the run must not stay "running".
            _run.Status = ImportStatuses.Failed;
            _run.Error = ex.GetType().Name;
            throw;
        }
        finally
        {
            if (_run.Changes > 0 || cutOff > 0)
            {
                db.ChangeTracker.Clear();
                await statistics.RecomputeAsync(settings.TermId, CancellationToken.None);
            }

            _run.FinishedAt = clock.GetUtcNow();
            db.ChangeTracker.Clear();
            db.ImportRuns.Update(_run);
            await db.SaveChangesAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
        }

        logger.LogInformation(
            "Parliament import {RunId} {Status}: {Requests} requests, {Changes} changes, synthetic {Synthetic}",
            _run.Id, _run.Status, _run.Requests, _run.Changes, _run.Synthetic);
        return new ImportOutcome(_run.Id, _run.Status, _run.Requests, _run.Changes, _run.Synthetic, _run.Error);
    }

    private async Task WalkAsync(SeimasOptions settings, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var recent = now - TimeSpan.FromDays(settings.RefetchDays);
        var termId = settings.TermId;
        _states = await db.FetchStates.AsNoTracking().ToDictionaryAsync(s => s.Request, StringComparer.Ordinal, ct);

        // The order is the chain's, and a forced run keeps it: the MPs come before the votes whose ballots are matched to them.
        await ImportAsync(SeimasRequest.Terms(), ImportParts.Members, s => now - s.FetchedAt >= Daily, ApplyTerms, ct);
        if (!await db.Terms.AnyAsync(t => t.Id == termId, ct))
        {
            throw new SeimasFormatException($"Term {termId} is not in the list of terms.");
        }

        // A vote result waiting for an MP the list did not hold has the list read again at once, however fresh (ApplyVoteResult).
        var membersKey = SeimasRequest.Members(termId).RelativeUri;
        var waitingForMembers = await ResultsWaitingForMembersAsync(_states.GetValueOrDefault(membersKey)?.FetchedAt, ct);
        await ImportAsync(
            SeimasRequest.Members(termId), ImportParts.Members, s => waitingForMembers || now - s.FetchedAt >= Daily, body => ApplyMembers(termId, body, ct), ct);
        await ImportAsync(SeimasRequest.Sessions(termId), ImportParts.Members, s => now - s.FetchedAt >= Daily, body => ApplySessions(termId, body, ct), ct);

        var sessions = await db.Sessions.AsNoTracking().Where(s => s.TermId == termId).OrderBy(s => s.From).ToListAsync(ct);
        foreach (var session in sessions)
        {
            var open = session.To is null || session.To.Value.ToDateTime(TimeOnly.MaxValue) >= recent.UtcDateTime;
            await ImportAsync(SeimasRequest.Sittings(session.Id), ImportParts.Sittings, _ => open, body => ApplySittings(session.Id, body, ct), ct);
        }

        // Agendas and proceedings of the sittings that started, oldest first: an agenda gives its bills their title and link,
        // so the latest one stands. A day's agendas come before its proceedings: a package moved to the day's other sitting is
        // found by its place in the agenda it was listed in (GroupBillsAsync).
        var sessionIds = sessions.Select(s => s.Id).ToList();
        var all = await db.Sittings.AsNoTracking().Where(s => sessionIds.Contains(s.SessionId)).ToListAsync(ct);
        var started = all.Where(s => s.StartsAt is not null).OrderBy(s => s.StartsAt).ToList();
        foreach (var day in started.GroupBy(s => VilniusTime.DateOf(s.StartsAt!.Value)))
        {
            foreach (var sitting in day)
            {
                await ImportEachAsync(
                    SeimasRequest.Agenda(sitting.Id), ImportParts.Sittings, _ => sitting.StartsAt >= recent, body => ApplyAgenda(sitting.Id, body, ct), ct);
            }

            foreach (var sitting in day)
            {
                await ImportEachAsync(
                    SeimasRequest.Proceedings(sitting.Id), ImportParts.Sittings, _ => sitting.StartsAt >= recent, body => ApplyProceedings(sitting.Id, body, ct), ct);
            }
        }

        // Then the proposed agendas of the next sittings of the open sessions that have not started (design 7.2), on every run:
        // they date their sitting and hold the day's bills before it starts. A forced run reads the same few, not the whole
        // session ahead. No proceedings: nothing has happened yet.
        var today = VilniusTime.DateOf(now);
        var openSessions = sessions.Where(s => s.To is null || s.To.Value >= today).Select(s => s.Id).ToHashSet();
        var upcoming = ImportSchedule.UpcomingSittings(
            all.Where(s => openSessions.Contains(s.SessionId)).Select(s => new SittingTimes(s.Id, s.Number, s.StartsAt, s.PlannedStartsAt)),
            today,
            settings.UpcomingSittings);
        foreach (var sittingId in upcoming)
        {
            await ImportEachAsync(SeimasRequest.Agenda(sittingId), ImportParts.Sittings, _ => true, body => ApplyAgenda(sittingId, body, ct), ct);
        }

        await ApplyApprovedAgendasAsync(ct);

        // Then the per-MP results, newest vote first, so a sitting day's results do not wait behind older ones.
        var sittingIds = started.Select(s => s.Id).ToList();
        var votes = await (from v in db.Votes.AsNoTracking()
                           join i in db.AgendaItems on v.AgendaItemId equals i.Id
                           where sittingIds.Contains(i.SittingId) && !v.IsConsensus
                           orderby v.HeldAt descending, v.Id descending
                           select new { v.Id, v.HeldAt, v.HasResult }).ToListAsync(ct);
        foreach (var vote in votes)
        {
            await ImportEachAsync(
                SeimasRequest.VoteResults(vote.Id),
                ImportParts.Votes,
                s => ImportSchedule.IsResultDue(now, vote.HeldAt, vote.HasResult, s.FetchedAt, settings.RefetchDays, settings.ResultRefetchDays),
                body => ApplyVoteResult(termId, vote.Id, body, ct),
                ct);
        }

        // Design 7.2, "How a bill ended": an adoption e-seimas's status named before its vote was read here.
        await BillOutcomeWrites.MarkStoredAsync(db, ct);
        _run.Changes += CountDataChanges();
        Note(ImportChangeNotes.Of(db.ChangeTracker.Entries()));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        // The committees' sittings and the agendas of those ahead (design 8.32.1, 8.32.2): at most hourly, after the votes and
        // before the TAIS projects; a forced run of the sittings reads them too. Then each committee day they decide. An unchanged
        // list is applied again too: the sittings on it pass with the days.
        await ImportAsync(
            SeimasRequest.CommitteeSittings(), ImportParts.Sittings, s => ImportSchedule.IsCommitteesDue(now, s.FetchedAt),
            body => ApplyCommitteeSittings(termId, body, ct), ct, applyUnchanged: true);
        var todayStart = VilniusTime.StartOf(today);
        var horizon = VilniusTime.StartOf(today.AddDays(AgendaEntryRules.DaysAhead + 1));
        var ahead = await db.CommitteeSittings.AsNoTracking()
            .Where(s => s.GoneAt == null && !s.Cancelled && s.StartsAt >= todayStart && s.StartsAt < horizon)
            .Select(s => s.SeimasId).Distinct().OrderBy(id => id).ToListAsync(ct);
        foreach (var sittingId in ahead)
        {
            await ImportEachAsync(
                SeimasRequest.CommitteeAgenda(sittingId), ImportParts.Sittings, s => ImportSchedule.IsCommitteesDue(now, s.FetchedAt),
                body => ApplyCommitteeAgenda(sittingId, body, ct), ct);
        }

        await ApplyCommitteeDaysAsync(today, ct);

        // The day's TAIS projects, after the sittings: last, so its failure leaves everything above applied. At most hourly,
        // and no manual job forces it (none of the parts names it, design 7.2).
        await ImportAsync(SeimasRequest.Projects(), ImportParts.None, s => ImportSchedule.IsProjectsDue(now, s.FetchedAt), body => ApplyProjects(body, ct), ct);
        await ImportPastCommitteeAgendasAsync(ct);
    }

    /// <summary>
    /// Design 8.32.2, "The bills a committee has had": the agendas of the sittings that are over, each read once after its day, the latest first and at
    /// most <see cref="CommitteeSittingRules.PastPerRun"/> a run, so that the whole term is read within a day or two of the first run; and those an older
    /// parser read, again from what is stored. Last of all, and nothing here fails the run: one the service does not give, or gives an answer that cannot be read
    /// for, waits a day behind the others, and after <see cref="CommitteeSittingRules.PastFailures"/> of them the next run goes on with the rest.
    /// </summary>
    private async Task ImportPastCommitteeAgendasAsync(CancellationToken ct)
    {
        var agendas = SeimasServices.CommitteeAgenda + "?";
        var older = (await db.FetchStates.AsNoTracking().Where(s => s.ParserVersion != ParserVersion && s.Request.StartsWith(agendas)).Select(s => s.Request).ToListAsync(ct))
            .Select(r => long.Parse(r[(r.LastIndexOf('=') + 1)..], CultureInfo.InvariantCulture)).ToList();
        var retry = clock.GetUtcNow() - CommitteeSittingRules.PastRetry;
        var due = (await db.PastCommitteeSittings.AsNoTracking()
                .Where(s => (s.ReadAt == null || older.Contains(s.SeimasId)) && (s.FailedAt == null || s.FailedAt <= retry))
                .Select(s => new { s.SeimasId, s.StartsAt, s.FailedAt }).Distinct()
                .OrderBy(s => s.FailedAt != null).ThenBy(s => s.FailedAt).ThenByDescending(s => s.StartsAt).ThenByDescending(s => s.SeimasId).Take(CommitteeSittingRules.PastPerRun).ToListAsync(ct))
            .DistinctBy(s => s.SeimasId).ToList();
        var failures = 0;
        foreach (var sitting in due)
        {
            var dayEnd = VilniusTime.StartOf(VilniusTime.DateOf(sitting.StartsAt).AddDays(1));
            try
            {
                await ImportAsync(
                    SeimasRequest.CommitteeAgenda(sitting.SeimasId), ImportParts.None, s => s.FetchedAt < dayEnd,
                    body => ApplyPastCommitteeAgenda(sitting.SeimasId, body, ct), ct, applyUnchanged: true);
            }
            catch (Exception ex) when (ex is SeimasUnavailableException or SeimasFormatException)
            {
                // One agenda the service never gives must not stop those after it; a service that is down is not asked a hundred times. What an
                // unreadable one had begun to change was rolled back, and is dropped with it.
                db.ChangeTracker.Clear();
                var failed = clock.GetUtcNow();
                await db.PastCommitteeSittings.Where(s => s.SeimasId == sitting.SeimasId).ExecuteUpdateAsync(u => u.SetProperty(s => s.FailedAt, failed), ct);
                logger.LogWarning("Parliament import {RunId}: the agenda of the past committee sitting {Sitting} could not be read ({Reason}); tried again in a day", _run.Id, sitting.SeimasId, ex.Message);
                if (++failures == CommitteeSittingRules.PastFailures)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Design 7.2: the proposals to bills from data.gov.lt, every one registered since the term began, at most every six hours,
    /// stored and applied like any answer. Not read while <c>Proposals:BaseAddress</c> is empty; no manual job forces it. The
    /// portal is a second source, read after the walk whether or not the Seimas answered (the proposals then attach to the
    /// bills already stored): when it cannot be reached the run goes on as the Seimas's answers make it, and the next run asks
    /// again; an answer it cannot read is passed over and fails the run, like an unreadable sitting. The same answer is applied
    /// again at each reading: a proposal can be there before its bill or its MP is stored, and attaches once they are.
    /// </summary>
    private async Task ImportProposalsAsync(int termId, DateTimeOffset now, CancellationToken ct)
    {
        if (proposalsOptions.Value.BaseAddress is null)
        {
            return;
        }

        var term = await db.Terms.AsNoTracking().Where(t => t.Id == termId).Select(t => new { t.From }).FirstOrDefaultAsync(ct);
        if (term is null)
        {
            return; // nothing stored yet to attach them to: the first run that reaches the Seimas brings the term and its bills
        }

        var from = term.From;
        var request = ProposalsClient.Request(from);
        try
        {
            await ImportEachAsync(
                request, ImportParts.None, s => ImportSchedule.IsProposalsDue(now, s.FetchedAt), body => ApplyProposals(termId, body, ct), ct,
                (_, token) => proposalsClient.GetAsync(from, token), applyUnchanged: true);
        }
        catch (SeimasUnavailableException ex)
        {
            logger.LogWarning("Parliament import {RunId}: the proposals could not be read from data.gov.lt ({Reason}); asked again at the next run", _run.Id, ex.Message);
        }
    }

    /// <summary>
    /// Design 7.2: the acts the Seimas adopted since the term began, from the Register of Legal Acts through the data portal,
    /// at most every six hours, stored and applied like any answer. Not read while <c>LegalActs:BaseAddress</c> is empty; no
    /// manual job forces it. Like the proposals, a second source read after the walk whatever the Seimas answered: when the
    /// portal cannot be reached the run goes on and the next run asks again; an answer it cannot read fails the run.
    /// </summary>
    private async Task ImportLegalActsAsync(int termId, DateTimeOffset now, CancellationToken ct)
    {
        if (legalActsOptions.Value.BaseAddress is null)
        {
            return;
        }

        var term = await db.Terms.AsNoTracking().Where(t => t.Id == termId).Select(t => new { t.From }).FirstOrDefaultAsync(ct);
        if (term is null)
        {
            return; // nothing stored yet: the acts would match no bill
        }

        var from = term.From;
        try
        {
            await ImportEachAsync(
                LegalActsClient.Request(from), ImportParts.None, s => ImportSchedule.IsLegalActsDue(now, s.FetchedAt), body => ApplyLegalActs(body, ct), ct,
                (_, token) => legalActsClient.GetAsync(from, token));
        }
        catch (SeimasUnavailableException ex)
        {
            logger.LogWarning("Parliament import {RunId}: the legal acts could not be read from the data portal ({Reason}); asked again at the next run", _run.Id, ex.Message);
        }
    }

    /// <summary>
    /// One of the many per-sitting or per-vote requests (<see cref="ImportAsync"/>): an answer the parsers cannot read is left
    /// unparsed, noted on the run and passed over, so the sittings and votes after it are still read; the run fails at the end
    /// and the next one asks for it again. An outage (<see cref="SeimasUnavailableException"/>) still stops the run at once.
    /// </summary>
    private async Task ImportEachAsync(
        SeimasRequest request, ImportParts part, Func<FetchState, bool> due, Func<byte[], Task> apply, CancellationToken ct,
        Func<SeimasRequest, CancellationToken, Task<SeimasResponse>>? fetch = null, bool applyUnchanged = false)
    {
        try
        {
            await ImportAsync(request, part, due, apply, ct, fetch, applyUnchanged);
        }
        catch (SeimasFormatException ex)
        {
            // The apply's transaction was rolled back; what it had begun to change is dropped with it.
            db.ChangeTracker.Clear();
            _unreadable.Add($"{request.RelativeUri}: {ex.Message}");
            logger.LogError(ex, "Parliament import {RunId}: the answer to {Request} could not be read; going on with the next request", _run.Id, request.RelativeUri);
        }
    }

    /// <summary>
    /// Whether a vote result is waiting for the MP list (<see cref="ApplyVoteResult"/>): left unparsed, with an answer first
    /// fetched no earlier than the list was last read (<paramref name="membersFetchedAt"/>).
    /// </summary>
    private async Task<bool> ResultsWaitingForMembersAsync(DateTimeOffset? membersFetchedAt, CancellationToken ct)
    {
        if (membersFetchedAt is not { } fetched)
        {
            return false;
        }

        var prefix = SeimasServices.VoteResults + "?";
        return await (from s in db.FetchStates.AsNoTracking()
                      join r in db.RawDocuments on s.RawDocumentId equals r.Id
                      where s.ParsedAt == null && s.Request.StartsWith(prefix) && r.FirstFetchedAt >= fetched
                      select s.Request).AnyAsync(ct);
    }

    /// <summary>
    /// One request: skipped when it was parsed, its <paramref name="part"/> is not forced and <paramref name="due"/> says it
    /// cannot have changed (a response parsed by an older parser is then applied again from the stored body, without
    /// asking the service); otherwise fetched, stored raw, and parsed from the stored body unless it is the body already
    /// applied by this parser. <paramref name="fetch"/> asks another source than the open-data service;
    /// <paramref name="applyUnchanged"/> applies a fetched body that is the one already applied too, for an answer whose rows
    /// attach to what other answers stored.
    /// </summary>
    private async Task ImportAsync(
        SeimasRequest request, ImportParts part, Func<FetchState, bool> due, Func<byte[], Task> apply, CancellationToken ct,
        Func<SeimasRequest, CancellationToken, Task<SeimasResponse>>? fetch = null, bool applyUnchanged = false)
    {
        var key = request.RelativeUri;
        var state = _states.GetValueOrDefault(key);
        var parsed = state is { ParsedAt: not null };
        var applied = parsed && state!.ParserVersion == ParserVersion;
        if (parsed && !ImportSchedule.IsForced(_force, part) && !due(state!))
        {
            if (!applied)
            {
                var stored = await db.RawDocuments.AsNoTracking().Where(r => r.Id == state!.RawDocumentId).Select(r => r.Body).FirstAsync(ct);
                await ApplyStoredAsync(key, Decompress(stored), apply, ct);
            }

            return;
        }

        var response = await (fetch ?? client.GetAsync)(request, ct);
        _run.Requests++;
        _run.Synthetic |= response.Synthetic;

        var now = clock.GetUtcNow();
        // The same data made at another second is the same answer (SeimasAnswers): its first copy stays the stored one.
        var hash = SeimasAnswers.Fingerprint(response.Body);

        // A body already stored is only marked as seen again, without loading it: most answers are unchanged.
        var rawId = await db.RawDocuments.Where(r => r.Request == key && r.Sha256 == hash).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        if (rawId is not null)
        {
            await db.RawDocuments.Where(r => r.Request == key && r.Sha256 == hash).ExecuteUpdateAsync(u => u.SetProperty(r => r.LastFetchedAt, now), ct);
        }
        else
        {
            rawId = Ids.New(clock);
            db.RawDocuments.Add(new RawDocument
            {
                Id = rawId.Value,
                Request = key,
                Service = request.Service,
                Url = response.Url.ToString(),
                Sha256 = hash,
                Body = Compress(response.Body),
                Synthetic = response.Synthetic,
                ImportRunId = _run.Id,
                FirstFetchedAt = now,
                LastFetchedAt = now,
            });
        }

        var unchanged = applied && state!.RawDocumentId == rawId.Value;
        var tracked = await db.FetchStates.FindAsync([key], ct);
        if (tracked is null)
        {
            tracked = new FetchState { Request = key };
            db.FetchStates.Add(tracked);
        }

        tracked.RawDocumentId = rawId.Value;
        tracked.FetchedAt = now;
        if (!unchanged)
        {
            tracked.ParsedAt = null;
        }

        await db.SaveChangesAsync(ct); // the raw response is stored before anything is parsed
        db.ChangeTracker.Clear();
        _states[key] = tracked;
        if (!unchanged)
        {
            _run.ChangedAnswers = (_run.ChangedAnswers ?? 0) + 1;
            // The stored body is this one, but for the second it was made at (the same fingerprint).
            await ApplyStoredAsync(key, response.Body, apply, ct);
        }
        else if (applyUnchanged)
        {
            await ApplyStoredAsync(key, response.Body, apply, ct);
        }
    }

    /// <summary>Parses a stored body and commits the data together with "parsed by this parser version".</summary>
    private async Task ApplyStoredAsync(string key, byte[] body, Func<byte[], Task> apply, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        _keepUnparsed = false;
        await apply(body);
        var tracked = await db.FetchStates.FindAsync([key], ct) ?? throw new InvalidOperationException($"No fetch state for {key}.");
        tracked.ParsedAt = _keepUnparsed ? null : clock.GetUtcNow();
        if (!_keepUnparsed)
        {
            tracked.ParserVersion = ParserVersion;
        }

        _run.Changes += CountDataChanges();
        Note(ImportChangeNotes.Of(db.ChangeTracker.Entries()));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        _states[key] = tracked;
    }

    private int CountDataChanges() => db.ChangeTracker.Entries()
        .Count(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
            && e.Entity is not (FetchState or RawDocument or ImportRun or ImportChange or PastCommitteeSitting));

    /// <summary>Design 7.2, "What each run brought": what the change being saved brought, saved with it.</summary>
    private void Note(IEnumerable<ImportChangeNote> notes)
    {
        foreach (var note in notes)
        {
            db.ImportChanges.Add(new ImportChange { Id = Ids.New(clock), ImportRunId = _run.Id, Kind = note.Kind, Subject = note.Subject, Count = note.Count });
        }
    }

    // ---- Apply: parse a stored body and upsert by Seimas identifiers ------------------------------------------------

    private async Task ApplyTerms(byte[] body)
    {
        var parsed = SeimasParsers.Terms(body);
        var ids = parsed.Select(t => t.Id).ToList();
        var existing = await db.Terms.Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
        foreach (var t in parsed)
        {
            if (!existing.TryGetValue(t.Id, out var term))
            {
                term = new Term { Id = t.Id };
                db.Terms.Add(term);
            }

            term.Name = t.Name;
            term.From = t.From;
            term.To = t.To;
        }
    }

    private async Task ApplyMembers(int termId, byte[] body, CancellationToken ct)
    {
        _termMps = null;
        var parsed = SeimasParsers.Members(body);
        var seimasIds = parsed.Select(m => m.PersonId).ToList();
        var people = await db.People.Where(p => seimasIds.Contains(p.SeimasPersonId)).ToDictionaryAsync(p => p.SeimasPersonId, ct);
        var slugs = (await db.People.Select(p => p.Slug).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var personIds = people.Values.Select(p => p.Id).ToList();
        var mandates = await db.Mandates.Where(m => m.TermId == termId && personIds.Contains(m.PersonId)).ToDictionaryAsync(m => m.PersonId, ct);
        var bodies = await db.Bodies.Where(b => b.TermId == termId).ToDictionaryAsync(b => b.SeimasId, ct);
        var bodySlugs = bodies.Values.Select(b => b.Slug).ToHashSet(StringComparer.Ordinal);
        var bodyIds = bodies.Values.Select(b => b.Id).ToList();
        var memberships = await db.Memberships.Where(m => bodyIds.Contains(m.BodyId)).ToListAsync(ct);
        var contacts = await db.Contacts.Where(c => personIds.Contains(c.PersonId)).ToListAsync(ct);

        // Each MP's memberships and contacts are taken as the whole truth below, so an answer whose shape changed must not
        // read as every MP having none: no MP at all, or not one membership or contact in the whole answer while the term has
        // some, is a format error, not an emptied list (as the agenda's answer with no item changes none).
        if (parsed.Count == 0)
        {
            throw new SeimasFormatException($"The MP list of term {termId} lists no MP.");
        }

        if (memberships.Count > 0 && parsed.All(m => m.Memberships.Count == 0))
        {
            throw new SeimasFormatException($"The MP list of term {termId} gives no MP a membership, while {memberships.Count} are stored.");
        }

        if (contacts.Count > 0 && parsed.All(m => m.Contacts.Count == 0))
        {
            throw new SeimasFormatException($"The MP list of term {termId} gives no MP a contact, while {contacts.Count} are stored.");
        }

        var bodyNames = CurrentBodyNames(parsed.SelectMany(m => m.Memberships));
        foreach (var m in parsed)
        {
            if (!people.TryGetValue(m.PersonId, out var person))
            {
                var slug = Slugs.Unique($"{m.FirstName} {m.LastName}", m.PersonId.ToString(System.Globalization.CultureInfo.InvariantCulture), slugs.Contains);
                slugs.Add(slug);
                person = new Person { Id = Ids.New(clock), SeimasPersonId = m.PersonId, Slug = slug };
                db.People.Add(person);
                people[m.PersonId] = person;
            }

            person.FirstName = m.FirstName;
            person.LastName = m.LastName;
            person.Gender = m.Gender;

            if (!mandates.TryGetValue(person.Id, out var mandate))
            {
                mandate = new Mandate { Id = Ids.New(clock), PersonId = person.Id, TermId = termId };
                db.Mandates.Add(mandate);
            }

            mandate.From = m.From;
            mandate.To = m.To;
            mandate.NominatingParty = m.NominatingParty;
            mandate.ElectedHow = m.ElectedHow;
            mandate.Constituency = m.Constituency;
            mandate.TermsServed = m.TermsServed;

            // Memberships of this term: the response is the whole truth for this person.
            var wanted = new List<Membership>();
            foreach (var ms in m.Memberships)
            {
                if (!bodies.TryGetValue(ms.BodyId, out var body2))
                {
                    var slug = Slugs.Unique(ms.BodyName, ms.BodyId.ToString(System.Globalization.CultureInfo.InvariantCulture), bodySlugs.Contains);
                    bodySlugs.Add(slug);
                    body2 = new Body { Id = Ids.New(clock), SeimasId = ms.BodyId, TermId = termId, Slug = slug };
                    db.Bodies.Add(body2);
                    bodies[ms.BodyId] = body2;
                }

                body2.Name = bodyNames[ms.BodyId];
                body2.Kind = ms.Kind;

                var membership = memberships.FirstOrDefault(x => x.PersonId == person.Id && x.BodyId == body2.Id && x.From == ms.From);
                if (membership is null)
                {
                    membership = new Membership { Id = Ids.New(clock), PersonId = person.Id, BodyId = body2.Id, From = ms.From };
                    db.Memberships.Add(membership);
                    memberships.Add(membership);
                }

                membership.Role = ms.Role;
                membership.To = ms.To;
                wanted.Add(membership);
            }

            db.Memberships.RemoveRange(memberships.Where(x => x.PersonId == person.Id && !wanted.Contains(x)).ToList());
            memberships.RemoveAll(x => x.PersonId == person.Id && !wanted.Contains(x));

            var currentContacts = contacts.Where(c => c.PersonId == person.Id).ToList();
            foreach (var c in m.Contacts.Distinct())
            {
                if (!currentContacts.Any(x => x.Kind == c.Kind && x.Value == c.Value))
                {
                    db.Contacts.Add(new Contact { Id = Ids.New(clock), PersonId = person.Id, Kind = c.Kind, Value = c.Value });
                }
            }

            db.Contacts.RemoveRange(currentContacts.Where(x => !m.Contacts.Contains(new ParsedContact(x.Kind, x.Value))));
        }
    }

    private async Task ApplySessions(int termId, byte[] body, CancellationToken ct)
    {
        var parsed = SeimasParsers.Sessions(body);
        var ids = parsed.Select(s => s.Id).ToList();
        var existing = await db.Sessions.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        foreach (var s in parsed)
        {
            if (!existing.TryGetValue(s.Id, out var session))
            {
                session = new Session { Id = s.Id };
                db.Sessions.Add(session);
            }

            session.TermId = termId;
            session.Name = s.Name;
            session.From = s.From;
            session.To = s.To;
        }
    }

    private async Task ApplySittings(long sessionId, byte[] body, CancellationToken ct)
    {
        var parsed = SeimasParsers.Sittings(body);
        var ids = parsed.Select(s => s.Id).ToList();
        var existing = await db.Sittings.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        foreach (var s in parsed)
        {
            if (!existing.TryGetValue(s.Id, out var sitting))
            {
                sitting = new Sitting { Id = s.Id };
                db.Sittings.Add(sitting);
            }

            sitting.SessionId = sessionId;
            sitting.Number = s.Number;
            sitting.Kind = s.Kind;
            sitting.StartsAt = s.StartsAt;
            sitting.EndsAt = s.EndsAt;
            sitting.StenogramUrl = s.StenogramUrl ?? sitting.StenogramUrl;
        }
    }

    /// <summary>
    /// A sitting's agenda: its items, which of its stored items it still lists (an answer with no item is not taken as an
    /// emptied agenda and changes none), and its planned time, which dates a sitting that has not started (design 7.2).
    /// </summary>
    private async Task ApplyAgenda(long sittingId, byte[] body, CancellationToken ct)
    {
        var parsed = SeimasParsers.Agenda(body);
        var times = SeimasParsers.AgendaTimes(body);
        var sitting = await db.Sittings.FirstAsync(s => s.Id == sittingId, ct);
        sitting.PlannedStartsAt = times.From ?? sitting.PlannedStartsAt;
        sitting.PlannedEndsAt = times.To ?? sitting.PlannedEndsAt;

        var ids = parsed.Select(i => i.Id).ToList();
        var items = await db.AgendaItems.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        await UpsertAgendaItems(sittingId, parsed, items, fromAgenda: true, ct);
        if (parsed.Count > 0)
        {
            var unlisted = await db.AgendaItems.Where(i => i.SittingId == sittingId && i.Listed && !ids.Contains(i.Id)).ToListAsync(ct);
            foreach (var item in unlisted)
            {
                item.Listed = false;
            }
        }
    }

    /// <summary>
    /// Design 8.4, "The approved agenda", on every run after the agendas: each day from today on with a sitting that started is
    /// approved, and its bills are the items its sittings' latest agendas list (<see cref="AgendaItem.Listed"/>), the sittings
    /// dated that day by their agenda that have not started included, so an evening sitting's bills keep their day before it
    /// starts. The day's rows of the approved agenda follow the list as an entered day does (<see cref="AgendaEntryRules.Diff"/>);
    /// the day's entered rows are taken off; a moderator's rows are not touched and still win
    /// (<see cref="PlannedAgenda.Current"/>). Run on every run, not when an agenda answer changes: the proposed agenda read
    /// before the start is usually the approved one, byte for byte.
    /// </summary>
    private async Task ApplyApprovedAgendasAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = VilniusTime.DateOf(now);
        var todayStart = VilniusTime.StartOf(today);
        var sittings = await db.Sittings.AsNoTracking()
            .Where(s => (s.StartsAt ?? s.PlannedStartsAt) >= todayStart)
            .Select(s => new { s.StartsAt, s.PlannedStartsAt })
            .ToListAsync(ct);
        foreach (var day in sittings.GroupBy(s => ImportSchedule.SittingDay(s.StartsAt, s.PlannedStartsAt)!.Value).OrderBy(g => g.Key))
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var changes = await ApplyApprovedDayAsync(day.Key, day.Any(s => s.StartsAt is not null), today, now, ct);
            if (changes > 0)
            {
                Note([ImportChangeNotes.ApprovedDay(day.Key, changes)]);
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            db.ChangeTracker.Clear();
            _run.Changes += changes;
        }
    }

    /// <summary>One approved day (<see cref="ApplyApprovedAgendasAsync"/>); returns how many planned rows it added or took off.</summary>
    private async Task<int> ApplyApprovedDayAsync(DateOnly day, bool started, DateOnly today, DateTimeOffset now, CancellationToken ct)
    {
        var dayStart = VilniusTime.StartOf(day);
        var dayEnd = VilniusTime.StartOf(day.AddDays(1));
        var listed = await (from i in db.AgendaItems.AsNoTracking()
                            join s in db.Sittings.AsNoTracking() on i.SittingId equals s.Id
                            join b in db.Bills.AsNoTracking() on i.BillId equals b.Id
                            where i.Listed && (s.StartsAt ?? s.PlannedStartsAt) >= dayStart && (s.StartsAt ?? s.PlannedStartsAt) < dayEnd
                            select new { b.Number, i.Stage, Start = s.StartsAt ?? s.PlannedStartsAt, SittingId = s.Id, i.Position, i.Id })
            .ToListAsync(ct);
        // The day's agenda order: its sittings by time, each in its own agenda's order.
        var bills = ApprovedAgendaRules.Bills(listed
            .OrderBy(i => i.Start).ThenBy(i => i.SittingId).ThenBy(i => i.Position ?? int.MaxValue).ThenBy(i => i.Id)
            .Select(i => ((string?)i.Number, (string?)i.Stage)));
        if (!ApprovedAgendaRules.Decides(day, today, started, bills.Count))
        {
            return 0;
        }

        var changed = 0;
        var rows = await db.PlannedItems
            .Where(p => p.PlannedDate == day && p.GoneAt == null && p.Source != PlannedSources.Moderator)
            .ToListAsync(ct);
        var approved = rows.Where(p => p.Source == PlannedSources.Approved).ToList();
        var diff = AgendaEntryRules.Diff(approved.Select(r => new EnteredRow(r.BillNumber, r.Stage)).ToList(), bills);
        var rowOf = approved.GroupBy(r => r.BillNumber, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var change in diff.Bills)
        {
            if (change.Change == AgendaEntryChanges.Unchanged)
            {
                rowOf[change.Line.Number].LastSeen = now;
                rowOf[change.Line.Number].Position = change.Line.Line;
                continue;
            }

            if (change.Change == AgendaEntryChanges.StageChanged)
            {
                rowOf[change.Line.Number].GoneAt = now;
            }

            changed++;
            db.PlannedItems.Add(new PlannedItem
            {
                Id = Ids.New(clock),
                BillNumber = change.Line.Number,
                PlannedDate = day,
                Stage = change.Line.Stage,
                Position = change.Line.Line,
                Source = PlannedSources.Approved,
                FirstSeen = now,
                LastSeen = now,
            });
        }

        foreach (var row in approved.Where(r => diff.Removed.Contains(r.BillNumber)))
        {
            row.GoneAt = now;
            changed++;
        }

        // The entered draft of the day gives way to the approved agenda.
        foreach (var row in rows.Where(r => r.Source == PlannedSources.Entry))
        {
            row.GoneAt = now;
            changed++;
        }

        return changed;
    }

    private async Task UpsertAgendaItems(long sittingId, IReadOnlyList<ParsedAgendaItem> parsed, Dictionary<long, AgendaItem> items,
        bool fromAgenda, CancellationToken ct)
    {
        if (parsed.Count == 0)
        {
            return;
        }

        var numbers = parsed.Where(i => i.BillNumber is not null).Select(i => i.BillNumber!).Distinct().ToList();
        var bills = await db.Bills.Where(b => numbers.Contains(b.Number)).ToDictionaryAsync(b => b.Number, ct);
        var laterAgenda = fromAgenda ? await GivenLaterAsync(sittingId, bills.Values.Select(b => b.Id).ToList(), ct) : [];
        var addresses = bills.Values.ToDictionary(b => b.Id, b => b.ESeimasUrl);
        var position = 0;
        foreach (var i in parsed)
        {
            position++;
            Bill? bill = null;
            if (i.BillNumber is { } number)
            {
                if (!bills.TryGetValue(number, out bill))
                {
                    bill = new Bill { Id = Ids.New(clock), Number = number };
                    db.Bills.Add(bill);
                    bills[number] = bill;
                }

                // A proceedings item can have a truncated title and no official document link.
                if (fromAgenda || bill.Title.Length == 0)
                {
                    bill.Title = i.Title;
                }

                // An earlier sitting's agenda, read again after a later one, does not bring back the bill's earlier version.
                if (string.IsNullOrEmpty(bill.ESeimasUrl) || !laterAgenda.Contains(bill.Id))
                {
                    bill.ESeimasUrl = i.BillUrl ?? bill.ESeimasUrl;
                }
            }

            if (!items.TryGetValue(i.Id, out var item))
            {
                item = new AgendaItem { Id = i.Id };
                db.AgendaItems.Add(item);
                items.Add(i.Id, item);
            }
            else if (!fromAgenda)
            {
                // An item the agenda listed without a bill: the proceedings only add the bill. Its sitting, number, title
                // and stage stay the agenda's (the proceedings' title can be cut short).
                item.BillId = bill?.Id ?? item.BillId;
                continue;
            }

            item.SittingId = sittingId;
            item.BillDocumentId = fromAgenda && bill is not null
                ? BillTextPages.BillDocumentId(i.BillUrl) ?? (item.BillId == bill.Id ? item.BillDocumentId : null)
                : null;
            item.BillId = bill?.Id;
            item.Number = i.Number;
            item.Title = i.Title;
            item.Stage = i.Stage;
            item.Position = fromAgenda ? position : null;
            item.Listed = fromAgenda;
        }

        // Design 8.13.3: another document in place of the one before is the bill's newer version, which its description is compared with.
        foreach (var bill in bills.Values)
        {
            if (addresses.TryGetValue(bill.Id, out var before) && BillTextPages.BillDocumentId(before) is { } earlier
                && BillTextPages.BillDocumentId(bill.ESeimasUrl) is { } current && current != earlier)
            {
                bill.VersionChangedAt = clock.GetUtcNow();
            }
        }
    }

    /// <summary>Which of the bills the agenda of a sitting later than this one lists with a document; one listed there without a link says nothing of the version.</summary>
    private async Task<HashSet<Guid>> GivenLaterAsync(long sittingId, List<Guid> billIds, CancellationToken ct)
    {
        var sitting = await db.Sittings.FirstAsync(s => s.Id == sittingId, ct);
        if ((sitting.StartsAt ?? sitting.PlannedStartsAt) is not { } start)
        {
            return [];
        }

        return await (from i in db.AgendaItems
                      join s in db.Sittings on i.SittingId equals s.Id
                      where i.Listed && i.BillDocumentId != null && i.BillId != null && billIds.Contains(i.BillId.Value) && (s.StartsAt ?? s.PlannedStartsAt) > start
                      select i.BillId!.Value).ToHashSetAsync(ct);
    }

    private async Task ApplyProceedings(long sittingId, byte[] body, CancellationToken ct)
    {
        var parsed = SeimasParsers.Proceedings(body);
        var itemIds = parsed.Items.Select(i => i.Id).ToList();
        var items = await db.AgendaItems.Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var additions = parsed.Items.Where(i => !items.TryGetValue(i.Id, out var item) || (item.BillId is null && i.BillNumber is not null)).ToList();
        await UpsertAgendaItems(sittingId, additions, items, fromAgenda: false, ct);
        var groupBills = await GroupBillsAsync(sittingId, parsed.Groups.Values, items, ct);

        var voteIds = parsed.Votes.Select(v => v.VoteId).ToList();
        var votes = await db.Votes.Where(v => voteIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        var links = (await db.VoteBills.Where(l => voteIds.Contains(l.VoteId)).ToListAsync(ct)).ToLookup(l => l.VoteId);
        foreach (var v in parsed.Votes)
        {
            var item = items[v.AgendaItemId];
            if (!votes.TryGetValue(v.VoteId, out var vote))
            {
                vote = new Vote { Id = v.VoteId };
                db.Votes.Add(vote);
            }

            // Design 7.2: a vote is on its item's bill and, for a vote on a group of items, on every bill of the group; the
            // main bill is the item's, otherwise the group's first.
            var bills = new List<Guid>();
            if (item.BillId is { } own)
            {
                bills.Add(own);
            }

            if (v.GroupId is { } group && groupBills.TryGetValue(group, out var ofGroup))
            {
                bills.AddRange(ofGroup.Where(b => !bills.Contains(b)));
            }

            // Design 7.2: a moderator's correction wins over the rules on every re-parse; the import never touches it.
            // The numbers are the stored result's: none for a new vote, whose result is read next (ApplyVoteResult).
            var (kind, stage) = VoteRules.Classify(v.Wording, VoteRules.Stage(v.Stage ?? item.Stage), vote.Totals, vote.AdoptedByStatus);
            var effective = VoteClassification.Effective(new Classification(kind, stage), VoteClassification.CorrectionOf(vote.KindOverride, vote.StageOverride));
            vote.AgendaItemId = item.Id;
            vote.BillId = bills.Count > 0 ? bills[0] : null;
            vote.HeldAt = v.HeldAt;
            vote.Wording = v.Wording;
            vote.IsConsensus = v.IsConsensus;
            vote.Kind = effective.Kind;
            vote.Stage = effective.Stage;

            var stored = links[v.VoteId].ToList();
            db.VoteBills.RemoveRange(stored.Where(l => !bills.Contains(l.BillId)));
            db.VoteBills.AddRange(bills.Where(b => stored.All(l => l.BillId != b)).Select(b => new VoteBill { VoteId = v.VoteId, BillId = b }));
        }

        await ApplySpeechesAsync(itemIds, parsed.Speeches, ct);
    }

    /// <summary>
    /// Design 8.29.1: the kept items' speeches as the proceedings list them now; a speech no longer listed goes. The MP is
    /// matched by <c>asm_id</c>; an MP the import does not know keeps the <c>asm_id</c> and the name as given.
    /// </summary>
    private async Task ApplySpeechesAsync(List<long> itemIds, IReadOnlyList<ParsedSpeech> parsed, CancellationToken ct)
    {
        var stored = await db.Speeches.Where(s => itemIds.Contains(s.AgendaItemId)).ToDictionaryAsync(s => s.Id, ct);
        var listed = parsed.Select(s => s.Id).ToHashSet();
        db.Speeches.RemoveRange(stored.Values.Where(s => !listed.Contains(s.Id)));

        // A speech stored under another item (the proceedings listed it elsewhere before) moves to the item listing it now.
        var ids = parsed.Select(s => s.Id).Where(id => !stored.ContainsKey(id)).ToList();
        var elsewhere = await db.Speeches.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var seimasIds = parsed.Select(s => s.PersonId).OfType<long>().Distinct().ToList();
        var people = await db.People.AsNoTracking().Where(p => seimasIds.Contains(p.SeimasPersonId)).ToDictionaryAsync(p => p.SeimasPersonId, p => p.Id, ct);
        foreach (var s in parsed)
        {
            if (!stored.TryGetValue(s.Id, out var speech))
            {
                if (elsewhere.ContainsKey(s.Id))
                {
                    speech = await db.Speeches.FirstAsync(x => x.Id == s.Id, ct);
                }
                else
                {
                    speech = new Speech { Id = s.Id };
                    db.Speeches.Add(speech);
                }
            }

            speech.AgendaItemId = s.AgendaItemId;
            speech.SeimasPersonId = s.PersonId;
            speech.PersonId = s.PersonId is { } seimasId && people.TryGetValue(seimasId, out var person) ? person : null;
            speech.SpeakerName = Truncate(s.Name, 200);
            speech.SpeakerRole = s.Role is null ? null : Truncate(s.Role, 300);
            speech.StartsAt = s.From;
            speech.EndsAt = s.To;
        }
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    /// <summary>
    /// The bills of each group of items voted on together (design 7.2), in the group's order: the items its <c>nr</c> lists,
    /// found by their agenda number (<see cref="SeimasParsers.AgendaNumber"/>) among the sitting's agenda items, then among those
    /// of the day's other sittings (a package moved from the afternoon to the morning keeps its number in the afternoon's
    /// agenda; register E16), then the items of the proceedings that name the group. Another sitting's item counts only while
    /// its agenda lists it: a withdrawn one's number may have gone to another bill. A number that other sittings give to
    /// different bills finds none.
    /// </summary>
    private async Task<Dictionary<long, List<Guid>>> GroupBillsAsync(
        long sittingId, IEnumerable<ParsedItemGroup> groups, Dictionary<long, AgendaItem> items, CancellationToken ct)
    {
        var list = groups.ToList();
        var result = new Dictionary<long, List<Guid>>();
        if (list.Count == 0)
        {
            return result;
        }

        var sitting = await db.Sittings.AsNoTracking().Where(s => s.Id == sittingId).Select(s => new { s.StartsAt, s.PlannedStartsAt }).FirstAsync(ct);
        var ofDay = new List<long> { sittingId };
        if ((sitting.StartsAt ?? sitting.PlannedStartsAt) is { } at)
        {
            var from = VilniusTime.StartOf(VilniusTime.DateOf(at));
            var to = VilniusTime.StartOf(VilniusTime.DateOf(at).AddDays(1));
            ofDay.AddRange(await db.Sittings.AsNoTracking()
                .Where(s => s.Id != sittingId && (s.StartsAt ?? s.PlannedStartsAt) >= from && (s.StartsAt ?? s.PlannedStartsAt) < to)
                .Select(s => s.Id).ToListAsync(ct));
        }

        var numbered = (await db.AgendaItems.AsNoTracking()
                .Where(i => ofDay.Contains(i.SittingId) && (i.SittingId == sittingId || i.Listed) && i.Number != null && i.BillId != null)
                .Select(i => new { i.SittingId, i.Number, i.BillId, i.Listed })
                .ToListAsync(ct))
            .ToLookup(i => i.SittingId == sittingId);
        var byNumber = numbered[true].OrderByDescending(i => i.Listed)
            .GroupBy(i => SeimasParsers.AgendaNumber(i.Number!), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().BillId!.Value, StringComparer.Ordinal);
        foreach (var elsewhere in numbered[false].GroupBy(i => SeimasParsers.AgendaNumber(i.Number!), StringComparer.Ordinal))
        {
            var ofNumber = elsewhere.Select(i => i.BillId!.Value).Distinct().ToList();
            if (ofNumber.Count == 1)
            {
                byNumber.TryAdd(elsewhere.Key, ofNumber[0]);
            }
        }

        foreach (var group in list)
        {
            var bills = new List<Guid>();
            var found = group.AgendaNumbers.Select(n => byNumber.TryGetValue(n, out var b) ? b : (Guid?)null)
                .Concat(group.ItemIds.Select(id => items.GetValueOrDefault(id)?.BillId));
            foreach (var bill in found.OfType<Guid>().Where(b => !bills.Contains(b)))
            {
                bills.Add(bill);
            }

            result[group.Id] = bills;
        }

        return result;
    }

    private async Task ApplyVoteResult(int termId, long voteId, byte[] body, CancellationToken ct)
    {
        var parsed = SeimasParsers.VoteResult(body);
        var vote = await db.Votes.FirstAsync(v => v.Id == voteId, ct);
        if (parsed is null)
        {
            logger.LogWarning("Vote {VoteId} has no result in open data yet", voteId);
            return;
        }

        if (parsed.VoteId != voteId)
        {
            throw new SeimasFormatException($"Asked for the result of vote {voteId}, got {parsed.VoteId}.");
        }

        vote.For = parsed.Totals.For;
        vote.Against = parsed.Totals.Against;
        vote.Abstain = parsed.Totals.Abstain;
        vote.Voted = parsed.Totals.Voted;
        vote.Seats = parsed.Totals.Seats;
        vote.OfficialNote = parsed.OfficialNote;
        vote.HasResult = true;

        // Design 7.2: whether "Sprendimas nepriimtas" was the adoption after all shows only in the numbers. Any other wording's
        // classification does not depend on them and stays as the proceedings made it.
        if (VoteRules.IsNoDecision(vote.Wording))
        {
            var (kind, stage) = VoteRules.Classify(vote.Wording, itemStage: null, vote.Totals, vote.AdoptedByStatus);
            var effective = VoteClassification.Effective(new Classification(kind, stage), VoteClassification.CorrectionOf(vote.KindOverride, vote.StageOverride));
            vote.Kind = effective.Kind;
            vote.Stage = effective.Stage;
        }

        // Who is who: by asmens_id, or by name among this term's MPs when the row has no id (register R10).
        var mps = await TermMpsAsync(termId, ct);
        var bySeimasId = mps.BySeimasId;
        var byName = mps.ByName;
        var factionOf = mps.FactionsOn(VilniusTime.DateOf(vote.HeldAt));

        var existing = await db.Ballots.Where(b => b.VoteId == voteId).ToDictionaryAsync(b => b.PersonId, ct);
        var seen = new HashSet<Guid>();
        var unmatched = 0;
        var labelFactions = new List<(string Label, Guid Faction)>();
        foreach (var row in parsed.Ballots)
        {
            var person = row.PersonId is { } id && bySeimasId.TryGetValue(id, out var p) ? p
                : byName.GetValueOrDefault(NameKey(row.FirstName, row.LastName));
            if (person is null)
            {
                unmatched++;
                continue;
            }

            if (!seen.Add(person.Id))
            {
                logger.LogWarning("A per-MP row of vote {VoteId} matches an MP of term {TermId} a second time; skipped", voteId, termId);
                continue;
            }

            if (!existing.TryGetValue(person.Id, out var ballot))
            {
                ballot = new Ballot { VoteId = voteId, PersonId = person.Id };
                db.Ballots.Add(ballot);
            }

            ballot.FactionLabel = row.FactionLabel;
            ballot.FactionId = factionOf.GetValueOrDefault(person.Id);
            ballot.Choice = row.Choice;
            if (row.FactionLabel is { } label && ballot.FactionId is { } faction)
            {
                labelFactions.Add((label.Trim(), faction));
            }
        }

        db.Ballots.RemoveRange(existing.Values.Where(b => !seen.Contains(b.PersonId)));
        if (unmatched > 0)
        {
            await WaitForMembersAsync(termId, voteId, unmatched, ct);
        }

        // A label's faction is the faction body most of its MPs belonged to that day. Only such labels get a position:
        // the mixed group's label (no faction body) and unknown labels get none [decided 2026-11-12].
        var factionByLabel = labelFactions.GroupBy(x => x.Label, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.GroupBy(x => x.Faction).OrderByDescending(f => f.Count()).First().Key, StringComparer.Ordinal);
        await statistics.ApplyFactionPositionsAsync(voteId, parsed.Ballots.Select(b => (b.FactionLabel, b.Choice)), factionByLabel, ct);
    }

    /// <summary>
    /// Design 7.2: a result with a ballot row that matches no MP (an MP sworn in after the MP list was last read, which is read
    /// daily, while a sitting day's results are read every 15 minutes) is applied with the rows that match, and left unparsed
    /// (<see cref="_keepUnparsed"/>) until the MP list has been read after the answer was first fetched: the next run reads the
    /// list again (<see cref="ResultsWaitingForMembersAsync"/>) and applies the result again. A row that still matches no MP
    /// then is not an MP of the term: skipped, and the result is parsed.
    /// </summary>
    private async Task WaitForMembersAsync(int termId, long voteId, int unmatched, CancellationToken ct)
    {
        var membersFetchedAt = _states.GetValueOrDefault(SeimasRequest.Members(termId).RelativeUri)?.FetchedAt;
        var rawId = _states[SeimasRequest.VoteResults(voteId).RelativeUri].RawDocumentId;
        var firstFetchedAt = await db.RawDocuments.AsNoTracking().Where(r => r.Id == rawId).Select(r => r.FirstFetchedAt).FirstAsync(ct);
        if (membersFetchedAt is { } fetched && fetched > firstFetchedAt)
        {
            logger.LogWarning("{Count} per-MP row(s) of vote {VoteId} match no MP of term {TermId}, also after the MP list was read again; skipped", unmatched, voteId, termId);
            return;
        }

        _keepUnparsed = true;
        logger.LogWarning("{Count} per-MP row(s) of vote {VoteId} match no MP of term {TermId}; the MP list is read again and the result applied again on the next run", unmatched, voteId, termId);
    }

    /// <summary>
    /// Design 7.2: a Seimas bill among the day's TAIS projects is created when the site does not know it, with TAIS's title
    /// and link; a known bill takes the title and the link only where it has none, so an agenda's title and link stand.
    /// A project without a title creates nothing: a bill is shown by its title.
    /// </summary>
    private async Task ApplyProjects(byte[] body, CancellationToken ct)
    {
        var parsed = SeimasParsers.Projects(body);
        var numbers = parsed.Select(p => p.BillNumber).ToList();
        var bills = await db.Bills.Where(b => numbers.Contains(b.Number)).ToDictionaryAsync(b => b.Number, ct);
        foreach (var p in parsed)
        {
            if (!bills.TryGetValue(p.BillNumber, out var bill))
            {
                if (p.Title is null)
                {
                    continue;
                }

                bill = new Bill { Id = Ids.New(clock), Number = p.BillNumber };
                db.Bills.Add(bill);
                bills[p.BillNumber] = bill;
            }

            if (bill.Title.Length == 0 && p.Title is not null)
            {
                bill.Title = p.Title;
            }

            if (string.IsNullOrEmpty(bill.ESeimasUrl) && p.Url is not null)
            {
                bill.ESeimasUrl = p.Url;
            }

            // Every revision is registered again, so an earlier day is the bill's own and corrects a later one kept before.
            if (p.RegisteredOn is { } registered && (bill.RegisteredOn is not { } kept || registered < kept))
            {
                bill.RegisteredOn = registered;
            }
        }

        // Design 7.2, "Who initiated a bill": a first text that names them settles it; any other bill's page is read (BillStatusReader).
        var prepared = parsed.Where(p => p.PreparedBy is not null && bills.TryGetValue(p.BillNumber, out var b) && b.InitiatorsReadAt is null).ToList();
        if (prepared.Count > 0)
        {
            var mps = await BillInitiatorRules.MpsAsync(db, ct);
            foreach (var p in prepared)
            {
                if (BillInitiatorRules.Of(p.PreparedBy, mps, firstText: true) is { Count: > 0 } initiators)
                {
                    BillInitiatorRules.Note(db, bills[p.BillNumber], initiators, clock.GetUtcNow());
                }
            }
        }

        // Design 7.2, "How a bill ended": the outcomes the projects' status names.
        await BillOutcomeWrites.ApplyAsync(
            db,
            parsed.Where(p => p.Outcome is not null && bills.ContainsKey(p.BillNumber)).ToDictionary(p => bills[p.BillNumber].Id, p => p.Outcome!),
            clock.GetUtcNow(),
            logger,
            ct);

        // Design 8.32.3: the main committees' conclusions linked to the bills, noted once for the conclusions reader.
        var links = SeimasParsers.ConclusionLinks(body).Where(l => bills.ContainsKey(l.BillNumber)).ToList();
        var ids = links.Select(l => l.DocumentId).ToList();
        var known = (await db.ConclusionDocuments.Where(d => ids.Contains(d.Id)).Select(d => d.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var link in links.Where(l => !known.Contains(l.DocumentId)))
        {
            db.ConclusionDocuments.Add(new ConclusionDocument { Id = link.DocumentId, BillNumber = link.BillNumber, FoundAt = clock.GetUtcNow() });
        }
    }

    /// <summary>
    /// Each body's name as it is now: the name its latest membership carries (the latest start, an open one first). Older
    /// memberships keep a body's former name ("Ekonomikos komitetas" for today's "Ekonomikos ir inovacijų komitetas"), and the
    /// name must not depend on which MP the answer lists last: the committees' events and agendas use the current name.
    /// </summary>
    internal static Dictionary<long, string> CurrentBodyNames(IEnumerable<ParsedMembership> memberships) =>
        memberships
            .GroupBy(ms => ms.BodyId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(ms => ms.From).ThenBy(ms => ms.To is null ? 0 : 1).ThenByDescending(ms => ms.To)
                    .ThenBy(ms => ms.BodyName, StringComparer.Ordinal).First().BodyName);

    /// <summary>
    /// Design 8.32.1: each listed sitting of the term that is a committee's (<see cref="CommitteeSittingRules.Match"/>: of the
    /// committee it is listed under, by the body's Seimas identifier, and of each committee its title names) is a row per sitting
    /// and committee, its start, room, title and marks as listed; a sitting from now on that the answer no longer lists gets
    /// <c>gone_at</c>, and loses it when it is listed again. Past sittings are kept as they are; sittings that began more than
    /// <see cref="CommitteeEntryRules.DaysBack"/> days ago are not stored.
    /// </summary>
    private async Task ApplyCommitteeSittings(int termId, byte[] body, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var since = VilniusTime.StartOf(VilniusTime.DateOf(now).AddDays(-CommitteeEntryRules.DaysBack));
        var bodies = await db.Bodies.AsNoTracking()
            .Where(b => b.TermId == termId && b.Kind == BodyKind.Committee)
            .Select(b => new { b.Id, b.SeimasId, b.Name })
            .ToListAsync(ct);
        var committeeNames = bodies.Select(b => new CommitteeName(b.Id, b.Name)).ToList();
        var bySeimasId = bodies.GroupBy(b => b.SeimasId).ToDictionary(g => g.Key, g => g.First().Id);
        var listed = new Dictionary<(long Sitting, Guid Body), (ParsedCommitteeSitting Sitting, CommitteeSittingMatch Match)>();
        foreach (var sitting in SeimasParsers.CommitteeSittings(body))
        {
            if (sitting.TermId != termId || sitting.StartsAt < since)
            {
                continue;
            }

            var unit = bySeimasId.TryGetValue(sitting.UnitId, out var id) ? id : (Guid?)null;
            if (CommitteeSittingRules.Match(sitting.Title, unit, committeeNames) is not { } match)
            {
                continue;
            }

            foreach (var committee in match.Committees)
            {
                listed.TryAdd((sitting.Id, committee), (sitting, match));
            }
        }

        await KeepPastSittingsAsync(termId, body, bySeimasId, committeeNames, VilniusTime.StartOf(VilniusTime.DateOf(now)), ct);

        var rows = await db.CommitteeSittings.Where(r => r.StartsAt >= since).ToListAsync(ct);
        var byKey = rows.ToDictionary(r => (r.SeimasId, r.BodyId));
        foreach (var ((sittingId, bodyId), (sitting, match)) in listed)
        {
            if (!byKey.TryGetValue((sittingId, bodyId), out var row))
            {
                row = new CommitteeSitting { Id = Ids.New(clock), SeimasId = sittingId, BodyId = bodyId, FirstSeen = now };
                db.CommitteeSittings.Add(row);
            }

            var title = sitting.Title.Length > CommitteeSittingRules.TitleMaxLength ? sitting.Title[..CommitteeSittingRules.TitleMaxLength] : sitting.Title;
            // Assigning an unchanged value leaves the row unchanged: only a real change counts in the run (design 7.2).
            row.StartsAt = sitting.StartsAt;
            row.Room = CommitteeSittingRules.Room(sitting.Room, sitting.Place);
            row.Title = title;
            row.Closed = match.Closed;
            row.Remote = match.Remote;
            row.Extraordinary = match.Extraordinary;
            row.Cancelled = match.Cancelled;
            row.GoneAt = null;
        }

        foreach (var row in rows.Where(r => r.StartsAt >= now && r.GoneAt is null && !listed.ContainsKey((r.SeimasId, r.BodyId))))
        {
            row.GoneAt = now;
        }
    }

    /// <summary>Notes the term's committee sittings of the days before today that are not noted yet, to read their agendas (<see cref="ImportPastCommitteeAgendasAsync"/>).</summary>
    private async Task KeepPastSittingsAsync(
        int termId, byte[] body, Dictionary<long, Guid> bySeimasId, List<CommitteeName> names, DateTimeOffset before, CancellationToken ct)
    {
        var known = (await db.PastCommitteeSittings.AsNoTracking().Select(s => new { s.SeimasId, s.BodyId }).ToListAsync(ct)).Select(s => (s.SeimasId, s.BodyId)).ToHashSet();
        foreach (var sitting in SeimasParsers.CommitteeSittings(body).Where(s => s.TermId == termId && s.StartsAt < before))
        {
            var unit = bySeimasId.TryGetValue(sitting.UnitId, out var id) ? id : (Guid?)null;
            foreach (var committee in CommitteeSittingRules.Match(sitting.Title, unit, names) is { Cancelled: false } match ? match.Committees : [])
            {
                if (known.Add((sitting.Id, committee)))
                {
                    db.PastCommitteeSittings.Add(new PastCommitteeSitting { SeimasId = sitting.Id, BodyId = committee, StartsAt = sitting.StartsAt });
                }
            }
        }
    }

    /// <summary>
    /// The bills a sitting that is over had on its agenda (design 8.32.2): each of its committees has had them, as the main one where the agenda says so and the
    /// sitting was that committee's alone. A bill no later agenda, entry or conclusion gave a main committee gets this one.
    /// </summary>
    private async Task ApplyPastCommitteeAgenda(long sittingId, byte[] body, CancellationToken ct)
    {
        var agenda = SeimasParsers.CommitteeAgenda(body);
        if (agenda.SittingId is { } said && said != sittingId)
        {
            throw new SeimasFormatException($"The agenda is for sitting {agenda.SittingId}, not {sittingId}.");
        }

        var sittings = await db.PastCommitteeSittings.Where(s => s.SeimasId == sittingId).ToListAsync(ct);
        var listed = CommitteeAgendaRules.Bills(agenda.Items);
        var numbers = listed.Keys.ToList();
        var bills = await db.Bills.Where(b => numbers.Contains(b.Number)).ToListAsync(ct);
        var ids = bills.Select(b => b.Id).ToList();
        var had = await db.BillCommittees.Where(c => ids.Contains(c.BillId)).ToDictionaryAsync(c => (c.BillId, c.BodyId), ct);
        foreach (var sitting in sittings)
        {
            sitting.ReadAt = clock.GetUtcNow();
            sitting.FailedAt = null;
            foreach (var bill in bills)
            {
                var main = listed[bill.Number] && sittings.Count == 1;
                if (!had.TryGetValue((bill.Id, sitting.BodyId), out var row))
                {
                    row = new BillCommittee { BillId = bill.Id, BodyId = sitting.BodyId, Main = main, SittingAt = sitting.StartsAt };
                    db.BillCommittees.Add(row);
                }
                else
                {
                    row.Main |= main;
                    row.SittingAt = row.SittingAt < sitting.StartsAt ? sitting.StartsAt : row.SittingAt;
                }

                if (main)
                {
                    bill.LeadCommitteeId ??= sitting.BodyId;
                }
            }
        }
    }

    /// <summary>
    /// Design 8.32.2: a committee sitting's agenda gives each of its rows how many items it lists, the lines of the bills it
    /// considers as their main committee (<see cref="CommitteeAgendaRules.Line"/>) and its planned end (the latest item's end,
    /// when after the start). An agenda for another sitting than asked is a format error; an answer with no agenda is one with no item.
    /// </summary>
    private async Task ApplyCommitteeAgenda(long sittingId, byte[] body, CancellationToken ct)
    {
        var agenda = SeimasParsers.CommitteeAgenda(body);
        if (agenda.SittingId is { } said && said != sittingId)
        {
            throw new SeimasFormatException($"The agenda is for sitting {agenda.SittingId}, not {sittingId}.");
        }

        var lines = string.Join('\n', agenda.Items.OrderBy(i => i.Position).Select(CommitteeAgendaRules.Line).OfType<string>());
        var ends = agenda.Items.Select(i => i.Ends).Max();
        foreach (var row in await db.CommitteeSittings.Where(r => r.SeimasId == sittingId).ToListAsync(ct))
        {
            row.AgendaItems = agenda.Items.Count;
            row.AgendaLines = lines;
            row.EndsAt = ends > row.StartsAt ? ends : null;
        }
    }

    /// <summary>
    /// Design 8.32.2, "Read by the server": on every run, each committee's day from today on with a listed sitting that the
    /// agendas decide (<see cref="CommitteeAgendaRules.Day"/>) is entered as staff would enter it from the lrs.lt page, by the
    /// module's own save, which changes nothing when the day already holds those bills with those stages. Entered days show on
    /// the import log as committee days entered; a day the agendas do not decide yet stays as staff entered it.
    /// </summary>
    private async Task ApplyCommitteeDaysAsync(DateOnly today, CancellationToken ct)
    {
        var from = VilniusTime.StartOf(today);
        var to = VilniusTime.StartOf(today.AddDays(AgendaEntryRules.DaysAhead + 1));
        var rows = await db.CommitteeSittings.AsNoTracking().Where(s => s.StartsAt >= from && s.StartsAt < to).ToListAsync(ct);
        var joint = rows.GroupBy(r => r.SeimasId).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        foreach (var day in rows.GroupBy(r => (r.BodyId, Day: VilniusTime.DateOf(r.StartsAt))).OrderBy(g => g.Key.Day))
        {
            var decided = CommitteeAgendaRules.Day(day
                .Select(r => new CommitteeDaySitting(r.SeimasId, r.StartsAt, joint.Contains(r.SeimasId), r.Cancelled, r.GoneAt is not null, r.AgendaItems, r.AgendaLines))
                .ToList());
            if (decided is null)
            {
                continue;
            }

            var changes = await committees.SaveReadAsync(day.Key.BodyId, day.Key.Day, decided.SourceUrl, decided.Lines, ct);
            _run.Changes += changes;
        }
    }

    /// <summary>
    /// Design 7.2: the proposals to the bills the site knows, by the dataset's row id; each with its authors, the MPs matched
    /// by name among the term's MPs. A row the source moved to another bill or document is another proposal, so neither its
    /// description nor its support follows. A proposal the answer no longer holds is gone, not deleted, and comes back as it was;
    /// an answer with no rows changes nothing.
    /// </summary>
    private async Task ApplyProposals(int termId, byte[] body, CancellationToken ct)
    {
        var parsed = ProposalParser.Parse(body);
        if (parsed.Count == 0)
        {
            return;
        }

        var numbers = parsed.Select(p => p.BillNumber).Distinct(StringComparer.Ordinal).ToList();
        var bills = await db.Bills.AsNoTracking().Where(b => numbers.Contains(b.Number)).ToDictionaryAsync(b => b.Number, b => b.Id, ct);
        var mps = (await TermMpsAsync(termId, ct)).ByName;
        var rows = await db.BillProposals.ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToHashSet();
        var known = parsed.Where(p => bills.ContainsKey(p.BillNumber)).ToList();
        var matched = ProposalRules.Match(rows, known.Select(p => (p.Id, bills[p.BillNumber], p.Url)).ToList());
        var authors = (await db.BillProposalAuthors.ToListAsync(ct)).ToLookup(a => a.ProposalId);
        var kept = new HashSet<Guid>();
        var now = clock.GetUtcNow();
        for (var n = 0; n < known.Count; n++)
        {
            var p = known[n];
            if (matched[n] is not { } row)
            {
                // One moment for all of a reading: a bill's new proposals are one piece of news for its followers (design 8.33.9).
                row = new BillProposal { Id = ids.Contains(p.Id) ? Ids.New(clock) : p.Id, ListedAt = now };
                db.BillProposals.Add(row);
            }

            kept.Add(row.Id);
            row.SourceId = p.Id == row.Id ? null : p.Id;

            // Assigning an unchanged value leaves the row unchanged: only a real change counts in the run.
            row.BillId = bills[p.BillNumber];
            row.Revision = p.Revision;
            row.RegisteredOn = p.RegisteredOn;
            row.Url = p.Url;
            // When it was withdrawn, for its supporters' email (design 8.33.8); one withdrawn before that was kept has no moment.
            row.WithdrawnAt = !p.Withdrawn ? null : row.Withdrawn ? row.WithdrawnAt : now;
            row.Withdrawn = p.Withdrawn;
            row.Institution = p.Institution;
            row.GoneAt = null;

            var had = authors[row.Id].ToDictionary(a => a.Position);
            for (var i = 0; i < p.Authors.Count; i++)
            {
                var name = p.Authors[i];
                var personId = mps.GetValueOrDefault(ProposalRules.NameKey(name))?.Id;
                if (!had.Remove(i + 1, out var author))
                {
                    author = new BillProposalAuthor { ProposalId = row.Id, Position = i + 1 };
                    db.BillProposalAuthors.Add(author);
                }

                author.Name = name;
                author.PersonId = personId;
            }

            db.BillProposalAuthors.RemoveRange(had.Values);
        }

        foreach (var gone in rows.Where(r => r.GoneAt is null && !kept.Contains(r.Id)))
        {
            gone.GoneAt = now;
        }
    }

    /// <summary>
    /// Design 7.2: the Seimas's acts as the register lists them, by TAR's document id, whether or not a bill matches them (that
    /// is worked out when a bill is read). An act the answer no longer holds is deleted; an answer with no rows changes nothing.
    /// </summary>
    private async Task ApplyLegalActs(byte[] body, CancellationToken ct)
    {
        var parsed = LegalActParser.Parse(body);
        if (parsed.Count == 0)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var rows = await db.LegalActs.ToDictionaryAsync(a => a.Id, StringComparer.Ordinal, ct);
        foreach (var a in parsed)
        {
            if (!rows.Remove(a.Id, out var row))
            {
                row = new LegalAct { Id = a.Id };
                db.LegalActs.Add(row);
            }

            // Assigning an unchanged value leaves the row unchanged: only a real change counts in the run.
            row.Number = a.Number;
            row.Kind = a.Kind;
            row.Title = a.Title;
            row.AdoptedOn = a.AdoptedOn;
            row.PublishedOn = a.PublishedOn;
            row.PublishedReadAt = a.PublishedOn is null ? null : row.PublishedReadAt ?? now;
            row.TarCode = a.TarCode;
            row.InForceOn = a.InForceOn;
            row.InForceNote = a.InForceNote;
            row.RepealedOn = a.RepealedOn;
            row.Url = a.Url;
        }

        db.LegalActs.RemoveRange(rows.Values);
    }

    /// <summary>The term's MPs and faction memberships, read at the run's first vote result (<see cref="_termMps"/>).</summary>
    private async Task<TermMps> TermMpsAsync(int termId, CancellationToken ct)
    {
        if (_termMps is { } cached && cached.TermId == termId)
        {
            return cached;
        }

        var people = await (from p in db.People.AsNoTracking()
                            join m in db.Mandates on p.Id equals m.PersonId
                            where m.TermId == termId
                            select p).ToListAsync(ct);
        var factions = await (from m in db.Memberships.AsNoTracking()
                              join b in db.Bodies on m.BodyId equals b.Id
                              where b.TermId == termId && b.Kind == BodyKind.Faction
                              select new FactionMembership(m.PersonId, m.BodyId, m.From, m.To)).ToListAsync(ct);
        _termMps = new TermMps(
            termId,
            people.ToDictionary(p => p.SeimasPersonId),
            people.GroupBy(p => NameKey(p.FirstName, p.LastName)).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single()),
            factions);
        return _termMps;
    }

    private sealed record FactionMembership(Guid PersonId, Guid BodyId, DateOnly From, DateOnly? To);

    /// <summary>A term's MPs, by asmens_id and by unique name, and their faction memberships with dates.</summary>
    private sealed class TermMps(int termId, Dictionary<long, Person> bySeimasId, Dictionary<string, Person> byName, List<FactionMembership> factions)
    {
        private readonly Dictionary<DateOnly, Dictionary<Guid, Guid?>> _factionsByDay = [];

        public int TermId { get; } = termId;

        public Dictionary<long, Person> BySeimasId { get; } = bySeimasId;

        public Dictionary<string, Person> ByName { get; } = byName;

        /// <summary>
        /// Each person's faction body on a day, from the memberships with dates, by <see cref="FactionMembershipRule.On"/>.
        /// </summary>
        public Dictionary<Guid, Guid?> FactionsOn(DateOnly day)
        {
            if (!_factionsByDay.TryGetValue(day, out var of))
            {
                of = factions.Where(m => m.From <= day && (m.To == null || m.To >= day))
                    .GroupBy(m => m.PersonId)
                    .ToDictionary(g => g.Key, g => FactionMembershipRule.On(g.Select(m => new FactionSpan(m.BodyId, m.From, m.To)), day));
                _factionsByDay[day] = of;
            }

            return of;
        }
    }

    private static string NameKey(string first, string last) =>
        (first.Trim() + " " + last.Trim()).ToLower(System.Globalization.CultureInfo.GetCultureInfo("lt-LT"));

    // ---- Storage helpers ----------------------------------------------------------------------------------------------

    internal static byte[] Compress(byte[] body)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            gzip.Write(body);
        }

        return output.ToArray();
    }

    internal static byte[] Decompress(byte[] stored)
    {
        using var input = new MemoryStream(stored);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    private async Task<bool> TryLockAsync(CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT pg_try_advisory_lock({LockKey})";
        return (bool)(await command.ExecuteScalarAsync(ct))!;
    }

    private async Task UnlockAsync()
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT pg_advisory_unlock({LockKey})";
        await command.ExecuteScalarAsync();
    }
}
