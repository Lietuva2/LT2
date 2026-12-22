using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Agenda;
using Lt2.Api.Contracts.Digests;
using Lt2.Api.Contracts.Organisations;
using Lt2.Appeals;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Lt2.Web.Client.Agenda;
using Microsoft.Extensions.Caching.Memory;

namespace Lt2.Web.Services;

/// <summary>
/// The agenda (design 8.11.1), composed by the host from the Parliament module (planned items, recent stage results, the
/// planned bills' stage results of their own days, when the agenda was read) and the Appeals module (each bill's public numbers, both sides for every bill, design 8.12.5), with the
/// Notifications module's summary days for the bills whose threshold is reached (<see cref="RowSummaries"/>, design 8.12.2). It
/// reads nothing about the caller, so the answer is the same for everyone and cacheable.
/// </summary>
internal sealed class AgendaReads(
    IPlannedAgenda agenda, IBillCatalogue bills, IParliamentQueries parliament, IAppealsModule appeals, IOrganisations organisations, RowSummaries summaries,
    ICommitteeReads committees, TimeProvider clock)
{
    public async Task<AgendaResponse> ReadAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = VilniusTime.DateOf(now);
        var planned = await agenda.BetweenAsync(today, DateOnly.MaxValue, ct);
        // Owner, 2026-11-26: the last voting days, however long ago, not a fixed window (design 8.7, "Paskutiniai balsavimai").
        var recent = await parliament.StageResultsOfLastDaysAsync(AgendaRules.FrontDays, ct);
        // Design 8.11.1: an approved day says what the approval added and left out against the draft.
        var approved = (await agenda.ApprovedChangesAsync(today, DateOnly.MaxValue, ct)).ToDictionary(c => c.Day);
        // Owner, 2026-12-04: each day links its own agenda document.
        var documents = await agenda.DayDocumentsAsync(today, DateOnly.MaxValue, ct);
        var numbers = planned.Select(p => p.BillNumber).Concat(recent.Select(v => v.Vote.Bill!.Number))
            .Concat(approved.Values.SelectMany(c => c.Dropped)).Distinct().ToList();
        var facts = numbers.Count == 0 ? new Dictionary<string, BillFacts>() : await bills.FindManyAsync(numbers, ct);
        // Design 8.32.4: the committees' days of the coming 14 days, whose rows are read together with the agenda's.
        var committeeSittings = await committees.DaysAsync(today, today.AddDays(ParliamentReads.CommitteeDaysAhead), null, ct);
        var committeeNumbers = committeeSittings.SelectMany(d => d.Bills).Select(b => b.Number).ToList();
        // Each row's numbers and readable title (design 8.13.1), read once for every row, the committees' rows included; a bill the
        // catalogue does not know has no record, so neither.
        var states = await appeals.BillStatesAsync(numbers.Concat(committeeNumbers).Distinct().ToList(), ct);
        string? PlainOf(string number) => states.GetValueOrDefault(number)?.PlainTitle;

        // Design 8.12.2 (owner, 2026-11-21): a reached bill's row names its summary's day, read once for every row.
        var summaryOf = await summaries.OfAsync(states.Values.Select(s => (s.RecordId, s.Status, s.Threshold.Reached)), ct);
        AgendaRecordResponse? Record(BillRecordState? state) => RecordOf(state, summaryOf);

        var plannedNumbers = planned.Select(p => p.BillNumber).Distinct().ToList();

        // Design 8.32.4: each planned bill's next committee day.
        var committeeNext = await committees.NextDaysAsync(plannedNumbers, today, ct);
        var shown = await organisations.ShownOnBillsAsync(plannedNumbers.Concat(committeeNumbers).Distinct().ToList(), ct);
        var committeeDays = CommitteeRows.Map(committeeSittings, states, summaryOf, shown);
        var read = await parliament.AgendaReadAsync(ct);
        // Design 8.7, 8.11.1 (owner, 2026-12-01): a planned row shows the Seimas's stage result on the bill on that day, read once
        // for every row (none to read without a planned item).
        var seimas = planned.Count == 0
            ? new Dictionary<(string, DateOnly), DayStageResult>()
            : (await parliament.StageResultsOnDaysAsync(plannedNumbers, planned.Min(p => p.Date), planned.Max(p => p.Date), ct))
                .ToDictionary(r => (r.BillNumber, r.Day));

        // Design 8.11.1 (owner, 2026-11-18): within a day, by activity (the Appeals module's sum, followers included, design
        // 8.12.5); equal activity (owner, 2026-12-01): voted by the Seimas that day first, then the place in the day's agenda,
        // then stage, then number; bills the open data does not know yet last (AgendaRules). The days earliest first; the
        // votes' days newest first.
        int ActivityOf(string number) => states.GetValueOrDefault(number)?.Activity ?? 0;
        var days = planned
            .GroupBy(p => p.Date)
            .OrderBy(g => g.Key)
            .Select(g => new AgendaDayResponse(
                g.Key,
                AgendaRules.WithinDay(
                        g.Select(p =>
                        {
                            var state = states.GetValueOrDefault(p.BillNumber);
                            // Owner, 2026-12-01: once the Seimas voted on the bill that day, the row's stage is the one it voted on.
                            var result = seimas.GetValueOrDefault((p.BillNumber, p.Date));
                            return new AgendaItemResponse(
                                p.BillNumber, facts.GetValueOrDefault(p.BillNumber)?.Title, result?.Stage ?? p.Stage, p.SetByModerator, p.SourceUrl, Record(state),
                                Organisations(state, shown.GetValueOrDefault(p.BillNumber)), PlainOf(p.BillNumber))
                            {
                                Place = p.Position,
                                Seimas = result is null
                                    ? null
                                    : new AgendaSeimasResponse(result.VoteId, result.IsConsensus, result.HasResult, result.Totals.ToResponse()),
                                Committee = CommitteeMapping.Map(committeeNext.GetValueOrDefault(p.BillNumber)),
                                BroadInterest = state?.BroadInterest == true,
                            };
                        }),
                        i => i.Title is not null, i => ActivityOf(i.Number), i => i.Seimas is not null,
                        i => i.Place, i => i.Stage, i => i.Number)
                    .ToList(),
                approved.TryGetValue(g.Key, out var change) ? Changes(change) : null)
            {
                // A day nobody entered links the agenda page the watcher read it from (its rows link each bill's own text).
                SourceUrl = documents.GetValueOrDefault(g.Key)
                    ?? (g.Any(p => !p.Entered && !p.Approved && !p.SetByModerator) ? read.WatcherUrl : null),
            })
            .ToList();
        var votes = recent
            .Select(v => new AgendaVoteResponse(
                v.Vote.Id, v.Vote.Bill!.Number, v.Vote.Bill.Title, v.Vote.Stage, v.Vote.HeldAt, v.Vote.IsConsensus, v.Totals.ToResponse(), v.OfficialNote,
                Record(states.GetValueOrDefault(v.Vote.Bill.Number)), PlainOf(v.Vote.Bill.Number))
            {
                BroadInterest = states.GetValueOrDefault(v.Vote.Bill.Number)?.BroadInterest == true,
            })
            .GroupBy(v => VilniusTime.DateOf(v.HeldAt))
            .OrderByDescending(g => g.Key)
            .SelectMany(g => AgendaRules.WithinDay(g, _ => true, v => ActivityOf(v.Number), _ => true, _ => null, v => v.Stage, v => v.Number))
            .ToList();
        return new AgendaResponse(days, votes, read.ReadAt, read.SourceUrl) { CommitteeDays = committeeDays };

        AgendaDayChangesResponse Changes(ApprovedDayChanges c)
        {
            AgendaBillResponse Bill(string number) => new(number, facts.GetValueOrDefault(number)?.Title, PlainOf(number));
            return new AgendaDayChangesResponse(c.Added.Select(Bill).ToList(), c.Dropped.Select(Bill).ToList());
        }
    }

    /// <summary>
    /// The organisations with a public statement on a bill, ordered as on its page (design 8.7); none while its record is
    /// hidden (its page then shows none) or when the bill is not in the catalogue.
    /// </summary>
    internal static List<AgendaOrganisationResponse> Organisations(BillRecordState? state, IReadOnlyList<BillOrganisation>? shown) =>
        state is null || state.Status == BillRecordStatuses.Rejected ? [] : OrganisationsOf(shown);

    /// <summary>
    /// The organisations as the rows of the agenda and of <c>/projektai</c> carry them (<see cref="BillListReads"/>): the same
    /// mapping of what <see cref="IOrganisations.ShownOnBillsAsync"/> says, none when it says nothing of the bill.
    /// </summary>
    public static List<AgendaOrganisationResponse> OrganisationsOf(IReadOnlyList<BillOrganisation>? shown) =>
        shown is null
            ? []
            : shown.Select(o => new AgendaOrganisationResponse(o.Slug, o.Name, new OrganisationLabelResponse(o.Label.ConfirmedBy, o.Label.Domain), o.Stance)).ToList();

    /// <summary>A row's numbers (<see cref="Numbers"/>) with its summary's day when its threshold is reached (design 8.12.2).</summary>
    internal static AgendaRecordResponse? RecordOf(BillRecordState? state, IReadOnlyDictionary<Guid, RecordSummaryResponse> summaryOf)
    {
        var numbers = Numbers(state);
        return numbers is { Id: { } id } && summaryOf.TryGetValue(id, out var summary) ? numbers with { Summary = summary } : numbers;
    }

    /// <summary>A bill the catalogue knows has numbers (zeros while nobody took part); one it does not know has none.</summary>
    private static AgendaRecordResponse? Numbers(BillRecordState? state) =>
        state is null ? null : new AgendaRecordResponse(state.RecordId, state.Status, AppealMapping.Map(state.Counts), AppealMapping.Map(state.Threshold));
}

