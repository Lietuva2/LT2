namespace Lt2.Api.Contracts.Parliament;

/// <summary>
/// <c>GET /mps/{slug}/votes</c> (design 7.3, 8.18): <c>limit</c> 50 by default, at most as many as the history of votes
/// takes; <c>kind</c> as <see cref="VoteListQuery"/> names it, every vote by default; <c>choice</c> the MP's ballot.
/// </summary>
public static class MpVoteLimits
{
    public const int Default = 50;

    public const int Max = VoteListQuery.MaxLimit;

    /// <summary>A whole number from 1 up, at most <see cref="Max"/>; <see cref="Default"/> for anything else.</summary>
    public static int Of(string? limit) => Of(VoteListQuery.Number(limit));

    /// <summary>As above, for a number already read (the server's client passes one): from 1 up, at most <see cref="Max"/>; <see cref="Default"/> otherwise.</summary>
    public static int Of(int? limit) => limit is { } n && n >= 1 ? Math.Min(n, Max) : Default;

    /// <summary>The kind of votes: <see cref="VoteListQuery.All"/> unless another known kind is asked for.</summary>
    public static string Kind(string? kind) => kind is VoteListQuery.StageResults or VoteListQuery.Adoptions ? kind : VoteListQuery.All;

    /// <summary>The MP's ballot asked for (<see cref="Lt2.Vocabulary.BallotChoices"/>); null, every vote, for anything else.</summary>
    public static string? Choice(string? choice) => Choices.Contains(choice) ? choice : null;

    /// <summary>The ballots a list can be narrowed to, in the order of the page's links.</summary>
    public static IReadOnlyList<string> Choices { get; } =
        [Lt2.Vocabulary.BallotChoices.For, Lt2.Vocabulary.BallotChoices.Against, Lt2.Vocabulary.BallotChoices.Abstain, Lt2.Vocabulary.BallotChoices.DidNotVote];
}

/// <summary>Design 7.4: the public parliament API (all GET, no account needed, cached with ETags).</summary>
public interface IParliamentApi
{
    Task<ApiResult<TermResponse>> GetCurrentTermAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// MPs of the current term, alphabetical by last name. Filters are slugs; <paramref name="q"/> searches names; with
    /// <paramref name="mine"/> ("Tik mano"), only the MPs the signed-in member follows (never cached; 401 for a visitor).
    /// </summary>
    Task<ApiResult<MpListResponse>> GetMpsAsync(
        string? faction = null, string? committee = null, string? q = null, string? cursor = null, bool mine = false, CancellationToken cancellationToken = default);

    Task<ApiResult<MpProfileResponse>> GetMpAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>
    /// The MP's votes, newest first: <paramref name="limit"/> of them (<see cref="MpVoteLimits"/>) from <paramref name="cursor"/>
    /// on, found by the bills' search <paramref name="q"/>, the <paramref name="kind"/> of vote, held on <paramref name="until"/>
    /// or earlier, the MP's ballot <paramref name="choice"/> and the bills' main <paramref name="committee"/> (a slug); with <paramref name="mine"/> ("Mano"), only votes on the bills
    /// the signed-in member follows (their own answer, never cached; 401 for a visitor); with <paramref name="broadInterest"/>,
    /// only votes on the bills marked "Aktualus" (design 8.13.4).
    /// </summary>
    Task<ApiResult<MpVotesResponse>> GetMpVotesAsync(
        string slug, string? q = null, string? kind = null, string? choice = null, DateOnly? until = null, int? limit = null, string? cursor = null,
        string? committee = null, bool mine = false, bool broadInterest = false, CancellationToken cancellationToken = default);

    Task<ApiResult<IReadOnlyList<BodyListItem>>> GetFactionsAsync(CancellationToken cancellationToken = default);

    Task<ApiResult<BodyResponse>> GetFactionAsync(string slug, CancellationToken cancellationToken = default);

    Task<ApiResult<IReadOnlyList<BodyListItem>>> GetCommitteesAsync(CancellationToken cancellationToken = default);

    Task<ApiResult<BodyResponse>> GetCommitteeAsync(string slug, CancellationToken cancellationToken = default);

    Task<ApiResult<BillListResponse>> GetBillsAsync(string? q = null, string? cursor = null, CancellationToken cancellationToken = default);

    Task<ApiResult<BillResponse>> GetBillAsync(string number, CancellationToken cancellationToken = default);

    /// <summary>
    /// Design 7.2, 8.33.1: a bill's proposals, those still considered (the most supported first) and those decided (the newest
    /// first), <paramref name="limit"/> of each (<see cref="ProposalLimits"/>); the one <paramref name="proposal"/> names is among them
    /// wherever it stands, with every text that names it (8.33.7).
    /// </summary>
    Task<ApiResult<BillProposalsResponse>> GetBillProposalsAsync(string number, int? limit = null, Guid? proposal = null, CancellationToken cancellationToken = default);

    /// <summary>Design 8.29.5: what was said about a bill in the Seimas: the debates with summaries, the latest first.</summary>
    Task<ApiResult<BillDebatesResponse>> GetBillDebatesAsync(string number, CancellationToken cancellationToken = default);

    /// <summary>Design 8.36: the MPs an argument or a comment about the bill may mention: those who initiated it first, then the others by last name.</summary>
    Task<ApiResult<BillMpsResponse>> GetBillMpsAsync(string number, CancellationToken cancellationToken = default);

    /// <summary>Design 7.3: the bills an MP made proposals to, latest first, <paramref name="limit"/> of them (<see cref="ProposalLimits"/>).</summary>
    Task<ApiResult<MpProposalsResponse>> GetMpProposalsAsync(string slug, int? limit = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Design 8.18: the history of votes, newest first: <paramref name="kind"/> one of <see cref="VoteListQuery"/>'s kinds,
    /// <paramref name="q"/> a bill's number or title, <paramref name="until"/> the last Vilnius day included, <paramref name="committee"/>
    /// the bills' main committee (a slug, design 8.32.4); with
    /// <paramref name="mine"/> ("Mano"), only votes on the bills the signed-in member follows (never cached; 401 for a visitor);
    /// with <paramref name="broadInterest"/>, only votes on the bills marked "Aktualus" (design 8.13.4).
    /// </summary>
    Task<ApiResult<VoteListResponse>> GetVotesAsync(
        string? q = null, string? kind = null, DateOnly? until = null, int? limit = null, string? cursor = null, string? committee = null, bool mine = false,
        bool broadInterest = false, CancellationToken cancellationToken = default);

    Task<ApiResult<VoteResponse>> GetVoteAsync(long id, CancellationToken cancellationToken = default);
}
