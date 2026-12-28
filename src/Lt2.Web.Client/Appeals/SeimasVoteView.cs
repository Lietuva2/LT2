namespace Lt2.Web.Client.Appeals;

/// <summary>
/// The bill's latest stage result in the Seimas as its page shows it beside the participants' numbers (design 8.12.1): from
/// the votes the page has read, its stage and day already in words.
/// </summary>
public sealed record SeimasVoteView(long VoteId, string Stage, string Day, int For, int Against, int Abstain, bool HasResult, bool IsConsensus, string? OfficialNote);
