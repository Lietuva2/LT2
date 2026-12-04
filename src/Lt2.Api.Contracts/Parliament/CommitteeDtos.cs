namespace Lt2.Api.Contracts.Parliament;

/// <summary>
/// A bill's next committee day (design 8.32.4): the main committee, the day, the start of that committee's first sitting that
/// day when the open data lists one, and the committee's agenda page the day was entered from.
/// </summary>
public sealed record CommitteePlanResponse(CommitteeRefResponse Committee, DateOnly Day, DateTimeOffset? StartsAt, string SourceUrl);

/// <summary>A committee's sitting from the open data's events (design 8.32.1): start, end, room and its marks.</summary>
public sealed record CommitteeSittingResponse(DateTimeOffset StartsAt, DateTimeOffset? EndsAt, string? Room, bool Closed, bool Remote, bool Extraordinary);

/// <summary>A bill on a committee's day: its number, official title and stage code (<see cref="BillStages"/>, null when none was named).</summary>
public sealed record CommitteeDayBillResponse(string Number, string Title, string? Stage);

/// <summary>
/// One committee's day (design 8.32.4): the committee, the day, its first sitting that day when the open data lists one, the
/// agenda page its bills were entered from (null with none) and its bills in the agenda's order.
/// </summary>
public sealed record CommitteeDayResponse(
    CommitteeRefResponse Committee, DateOnly Day, CommitteeSittingResponse? Sitting, string? SourceUrl, IReadOnlyList<CommitteeDayBillResponse> Bills);

/// <summary>What a bill's page says of its committee (design 8.32.4): the main committee, its next day from today and its latest conclusion.</summary>
public sealed record BillCommitteeResponse(CommitteeRefResponse? Lead, CommitteePlanResponse? Next, CommitteeConclusionResponse? Conclusion);
