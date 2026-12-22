using Lt2.SharedKernel;

namespace Lt2.Appeals.Domain;

/// <summary>
/// Design 8.13.3 (owner, 2026-12-16): when a bill's description is due a check against the Seimas's newer text, as a pure
/// function. A description of any source is due when it was last made or checked (the later of the two) before the bill's
/// latest consideration-stage result, or before the site could show its adopted act: the start (Vilnius) of the day the act
/// was published in the Teisės aktų registras, or the later moment the site first read it, since the register lists it some
/// days after. The later point decides what the check is for; one check after it answers both. The list "Tikrintini aprašymai"
/// holds the due ones and, after them, the AI texts nobody has read (<see cref="IsUnread"/>; owner, 2026-12-22).
/// </summary>
internal static class DescriptionCheckRules
{
    /// <summary>
    /// A due check: what it is for (<see cref="DescriptionCheckpoints"/>) and the day the list shows and orders by, the
    /// result's time or the start of the act's publication day.
    /// </summary>
    internal sealed record Due(string Checkpoint, DateTimeOffset Since);

    /// <summary>
    /// The check <paramref name="description"/> is due, or null: none without a description, nor on a hidden record, nor when
    /// it was made or checked after the latest point.
    /// </summary>
    public static Due? Of(
        string recordStatus, string description, DateTimeOffset? describedAt, DateTimeOffset? checkedAt, DateTimeOffset? consideredAt, DateOnly? actPublishedOn,
        DateTimeOffset? actReadAt)
    {
        if (description.Length == 0 || !RecordRules.IsShown(recordStatus))
        {
            return null;
        }

        // Each point with the moment a look at the description has to be after to answer it.
        var points = new List<(Due Due, DateTimeOffset After)>(2);
        if (consideredAt is { } considered)
        {
            points.Add((new Due(DescriptionCheckpoints.Consideration, considered), considered));
        }

        if (actPublishedOn is { } published)
        {
            var start = VilniusTime.StartOf(published);
            points.Add((new Due(DescriptionCheckpoints.Act, start), actReadAt is { } read && read > start ? read : start));
        }

        if (points.Count == 0)
        {
            return null;
        }

        var latest = points.MaxBy(p => p.After);
        var looked = Later(describedAt, checkedAt);
        return looked is { } at && at >= latest.After ? null : latest.Due;
    }

    /// <summary>Whether the description is an AI text no person has read (<c>ai</c>), on a record that is not hidden, open or closed alike.</summary>
    public static bool IsUnread(string recordStatus, string description, string? source) =>
        description.Length > 0 && source == DescriptionSources.Ai && RecordRules.IsShown(recordStatus);

    /// <summary>When the description was last looked at: the later of its day and its last check.</summary>
    public static DateTimeOffset? Later(DateTimeOffset? describedAt, DateTimeOffset? checkedAt) =>
        describedAt is null ? checkedAt : checkedAt is null ? describedAt : (describedAt > checkedAt ? describedAt : checkedAt);

    /// <summary>The due bills in the list's order: the longest waiting first (the earlier point), then the number.</summary>
    public static IReadOnlyList<T> Order<T>(IEnumerable<T> items, Func<T, DateTimeOffset> since, Func<T, string> number) =>
        items.OrderBy(since).ThenBy(number, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Why the description of a record cannot be marked checked now, or null: it needs a description, and a record that is
    /// not hidden (open or closed alike); the statement saying which text was compared is required.
    /// </summary>
    public static string? CheckMark(string recordStatus, string description, string? statement)
    {
        if (string.IsNullOrWhiteSpace(statement))
        {
            return "statement.required";
        }

        return description.Length == 0 || !RecordRules.IsShown(recordStatus) ? "moderation.wrong-state" : null;
    }
}
