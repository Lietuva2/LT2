using Lt2.SharedKernel;

namespace Lt2.Parliament;

/// <summary>A committee named on a page: its address (<c>/komitetai/{slug}</c>) and name.</summary>
public sealed record CommitteeRef(string Slug, string Name);

/// <summary>A committee's sitting from the open data's events (design 8.32.1): start, end, room and marks.</summary>
public sealed record CommitteeSittingInfo(DateTimeOffset StartsAt, DateTimeOffset? EndsAt, string? Room, bool Closed, bool Remote, bool Extraordinary);

/// <summary>A bill on a committee's day: its number, official title (empty when the site holds none) and stage code.</summary>
public sealed record CommitteeDayBill(string Number, string Title, string? Stage);

/// <summary>
/// One committee's day from the entered agenda or the open data's sittings (design 8.32.4): the committee, the day, its first
/// open sitting that day when the open data lists one (null otherwise), the address the agenda was entered from (null with no
/// entered bills) and its bills in the entered order.
/// </summary>
public sealed record CommitteeDay(CommitteeRef Committee, DateOnly Day, CommitteeSittingInfo? Sitting, string? SourceUrl, IReadOnlyList<CommitteeDayBill> Bills);

/// <summary>A bill's next committee day from a date on (design 8.32.4): the committee, the day and its first sitting's start when known.</summary>
public sealed record CommitteePlan(CommitteeRef Committee, DateOnly Day, DateTimeOffset? StartsAt, string SourceUrl);

/// <summary>A main committee's conclusion (design 8.32.3).</summary>
public sealed record CommitteeConclusionInfo(
    string BillNumber, string BillTitle, CommitteeRef Committee, DateOnly Day, string Decision, bool Consensus, int? For, int? Against, int? Abstain, string SourceUrl);

/// <summary>What a bill's page says of its committee (design 8.32.4): the main committee, its next day from today, its latest conclusion.</summary>
public sealed record BillCommitteeInfo(CommitteeRef? Lead, CommitteePlan? Next, CommitteeConclusionInfo? Conclusion);

/// <summary>A committee day with entered bills, for the moderators' list under the form (design 8.32.2).</summary>
public sealed record EnteredCommitteeDay(CommitteeRef Committee, DateOnly Day, IReadOnlyList<string> Bills, DateTimeOffset? LastSaved, string? SourceUrl);

/// <summary>What saving a committee's day does (a preview) or did; bills and refusals as the plenary entry's (design 8.32.2).</summary>
public sealed record CommitteeEntryOutcome(
    CommitteeRef Committee, DateOnly Day, string SourceUrl, bool Saved, IReadOnlyList<EnteredBill> Bills, IReadOnlyList<string> Removed,
    IReadOnlyList<EnteredLineRefusal> Refused)
{
    public int Count(string change) => Bills.Count(b => b.Change == change);
}

/// <summary>A conclusion as sent (design 8.32.3).</summary>
public sealed record CommitteeConclusionInput(
    string BillNumber, string Committee, DateOnly Day, string Decision, bool Consensus, int? For, int? Against, int? Abstain, string SourceUrl);

/// <summary>The refusals of <see cref="ICommitteeWork"/> (validation errors, each naming its field).</summary>
public static class CommitteeWorkProblems
{
    /// <summary>No current committee has that address (field <c>committee</c>).</summary>
    public const string Committee = "committee-entry.committee";

    /// <summary>The day is more than 7 days back or 31 days ahead (field <c>day</c>).</summary>
    public const string Day = "committee-entry.day";

    /// <summary>The address is not an https address of www.lrs.lt or e-seimas.lrs.lt (field <c>sourceUrl</c>).</summary>
    public const string Source = "committee-entry.source";

    /// <summary>A line is refused, so nothing is applied (field <c>lines</c>).</summary>
    public const string Lines = "committee-entry.lines";

    /// <summary>The text is longer than a day can be (field <c>lines</c>).</summary>
    public const string TooLong = "committee-entry.too-long";

    /// <summary>The site does not know the bill (field <c>billNumber</c>).</summary>
    public const string Bill = "committee-conclusion.bill";

    /// <summary>The conclusion's day is after today or more than a year back (field <c>day</c>).</summary>
    public const string ConclusionDay = "committee-conclusion.day";

