using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Push;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// What the follow kinds share: the events of one kind a pass takes (design 8.24), and the marks they get. Under "Iš karto"
/// an event is taken while its <see cref="BillEvent.Outcome"/> is waiting; a daily or weekly email takes, once, what was first
/// seen before its cut and that no email of its kind held; an event recorded and never to be sent (<c>skipped</c>) is in no email.
/// </summary>
internal static class FollowEvents
{
    public static async Task<List<BillEvent>> PendingAsync(NoticePass pass, string kind, CancellationToken ct)
    {
        var db = pass.Db;
        var query = db.BillEvents.Where(e => e.Kind == kind);
        query = pass.Which switch
        {
            Pass.Immediate => query.Where(e => e.Outcome == BillEventOutcomes.Waiting),
            Pass.Early => query.Where(e => e.EarlyAt == null && e.Outcome != BillEventOutcomes.Skipped),
            Pass.Daily => query.Where(e => e.DailyAt == null && e.Outcome != BillEventOutcomes.Skipped && e.FirstSeen < pass.Cut),
            Pass.Weekly => query.Where(e => e.WeeklyAt == null && e.Outcome != BillEventOutcomes.Skipped && e.FirstSeen < pass.Cut),
            Pass.Phone => query.Where(e => e.PushedAt == null && e.Outcome != BillEventOutcomes.Skipped && e.FirstSeen > pass.Now - PushRules.Freshness),
            _ => query.Where(_ => false),
        };
        return await query.OrderBy(e => e.FirstSeen).ToListAsync(ct);
    }

    /// <summary>The event was taken by this pass, whoever it went to (design 8.24: "once per event per person").</summary>
    public static void Taken(BillEvent e, NoticePass pass)
    {
        switch (pass.Which)
        {
            case Pass.Immediate:
                e.Outcome = BillEventOutcomes.Sent;
                e.SentAt = pass.Now;
                break;
            case Pass.Early:
                e.EarlyAt = pass.Now;
                break;
            case Pass.Daily:
                e.DailyAt = pass.Now;
                break;
            case Pass.Weekly:
                e.WeeklyAt = pass.Now;
                break;
            case Pass.Phone:
                e.PushedAt = pass.Now;
                break;
        }
    }

    /// <summary>
    /// The event can no longer be told (no longer public, or out of the look-back): under "Iš karto" it is never sent; a gathered
    /// email leaves it out.
    /// </summary>
    public static void Dropped(BillEvent e, NoticePass pass)
    {
        if (pass.Which == Pass.Immediate)
        {
            e.Outcome = BillEventOutcomes.Skipped;
        }
        else
        {
            Taken(e, pass);
        }
    }

    public static BillEvent Record(NotificationsDb db, string number, string kind, string key, DateTimeOffset now, bool sendable)
    {
        var e = new BillEvent
        {
            BillNumber = number,
            Kind = kind,
            Key = key,
            FirstSeen = now,
            Outcome = sendable ? BillEventOutcomes.Waiting : BillEventOutcomes.Skipped,
        };
        db.BillEvents.Add(e);
        return e;
    }

    /// <summary>
    /// Records, in their order, the events found that are not recorded yet, once each, and saves them; returns how many were
    /// recorded. An event is known by its bill and key, or by its key alone where the key is an id of its own
    /// (<paramref name="byKeyAlone"/>: statements, members' texts).
    /// </summary>
    public static async Task<int> RecordNewAsync(
        NotificationsDb db, string kind, IReadOnlyList<(string Number, string Key, bool Sendable)> found, DateTimeOffset now, CancellationToken ct, bool byKeyAlone = false)
    {
        var keys = found.Select(f => f.Key).Distinct().ToList();
        var numbers = found.Select(f => f.Number).Distinct().ToList();
        var stored = db.BillEvents.AsNoTracking().Where(e => e.Kind == kind && keys.Contains(e.Key));
        var known = byKeyAlone
            ? (await stored.Select(e => e.Key).ToListAsync(ct)).Select(k => ("", k)).ToHashSet()
            : (await stored.Where(e => numbers.Contains(e.BillNumber)).Select(e => new { e.BillNumber, e.Key }).ToListAsync(ct)).Select(e => (e.BillNumber, e.Key)).ToHashSet();
        var recorded = 0;
        foreach (var (number, key, sendable) in found)
        {
            if (known.Add((byKeyAlone ? "" : number, key)))
            {
                Record(db, number, kind, key, now, sendable);
                recorded++;
            }
        }

        await db.SaveChangesAsync(ct);
        return recorded;
    }