/// <summary>
/// The front page's agenda (design 8.7, "Cached"): the same public answer for everyone, kept in memory for
/// <see cref="Lifetime"/>, so the most visited page costs the database one read a minute. A side taken, changed or
/// withdrawn marks the copy out of date (<see cref="FrontPageFreshness"/>), and the next request reads the agenda again,
/// but never within <see cref="FrontPageFreshness.MinimumAge"/> of the copy being made. It is built only by
/// <see cref="AgendaReads"/>, which takes no caller, and holds only <see cref="AgendaResponse"/>, which has no field about
/// anyone; nothing of a member's own can enter it. The agenda page reads the same copy (owner, 2026-11-18: with a real
/// week it is as long a read as the front page's); the bill's page and <c>GET /api/v1/agenda</c> read afresh (a visitor's copy of any
/// page is kept seconds only, <see cref="VisitorCache"/>).
/// </summary>
internal sealed class FrontPageAgenda(AgendaReads reads, IMemoryCache cache, FrontPageFreshness freshness, IHttpContextAccessor accessor)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>The cache entry's key; a test removes it to read afresh without waiting.</summary>
    public const string CacheKey = "front-page:agenda";

    public async Task<AgendaResponse> ReadAsync(CancellationToken ct)
    {
        if (freshness.TakeRebuild())
        {
            cache.Remove(CacheKey);
        }

        var agenda = (await cache.GetOrCreateAsync(CacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            freshness.Built();
            return reads.ReadAsync(ct);
        }))!;

        // A copy already out of date (a side came after it, and it is under two seconds old) is shown, but the visitors' copy of
        // the page made from it is not kept (design 9.5), so a side shows on a visitor's page within the copy's seconds.
        if (freshness.IsStale)
        {
            VisitorCache.DoNotKeep(accessor.HttpContext);
        }

        return agenda;
    }
}