    /// <summary>The decision is none of <c>CommitteeDecisions</c> (field <c>decision</c>).</summary>
    public const string Decision = "committee-conclusion.decision";

    /// <summary>Neither "bendru sutarimu" nor three numbers from 0 to 30 (field <c>result</c>).</summary>
    public const string Result = "committee-conclusion.result";

    /// <summary>The address is not an https address of e-seimas.lrs.lt (field <c>sourceUrl</c>).</summary>
    public const string ConclusionSource = "committee-conclusion.source";
}

/// <summary>
/// Design 8.32.2 and 8.32.3: staff enter, from lrs.lt and e-seimas, the bills a committee considers on a day as the main
/// committee and the main committee's conclusions. A committee day's list is the whole of that committee's day; a bill the
/// site does not know is created; the bill's main committee follows the latest entry or conclusion. Every save is kept and
/// audited. For moderators and administrators in a staff-passkey session; the host checks that.
/// </summary>
public interface ICommitteeWork
{
    /// <summary>The current term's committees, by name.</summary>
    Task<IReadOnlyList<CommitteeRef>> CommitteesAsync(CancellationToken cancellationToken);

    /// <summary>The committee days from 7 days back that have entered bills, earliest first.</summary>
    Task<IReadOnlyList<EnteredCommitteeDay>> EnteredDaysAsync(CancellationToken cancellationToken);

    /// <summary>What saving would do; stores nothing. Refusals: committee, day, source, too long.</summary>
    Task<Result<CommitteeEntryOutcome>> PreviewAsync(string committee, DateOnly day, string sourceUrl, string lines, CancellationToken cancellationToken);

    /// <summary>Applies the lines in one transaction, saves of one committee day one at a time; refused whole when a line is refused.</summary>
    Task<Result<CommitteeEntryOutcome>> SaveAsync(string committee, DateOnly day, string sourceUrl, string lines, StaffActor staff, CancellationToken cancellationToken);

    /// <summary>Stores a conclusion, replacing one of the same bill, committee and day. Refusals: committee, bill, day, decision, result, source.</summary>
    Task<Result<CommitteeConclusionInfo>> SaveConclusionAsync(CommitteeConclusionInput input, StaffActor? staff, CancellationToken cancellationToken);

    /// <summary>The latest conclusions, newest first (the moderators' list under the form).</summary>
    Task<IReadOnlyList<CommitteeConclusionInfo>> LatestConclusionsAsync(int limit, CancellationToken cancellationToken);
}

/// <summary>Design 8.32.4: what the public pages read of the committees' work. Everything here is public.</summary>
public interface ICommitteeReads
{
    /// <summary>Each listed bill's earliest committee day from <paramref name="from"/> on (bills with none are left out).</summary>
    Task<IReadOnlyDictionary<string, CommitteePlan>> NextDaysAsync(IReadOnlyCollection<string> numbers, DateOnly from, CancellationToken cancellationToken);

    /// <summary>
    /// The committee days from <paramref name="from"/> to <paramref name="to"/> that have entered bills, by day and start; with
    /// <paramref name="committee"/>, that committee's days, including days with only a sitting in the open data.
    /// </summary>
    Task<IReadOnlyList<CommitteeDay>> DaysAsync(DateOnly from, DateOnly to, string? committee, CancellationToken cancellationToken);

    /// <summary>A bill's main committee, next committee day from <paramref name="today"/> and latest conclusion; null for an unknown bill.</summary>
    Task<BillCommitteeInfo?> BillAsync(string number, DateOnly today, CancellationToken cancellationToken);

    /// <summary>A committee's latest conclusions, newest first.</summary>
    Task<IReadOnlyList<CommitteeConclusionInfo>> ConclusionsAsync(string committee, int limit, CancellationToken cancellationToken);

    /// <summary>The numbers of the bills a committee leads (design 8.32.2).</summary>
    Task<IReadOnlySet<string>> LedByAsync(string committee, CancellationToken cancellationToken);

    /// <summary>The numbers of the bills with a committee day from <paramref name="from"/> to <paramref name="to"/>.</summary>
    Task<IReadOnlySet<string>> InCommitteeAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