    /// <summary>Every key followed under a follow kind (bills, organisations, members), read once per run.</summary>
    public static Task<List<string>> FollowedAsync(NoticeRun run, NotificationsDb db, string followKind, CancellationToken ct) =>
        run.OnceAsync("followed:" + followKind, () => db.Follows.AsNoTracking().Where(f => f.Kind == followKind).Select(f => f.Key).Distinct().ToListAsync(ct));

    /// <summary>The follows of the given keys, by key, read once per run; their people are made known to the pass.</summary>
    public static async Task<ILookup<string, Follow>> FollowersAsync(NoticePass pass, string kind, IReadOnlyCollection<string> keys, CancellationToken ct)
    {
        var byKey = await pass.Run.ManyAsync<string, List<Follow>>("followers:" + kind, keys, async missing =>
            (await pass.Db.Follows.AsNoTracking().Where(f => f.Kind == kind && missing.Contains(f.Key)).ToListAsync(ct))
                .GroupBy(f => f.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal));
        var follows = byKey.Values.SelectMany(f => f).ToList();
        await pass.KnowAsync(follows.Select(f => f.UserId), ct);
        return follows.ToLookup(f => f.Key, StringComparer.Ordinal);
    }

    public static string BillPath(string number) => "/seimas/" + Uri.EscapeDataString(number);
}

/// <summary>
/// What every follow kind does alike (design 8.24): a pass takes the kind's pending events (none in the early pass unless the
/// kind has dates that cannot wait, none for the phone unless the kind is told there, design 8.34), and names bills as members' emails do, from one read of the run.
/// </summary>
internal abstract class FollowNoticeKind(IBillCatalogue bills, IReadableTitles titles) : IMemberNoticeKind
{
    /// <summary>The bill catalogue, for a kind that reads more of it than bills' names.</summary>
    protected IBillCatalogue Bills { get; } = bills;

    /// <summary>The kind's <see cref="BillEventKinds"/> code.</summary>
    protected abstract string Kind { get; }

    /// <summary>Whether the kind has anything for the early pass ("planned" dates that cannot wait).</summary>
    protected virtual bool TakesEarly => false;

    /// <summary>The kind's choices on the follows screen; one with a phone's is told there as well (design 8.34), and its email's payload has words in <c>PushNotes</c>.</summary>
    protected abstract NoticeSwitch Switch { get; }

    public abstract Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken);

    public async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pass);
        if ((pass.Which == Pass.Early && !TakesEarly) || (pass.Which == Pass.Phone && Switch.Phone is null))
        {
            return [];
        }

        var events = await FollowEvents.PendingAsync(pass, Kind, cancellationToken);
        return events.Count == 0 ? [] : await TakeAsync(pass, events, cancellationToken);
    }

    /// <summary>What the kind has for the pass from its pending events (never empty), marking each it took.</summary>
    protected abstract Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken);

    /// <summary>The bills as members' emails name them (<see cref="EmailBillTitles"/>), read once per run.</summary>
    protected Task<IReadOnlyDictionary<string, BillFacts>> BillsAsync(NoticePass pass, IEnumerable<string> numbers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pass);
        return pass.Run.ManyAsync<string, BillFacts>("bills", numbers.Distinct().ToList(), missing => Bills.FindManyAsync(titles, missing, cancellationToken));
    }

    /// <summary>The bills' stage-result votes of the look-back, oldest first, read once per run.</summary>
    protected Task<IReadOnlyDictionary<string, List<StageVoteFacts>>> StageVotesAsync(NoticePass pass, IReadOnlyCollection<string> numbers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pass);
        return pass.Run.ManyAsync<string, List<StageVoteFacts>>("stage-votes", numbers, async missing =>
            (await Bills.StageResultsAsync(missing, pass.Now - FollowRules.EventLookBack, cancellationToken))
                .GroupBy(v => v.BillNumber, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>A bill as the email names it; one the catalogue no longer has is named by its number.</summary>
    protected static BillFacts Bill(IReadOnlyDictionary<string, BillFacts> facts, string number) =>
        facts.GetValueOrDefault(number) ?? new BillFacts(number, number);
}