/// <summary>
/// Whether the front page's copy of the agenda is out of date (design 8.7, "Cached"; owner, 2026-11-15): one per
/// application. The host marks it after a side is taken, changed or withdrawn (<see cref="TakingSides"/>); other changes
/// wait for the minute. A stale copy is rebuilt by the first request once it is at least <see cref="MinimumAge"/> old;
/// a younger one is served and stays stale, so however many sides are taken the page reads the agenda at most once every
/// two seconds. No timers: a timestamp and a flag, read and written atomically.
/// </summary>
internal sealed class FrontPageFreshness(TimeProvider clock)
{
    /// <summary>A copy is never replaced sooner than this after it was made.</summary>
    public static readonly TimeSpan MinimumAge = TimeSpan.FromSeconds(2);

    private long _builtAt;
    private int _stale;

    /// <summary>A side was taken, changed or withdrawn: the copy no longer shows the counts.</summary>
    public void MarkStale() => Volatile.Write(ref _stale, 1);

    /// <summary>Whether the copy is marked out of date (read by tests; the page asks <see cref="TakeRebuild"/>).</summary>
    public bool IsStale => Volatile.Read(ref _stale) == 1;

    /// <summary>
    /// True when the copy is stale and old enough to be replaced; the flag is then cleared by this one caller, who
    /// rebuilds. A side marked meanwhile sets it again for the next copy.
    /// </summary>
    public bool TakeRebuild()
    {
        if (Volatile.Read(ref _stale) == 0 || clock.GetUtcNow().UtcTicks - Interlocked.Read(ref _builtAt) < MinimumAge.Ticks)
        {
            return false;
        }

        return Interlocked.CompareExchange(ref _stale, 0, 1) == 1;
    }

    /// <summary>A new copy is being made now, from the database as it is: it is not stale (a side marked after this sets it again).</summary>
    public void Built()
    {
        Volatile.Write(ref _stale, 0);
        Interlocked.Exchange(ref _builtAt, clock.GetUtcNow().UtcTicks);
    }
}

/// <summary>
/// Server-side <see cref="IAgendaApi"/> for the server-rendered agenda page: the front page's copy, kept a minute
/// (<see cref="FrontPageAgenda"/>).
/// </summary>
internal sealed class ServerAgendaApi(FrontPageAgenda agenda) : IAgendaApi
{
    public async Task<ApiResult<AgendaResponse>> GetAgendaAsync(CancellationToken cancellationToken = default) =>
        ApiResult<AgendaResponse>.Ok(await agenda.ReadAsync(cancellationToken));
}
