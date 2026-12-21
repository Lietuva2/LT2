using Lt2.SharedKernel;

namespace Lt2.Parliament.Import;

/// <summary>A sitting's number and times, for <see cref="ImportSchedule.UpcomingSittings"/>.</summary>
internal sealed record SittingTimes(long Id, string? Number, DateTimeOffset? StartsAt, DateTimeOffset? PlannedStartsAt);

/// <summary>Design 7.2: when the recurring import should run (the worker asks every 15 minutes), when a missing vote result is asked for again, and when the TAIS projects are.</summary>
internal static class ImportSchedule
{
    /// <summary>A little slack, so a run that started a minute late does not skip a whole period.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Due when no run ever succeeded; on a sitting day every 15 minutes; otherwise hourly. A failed run does not
    /// reset the clock: the next period retries. A sitting day is a day with a sitting that started or is dated for it by its
    /// agenda (<see cref="SittingDay"/>), so on the day the import runs every 15 minutes from midnight and sees the start soon.
    /// </summary>
    public static bool IsDue(DateTimeOffset now, DateTimeOffset? lastSuccessfulStart, DateTimeOffset? lastStart, bool sittingToday)
    {
        if (lastSuccessfulStart is null)
        {
            return lastStart is null || now - lastStart.Value >= TimeSpan.FromMinutes(15) - Slack;
        }

        var period = sittingToday ? TimeSpan.FromMinutes(15) : TimeSpan.FromHours(1);
        return now - (lastStart ?? lastSuccessfulStart.Value) >= period - Slack;
    }

    /// <summary>
    /// The day a sitting is on (design 7.2): the day it started, or, while it has not started, the day its agenda plans it for;
    /// none while neither is known.
    /// </summary>
    public static DateOnly? SittingDay(DateTimeOffset? startsAt, DateTimeOffset? plannedStartsAt) =>
        (startsAt ?? plannedStartsAt) is { } at ? VilniusTime.DateOf(at) : null;

    /// <summary>
    /// The sittings that have not started whose agenda the run reads (design 7.2): of the open sessions' sittings, those not
    /// started, numbered after the last that started, and not planned for a day before <paramref name="today"/>, the first
    /// <paramref name="count"/> by number (a sitting without a number last). The open data lists the whole session ahead,
    /// most with an empty agenda; the next few are the ones whose proposed agenda is published and that can start soon.
    /// A sitting the Seimas did not hold falls out once a later one starts, or once the day its agenda planned has passed.
    /// </summary>
    public static IReadOnlyList<long> UpcomingSittings(IEnumerable<SittingTimes> sittings, DateOnly today, int count)
    {
        ArgumentNullException.ThrowIfNull(sittings);
        var all = sittings.ToList();
        var lastStarted = all.Where(s => s.StartsAt is not null).Select(s => NumberOf(s.Number)).Max();
        return all
            .Where(s => s.StartsAt is null)
            .Where(s => lastStarted is null || NumberOf(s.Number) is not { } n || n > lastStarted)
            .Where(s => SittingDay(null, s.PlannedStartsAt) is not { } day || day >= today)
            .OrderBy(s => NumberOf(s.Number) ?? int.MaxValue)
            .ThenBy(s => s.Id)
            .Take(Math.Max(count, 0))
            .Select(s => s.Id)
            .ToList();
    }

    private static int? NumberOf(string? number) =>
        int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>
    /// Whether the per-MP result of a recorded vote is asked for again. A stored result only while the vote is under
    /// <paramref name="resultRefetchDays"/> old (the sitting day and the next, when lrs.lt may still correct it); a missing
    /// one on every run while the vote is under <paramref name="refetchDays"/> old, then on
    /// <see cref="IsMissingResultDue"/>'s back-off, however old the vote: it may come late.
    /// </summary>
    public static bool IsResultDue(DateTimeOffset now, DateTimeOffset heldAt, bool hasResult, DateTimeOffset lastFetchedAt, int refetchDays, int resultRefetchDays) =>
        hasResult
            ? now - heldAt < TimeSpan.FromDays(resultRefetchDays)
            : now - heldAt < TimeSpan.FromDays(refetchDays) || IsMissingResultDue(now, heldAt, lastFetchedAt);

    /// <summary>
    /// The per-MP result of a recorded vote that open data did not have yet, asked for again after the refetch window:
    /// daily while the vote is less than 60 days old, weekly after that.
    /// </summary>
    public static bool IsMissingResultDue(DateTimeOffset now, DateTimeOffset heldAt, DateTimeOffset lastFetchedAt)
    {
        var interval = now - heldAt < TimeSpan.FromDays(60) ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7);
        return now - lastFetchedAt >= interval - Slack;
    }

    /// <summary>
    /// The day's TAIS projects (<c>p2b.tais_docs</c>, design 7.2) are asked for at most once an hour: due when the last
    /// answer is an hour old, less the slack, so the hourly run on a day without sittings does not skip every other hour.
    /// </summary>
    public static bool IsProjectsDue(DateTimeOffset now, DateTimeOffset lastFetchedAt) => now - lastFetchedAt >= TimeSpan.FromHours(1) - Slack;

    /// <summary>The committee sittings and their agendas (design 8.32.1, 8.32.2): at most hourly, like the TAIS projects.</summary>
    public static bool IsCommitteesDue(DateTimeOffset now, DateTimeOffset lastFetchedAt) => IsProjectsDue(now, lastFetchedAt);

    /// <summary>
    /// The proposals to bills from data.gov.lt (design 7.2): at most every six hours, less the slack; the portal publishes
    /// them once a day.
    /// </summary>
    public static bool IsProposalsDue(DateTimeOffset now, DateTimeOffset lastFetchedAt) => now - lastFetchedAt >= TimeSpan.FromHours(6) - Slack;

    /// <summary>The Seimas's acts in the Register of Legal Acts (design 7.2): at most every six hours, like the proposals.</summary>
    public static bool IsLegalActsDue(DateTimeOffset now, DateTimeOffset lastFetchedAt) => IsProposalsDue(now, lastFetchedAt);

    /// <summary>Whether a request of <paramref name="part"/> is fetched whatever its freshness: its part is forced (owner 2026-11-18).</summary>
    public static bool IsForced(ImportParts force, ImportParts part) => (force & part) != 0;

    /// <summary>The forced parts in the walk's order, for the run's record and the log: "members, sittings, votes", or "none".</summary>
    public static string Describe(ImportParts force)
    {
        var names = new List<string>(3);
        if (IsForced(force, ImportParts.Members))
        {
            names.Add("members");
        }

        if (IsForced(force, ImportParts.Sittings))
        {
            names.Add("sittings");
        }

        if (IsForced(force, ImportParts.Votes))
        {
            names.Add("votes");
        }

        return names.Count == 0 ? "none" : string.Join(", ", names);
    }

    /// <summary>
    /// The run's <c>import_run.source</c>: the address imported from, followed by the forced parts when an administrator forced
    /// any ("https://apps.lrs.lt/sip/ forced: members, votes"); the scheduled run's is the address alone.
    /// </summary>
    public static string RunSource(string address, ImportParts force) =>
        force == ImportParts.None ? address : $"{address} forced: {Describe(force)}";
}
