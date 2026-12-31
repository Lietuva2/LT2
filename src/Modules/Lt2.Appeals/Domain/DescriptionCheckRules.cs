using Lt2.SharedKernel;

namespace Lt2.Appeals.Domain;

/// <summary>
/// Design 8.13.3 (owner, 2026-12-16): when a bill's description is due a check against the Seimas's newer text, as a pure
/// function. A description of any source is due when it was last made or checked (the later of the two) before the bill's
/// latest consideration-stage result, before the site was given a newer version of the bill, or before it could show its adopted act: the start (Vilnius) of the day the act
/// was published in the Teisės aktų registras, or the later moment the site first read it, since the register lists it some
/// days after. The later point decides what the check is for; one check after it answers the earlier ones. Once the act is there it is
/// the text adopted, and the bill's versions no longer count. The list "Tikrintini aprašymai"
/// holds the due ones and, after them, the AI texts nobody has read (<see cref="IsUnread"/>; owner, 2026-12-22).
/// </summary>
internal static class DescriptionCheckRules
{
    /// <summary>
    /// A due check: what it is for (<see cref="DescriptionCheckpoints"/>) and the day the list shows and orders by, the
    /// result's time or the start of the act's publication day; <c>After</c> is the moment a look at the description has to be
    /// after to answer it, later than <c>Since</c> when the site read the act some days after its publication.
    /// </summary>
    internal sealed record Due(string Checkpoint, DateTimeOffset Since, DateTimeOffset After);

    /// <summary>
    /// The bill's version a description was made from and the current one: the description's address with when it was given it
    /// (null when it is no bill's text, such as the explanatory note's), the bill's current address, and when that took the place
    /// of an earlier one (null when not known, or while the first stands).
    /// </summary>
    internal sealed record Versions(string? MadeFrom, DateTimeOffset? AddressedAt, string Current, DateTimeOffset? ChangedAt);

    /// <summary>
    /// The check <paramref name="description"/> is due, or null: none without a description, nor on a hidden record, nor when
    /// it was made or checked after the latest point.
    /// </summary>
    public static Due? Of(
        string recordStatus, string description, DateTimeOffset? describedAt, DateTimeOffset? checkedAt, DateTimeOffset? consideredAt, DateOnly? actPublishedOn,
        DateTimeOffset? actReadAt, Versions? versions = null)
    {
        if (description.Length == 0 || !RecordRules.IsShown(recordStatus))
        {
            return null;
        }

        var points = Points(consideredAt, actPublishedOn, actReadAt, versions);
        if (points.Exists(p => p.Checkpoint == DescriptionCheckpoints.Act))
        {
            points.RemoveAll(p => p.Checkpoint == DescriptionCheckpoints.Version);
        }

        if (points.Count == 0)
        {
            return null;
        }

        var latest = points.MaxBy(p => p.After)!;
        var looked = Later(describedAt, checkedAt);
        return looked is { } at && at >= latest.After ? null : latest;
    }

    /// <summary>
    /// Whether a description was compared with a newer text since it was given the address of the text it was made from (design 8.13):
    /// Svarstymas passed, a newer version of the bill or the act reached the site, after that, and it was made anew or checked later still.
    /// </summary>
    public static bool ComparedSince(
        DateTimeOffset addressedAt, DateTimeOffset? describedAt, DateTimeOffset? checkedAt, DateTimeOffset? consideredAt, DateOnly? actPublishedOn, DateTimeOffset? actReadAt,
        Versions? versions = null) =>
        Later(describedAt, checkedAt) is { } looked && Points(consideredAt, actPublishedOn, actReadAt, versions).Exists(p => p.After > addressedAt && p.After <= looked);

    /// <summary>The points a bill has passed after which its description is compared with a newer text.</summary>
    private static List<Due> Points(DateTimeOffset? consideredAt, DateOnly? actPublishedOn, DateTimeOffset? actReadAt, Versions? versions)
    {
        var points = new List<Due>(3);
        if (consideredAt is { } considered)
        {
            points.Add(new Due(DescriptionCheckpoints.Consideration, considered, considered));
        }

        if (actPublishedOn is { } published)
        {
            var start = VilniusTime.StartOf(published);
            points.Add(new Due(DescriptionCheckpoints.Act, start, actReadAt is { } read && read > start ? read : start));
        }

        if (versions is not null && NewerVersion(versions) is { } newer)
        {
            points.Add(newer);
        }

        return points;
    }

    /// <summary>
    /// When a description was given the document it is made from, by the changes of its address: the last one that named another
    /// document. The same document's address written another way (a slash, a query) gives it nothing new.
    /// </summary>
    public static DateTimeOffset? AddressedAt(IEnumerable<(string? From, string? To, DateTimeOffset At)> changes) =>
        changes.Where(c => !BillTextAddresses.Same(c.From, c.To)).Max(c => (DateTimeOffset?)c.At);

    /// <summary>
    /// The bill has a newer version than the description was made from: since the site was given it, or, for a description made from an
    /// earlier version when the newer one was there already, since the description was given its address (any later look answers it).
    /// </summary>
    private static Due? NewerVersion(Versions v)
    {
        if (BillTextAddresses.Same(v.MadeFrom, v.Current))
        {
            return null;
        }

        if (v.AddressedAt is { } addressed && !(v.ChangedAt > addressed))
        {
            return new Due(DescriptionCheckpoints.Version, addressed, addressed.AddMilliseconds(1));
        }

        return v.ChangedAt is { } changed ? new Due(DescriptionCheckpoints.Version, changed, changed) : null;
    }

    /// <summary>The longest official text sent whole to the provider for a check; a longer one is left to a moderator, never cut.</summary>
    public const int TextMaxLength = 100_000;

    /// <summary>A bill whose text could not be read, or on which the provider failed, is tried again after this.</summary>
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromDays(1);

    /// <summary>
    /// Whether the check job may take a due bill now: it was never tried, or last before this point (a law published after
    /// Svarstymas), or its last try may be repeated by now.
    /// </summary>
    public static bool MayTry(Due due, DateTimeOffset? triedAt, DateTimeOffset? retryAfter, DateTimeOffset now) =>
        triedAt is not { } tried || tried < due.After || retryAfter <= now;

    /// <summary>
    /// When a bill may be tried again after a try that ended so, short of a later point; null when only a later point may: the
    /// answer stands, or the text will not get shorter.
    /// </summary>
    public static DateTimeOffset? RetryAfter(string outcome, DateTimeOffset triedAt) => outcome switch
    {
        DescriptionCheckOutcomes.Unavailable or DescriptionCheckOutcomes.Failed => triedAt + RetryAfterFailure,
        DescriptionCheckOutcomes.Overtaken => triedAt,
        _ => null,
    };

    /// <summary>What moderators are told of the last try while the bill is still due (<see cref="DescriptionCheckNotes"/>), or null: none, or one before this point.</summary>
    public static string? Note(Due due, string? outcome, DateTimeOffset? triedAt) =>
        triedAt is not { } tried || tried < due.After
            ? null
            : outcome switch
            {
                DescriptionCheckOutcomes.Found => DescriptionCheckNotes.Found,
                DescriptionCheckOutcomes.Unsure or DescriptionCheckOutcomes.TooLong => DescriptionCheckNotes.Undecided,
                _ => null,
            };

    /// <summary>
    /// Whether the job may correct the text itself: only one no person wrote, corrected or confirmed (<c>ai</c>). In any other
    /// it only shows moderators what looks wrong.
    /// </summary>
    public static bool MayCorrect(string? source) => source == DescriptionSources.Ai;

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
