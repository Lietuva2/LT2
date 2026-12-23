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
