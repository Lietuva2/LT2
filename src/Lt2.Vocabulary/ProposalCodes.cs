namespace Lt2.Vocabulary;

/// <summary>The orders of the list of proposals (design 8.33.4), <c>sort</c> of <c>GET /api/v1/proposals</c>; the first is the default.</summary>
public static class ProposalSorts
{
    /// <summary>The bills with the soonest planned date first, then those with the newest proposal.</summary>
    public const string Planned = "planned";

    /// <summary>The bills with the most supported proposal first.</summary>
    public const string Supported = "supported";

    /// <summary>The bills with the newest proposal first.</summary>
    public const string Newest = "newest";

    public static IReadOnlyList<string> All { get; } = [Planned, Supported, Newest];
}

/// <summary>Mentioning proposals in an argument or a comment (design 8.33.7).</summary>
public static class ProposalMentionLimits
{
    /// <summary>How many proposals one text may mention: enough to compare a few, too few to list a bill's.</summary>
    public const int PerText = 5;
}

/// <summary>Mentioning MPs in an argument or a comment (design 8.36).</summary>
public static class MpMentionLimits
{
    /// <summary>How many MPs one text may mention: enough for a bill's initiators and a faction's speaker, too few to call the whole Seimas.</summary>
    public const int PerText = 5;
}

/// <summary>
/// What the Seimas decided on a proposal, or on a part of it, in a vote of its own (design 8.33.2), <c>outcome</c> of a
/// proposal's <c>decisions</c>; and, said of its <c>opinion</c>, what the main committee thought of it, which decides nothing.
/// </summary>
public static class ProposalOutcomes
{
    public const string Accepted = "accepted";

    /// <summary>In the main committee's wording, which took over a part of it.</summary>
    public const string Partly = "partly";

    public const string Rejected = "rejected";
}

/// <summary>What a proposal's supporters are told became of it (design 8.33.8).</summary>
public static class ProposalNewsKinds
{
    /// <summary>The main committee's opinion of it: never the Seimas's decision.</summary>
    public const string Opinion = "opinion";

    /// <summary>The Seimas decided on it, or on a part of it, in a vote of its own.</summary>
    public const string Decided = "decided";

    /// <summary>Those who made it withdrew it.</summary>
    public const string Withdrawn = "withdrawn";

    /// <summary>The Seimas held the final vote on the bill.</summary>
    public const string FinalVote = "final-vote";

    /// <summary>The Seimas rejected the bill before its final vote.</summary>
    public const string BillRejected = "bill-rejected";

    /// <summary>The bill's initiators withdrew it.</summary>
    public const string BillWithdrawn = "bill-withdrawn";
}

/// <summary>What a part of a proposal is called when the main committee's conclusion names no article for it.</summary>
public static class ProposalParts
{
    public const string Other = "other";
}
