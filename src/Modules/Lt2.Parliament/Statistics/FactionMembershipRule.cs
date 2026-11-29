namespace Lt2.Parliament.Statistics;

/// <summary>One faction membership of a person, with its dates (design 5.1 <c>membership</c>).</summary>
internal readonly record struct FactionSpan(Guid BodyId, DateOnly From, DateOnly? To);

/// <summary>
/// An MP's faction on a day, from the faction memberships with their dates (design 5.1, 7.3): the one used for a vote's
/// ballots, the profiles and lists, and the summaries. A membership counts on a day when it has begun by then and not
/// ended before it. On the day of a change both the old and the new membership cover the day: the one that began last
/// counts, and between two that began the same day, the lower body ID, so every caller names the same faction.
/// </summary>
internal static class FactionMembershipRule
{
    /// <summary>The faction body on <paramref name="day"/>; null when no membership covers the day (the mixed group included).</summary>
    public static Guid? On(IEnumerable<FactionSpan> memberships, DateOnly day) =>
        Latest(memberships.Where(m => m.From <= day && (m.To is null || m.To >= day)));

    /// <summary>
    /// The faction a profile names on <paramref name="today"/>: a sitting MP's is today's, or none; a former MP's, the
    /// last one that had begun by then.
    /// </summary>
    public static Guid? Current(IEnumerable<FactionSpan> memberships, bool sitting, DateOnly today) =>
        sitting ? On(memberships, today) : Latest(memberships.Where(m => m.From <= today));

    private static Guid? Latest(IEnumerable<FactionSpan> memberships) =>
        memberships.OrderByDescending(m => m.From).ThenBy(m => m.BodyId).Select(m => (Guid?)m.BodyId).FirstOrDefault();
}
