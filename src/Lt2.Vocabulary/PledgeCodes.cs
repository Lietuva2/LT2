namespace Lt2.Vocabulary;

/// <summary>How a pledge would be given (design 8.29.2): once, or every month for a number of months.</summary>
public static class PledgeKinds
{
    public const string Once = "once";
    public const string Monthly = "monthly";

    public static readonly IReadOnlyList<string> All = [Once, Monthly];
}

/// <summary>Where a pledge campaign is (design 8.29.1): taking pledges, past its last day and not closed, or closed.</summary>
public static class CampaignStates
{
    public const string Open = "open";
    public const string Awaiting = "awaiting";
    public const string Closed = "closed";

    public static readonly IReadOnlyList<string> All = [Open, Awaiting, Closed];
}

/// <summary>How an administrator closed a pledge campaign (design 8.29.1).</summary>
public static class CampaignOutcomes
{
    public const string Reached = "reached";
    public const string NotReached = "not-reached";

    public static readonly IReadOnlyList<string> All = [Reached, NotReached];
}
