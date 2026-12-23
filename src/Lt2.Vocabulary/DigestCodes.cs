namespace Lt2.Vocabulary;

/// <summary>The statuses of a summary's run (design 8.19.1, owner 2026-11-17: no approval).</summary>
public static class DigestRunStatuses
{
    /// <summary>Prepared: its bills and arguments are chosen, moderators review it, it goes at its time.</summary>
    public const string Prepared = "prepared";

    /// <summary>Went while sending was off: made and published, never sent.</summary>
    public const string DryRun = "dry-run";

    public const string Sent = "sent";

    /// <summary>A moderator declined it before its time ("Nesiųsti", with a public statement): nothing went.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>At its time every bill it held was held by a moderator or no longer open: nothing went, nothing is public.</summary>
    public const string Dropped = "dropped";
}

/// <summary>
/// The summary a list row names in place of "riba pasiekta" for a bill whose threshold is reached (design 8.12.2, owner
/// 2026-11-21): the one planned that would hold it, or the last one really sent that held it.
/// </summary>
public static class RowSummaryKinds
{
    /// <summary>"suvestinė planuojama {day}": the day the next summary that would hold the bill is planned.</summary>
    public const string Planned = "planned";

    /// <summary>"suvestinė išsiųsta {day}": the day the last summary really sent to MPs that held the bill went.</summary>
    public const string Sent = "sent";
}

/// <summary>A summary's kind (design 8.4, 8.32.5); the introduction letter's run is its own (<c>introduction</c>).</summary>
public static class DigestKinds
{
    public const string Weekly = "weekly";
    public const string BeforeVote = "before-vote";

    /// <summary>To one committee's members before its sitting; the supported proposals stand under the numbers in it (design 8.33.5).</summary>
    public const string BeforeCommittee = "before-committee";
    public const string Urgent = "urgent";
}

/// <summary>Why a prepared summary's bill would not be in it if it went now (design 8.19.2).</summary>
public static class DigestLeaving
{
    /// <summary>Taking part on the bill is closed, or its record is hidden.</summary>
    public const string Closed = "closed";

    /// <summary>A moderator holds the bill's sending.</summary>
    public const string Held = "held";

    /// <summary>The bill is no longer on the agenda of the sitting the summary is for.</summary>
    public const string Moved = "moved";

    /// <summary>Below its own threshold, and no proposal is supported enough to be named any more (design 8.33.5).</summary>
    public const string Support = "support";

    /// <summary>There only for its committee day, and no member of the committee is left to get it (design 8.32.5).</summary>
    public const string Recipients = "recipients";
}
