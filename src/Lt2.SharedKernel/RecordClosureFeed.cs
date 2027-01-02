namespace Lt2.SharedKernel;

/// <summary>
/// A bill's record closed without a final vote (design 8.1 step 6), as the follow emails tell it (design 8.6): the bill,
/// <paramref name="Reason"/> (<c>rejected</c>, <c>withdrawn</c> or <c>adopted</c>), the day of
/// that decision, the source on lrs.lt and when the record closed. No person: who closed it is never told.
/// </summary>
public sealed record RecordClosureFacts(string BillNumber, string Reason, DateOnly DecidedOn, string SourceUrl, DateTimeOffset ClosedAt)
{
    /// <summary>
    /// For how many days after the decision a close is news, as a vote is: an end found out later closes the record without
    /// telling anyone.
    /// </summary>
    public const int NewsDays = 14;

    /// <summary>Whether the decision was recent when the record closed (<see cref="NewsDays"/>).</summary>
    public static bool IsNews(DateOnly decidedOn, DateTimeOffset closedAt) => decidedOn >= VilniusTime.DateOf(closedAt).AddDays(-NewsDays);
}

/// <summary>The ends without a final vote for the follow emails (design 8.1 step 6, 8.6). Implemented by the Appeals module.</summary>
public interface IRecordClosureFeed
{
    /// <summary>
    /// The records closed now without a final vote whose close happened in [<paramref name="from"/>,
    /// <paramref name="to"/>). A record reopened meanwhile, closed by an adoption vote, hidden by the moderators or closed long
    /// after the decision (<see cref="RecordClosureFacts.IsNews"/>) is left out.
    /// </summary>
    Task<IReadOnlyList<RecordClosureFacts>> ClosedAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);

    /// <summary>
    /// Of the given bills, those whose record is closed now, whoever closed it and why: none of their proposals is considered any more,
    /// also where the open data does not say so yet (design 8.33.1). A bill without a record is not among them.
    /// </summary>
    Task<IReadOnlySet<string>> ClosedNowAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);
}
