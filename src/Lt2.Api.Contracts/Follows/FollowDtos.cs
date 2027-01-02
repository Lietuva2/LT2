using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Organisations;

namespace Lt2.Api.Contracts.Follows;

// Design 8.11.2: following bills and MPs; design 8.14.14 (stage B): following organisations; design 8.25.5: following members; design 8.11.9: following the bills' tags.
// Only the caller's own follows leave the server, never combined with sides or invitations; how many follow a thing is a
// public number (design 8.11.2, owner 2026-11-16), never who.

/// <summary>The latest stage result of a followed bill.</summary>
public sealed record FollowedVoteResponse(long VoteId, string? Stage, DateTimeOffset HeldAt, bool IsConsensus, int? For, int? Against, int? Abstain);

/// <summary>
/// A bill the caller follows, with its planned date or its last stage result (design 8.11.2, the account page), and what was
/// written there since they last opened its page (design 8.11.8), null when nothing; <paramref name="Finished"/> says how the
/// Seimas finished it, null while it has not.
/// </summary>
public sealed record FollowedBillResponse(
    string Number, string Title, PlannedDateResponse? Planned, FollowedVoteResponse? LastStageResult, Me.BillNewsCountsResponse? New = null, string? PlainTitle = null,
    BillEndResponse? Finished = null);

/// <summary>An MP the caller follows.</summary>
public sealed record FollowedMpResponse(string Slug, string FirstName, string LastName);

/// <summary>An organisation the caller follows, with its label and status (<c>active</c>, <c>blocked</c>, <c>closed</c>).</summary>
public sealed record FollowedOrganisationResponse(string Slug, string Name, OrganisationLabelResponse Label, string Status);

/// <summary>
/// The caller's own follows (design 8.8 <c>GET /me/follows</c>); never cached. There is no limit on how many (design 8.11.2).
/// </summary>
public sealed record MyFollowsResponse(
    IReadOnlyList<FollowedBillResponse> Bills,
    IReadOnlyList<FollowedMpResponse> Mps,
    IReadOnlyList<FollowedOrganisationResponse> Organisations,
    IReadOnlyList<FollowedMemberResponse>? Members = null);

/// <summary>
/// Whether the caller follows one thing (design 8.8 <c>GET /me/follows/{kind}/{key}</c>): the follow button's answer, without
/// the whole list. Never cached.
/// </summary>
public sealed record FollowingResponse(bool Following);

/// <summary>A tag of the bills (design 8.13.5), without "#", and how many open bills have it.</summary>
public sealed record TagResponse(string Tag, int Open)
{
    /// <summary>The list of the bills that have it.</summary>
    public static string PageOf(string tag) => "/projektai?aktualus=visi&q=" + Uri.EscapeDataString("#" + tag);
}

/// <summary>
/// The caller's tags (design 8.11.9): those they follow, in the order they followed them; those suggested to them from the bills they follow and wrote on, or
/// the most used when these say nothing; and every tag there is, by name, to choose from. Never cached.
/// </summary>
public sealed record MyTagsResponse(IReadOnlyList<TagResponse> Followed, IReadOnlyList<TagResponse> Suggested, IReadOnlyList<TagResponse> All);

/// <summary>A member with a public profile the caller follows (design 8.25.5).</summary>
public sealed record FollowedMemberResponse(string ProfileId, string DisplayName);

/// <summary>
/// Which follow emails are on: a followed bill is planned; the Seimas voted on it (design 8.11.2); a followed organisation
/// made a statement public (design 8.14.14); MPs answered on a followed bill (design 8.20.1); a followed member published an
/// argument (design 8.25.5); someone commented under the person's own argument (design 8.23.9); something became of a proposal
/// the person supports (design 8.33.8); proposals to change a followed bill were registered (design 8.33.9); and how often they come
/// (<see cref="NoticeFrequencies"/>, design 8.24; changed at <see cref="NoticeFrequencyRoutes.Mine"/>).
/// </summary>
/// <param name="TagNew">A bill with a followed tag was registered (design 8.11.9); off until turned on.</param>
/// <param name="TagSeimas">A bill with a followed tag is planned, or the Seimas voted on it (design 8.11.9); off until turned on.</param>
/// <param name="Phone">What the person's phones show (design 8.34.1); null where the site offers no phone notifications.</param>
public sealed record NoticeSettingsResponse(
    bool Planned,
    bool Voted,
    bool Statements = true,
    bool Responses = true,
    bool Members = true,
    bool Comments = true,
    bool Proposals = true,
    string Frequency = NoticeFrequencies.Immediate,
    bool NewProposals = true,
    PhoneNoticeKinds? Phone = null,
    bool TagNew = false,
    bool TagSeimas = false)
{
    /// <summary>These choices with <paramref name="change"/> made to them.</summary>
    public NoticeSettingsResponse With(NoticeSettingsRequest change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return this with
        {
            Planned = change.Planned ?? Planned, Voted = change.Voted ?? Voted, Statements = change.Statements ?? Statements, Responses = change.Responses ?? Responses,
            Members = change.Members ?? Members, Comments = change.Comments ?? Comments, Proposals = change.Proposals ?? Proposals, NewProposals = change.NewProposals ?? NewProposals,
            TagNew = change.TagNew ?? TagNew, TagSeimas = change.TagSeimas ?? TagSeimas,
            Phone = change.Phone is { } p && Phone is { } now
                ? new PhoneNoticeKinds(
                    p.Planned ?? now.Planned, p.Voted ?? now.Voted, p.NewProposals ?? now.NewProposals, p.Responses ?? now.Responses,
                    p.Statements ?? now.Statements, p.Members ?? now.Members, p.Comments ?? now.Comments, p.Proposals ?? now.Proposals,
                    p.TagNew ?? now.TagNew, p.TagSeimas ?? now.TagSeimas)
                : Phone,
        };
    }
}

/// <summary>
/// Which of the same kinds come to the person's phones (design 8.34.1), apart from the emails.
/// </summary>
public sealed record PhoneNoticeKinds(
    bool Planned = true, bool Voted = true, bool NewProposals = true, bool Responses = true,
    bool Statements = true, bool Members = true, bool Comments = true, bool Proposals = true,
    bool TagNew = false, bool TagSeimas = false);

/// <summary>
/// A change of the choices: only what is named changes, and everything else stays as it is on the server now. A page sends the one
/// tick that was pressed, so one opened earlier never brings back what was turned off elsewhere (another tab, the emails' stop link).
/// </summary>
public sealed record NoticeSettingsRequest
{
    public bool? Planned { get; init; }

    public bool? Voted { get; init; }

    public bool? Statements { get; init; }

    public bool? Responses { get; init; }

    /// <summary>A followed member published an argument (design 8.25.5).</summary>
    public bool? Members { get; init; }

    /// <summary>"Kai mano argumentą pakomentuoja" (design 8.23.9).</summary>
    public bool? Comments { get; init; }

    /// <summary>It became known what happened to a proposal the person supports (design 8.33.8).</summary>
    public bool? Proposals { get; init; }

    /// <summary>"Kai užregistruojami pasiūlymai, kaip keisti sekamą projektą" (design 8.33.9).</summary>
    public bool? NewProposals { get; init; }

    /// <summary>"Kai užregistruojamas projektas su sekama žyma" (design 8.11.9).</summary>
    public bool? TagNew { get; init; }

    /// <summary>"Kai projektas su sekama žyma įtraukiamas į darbotvarkę arba dėl jo balsuojama" (design 8.11.9).</summary>
    public bool? TagSeimas { get; init; }

    /// <summary>What the person's phones show (design 8.34.1).</summary>
    public PhoneNoticesChange? Phone { get; init; }
}

/// <summary>The same for the person's phones: only what is named changes.</summary>
public sealed record PhoneNoticesChange(
    bool? Planned = null, bool? Voted = null, bool? NewProposals = null, bool? Responses = null,
    bool? Statements = null, bool? Members = null, bool? Comments = null, bool? Proposals = null,
    bool? TagNew = null, bool? TagSeimas = null);

public static class FollowRoutes
{
    public const string Mine = ApiRoutes.Prefix + "/me/follows";

    /// <summary>
    /// Whether the caller follows one thing: <c>{kind}</c> a <see cref="FollowKinds"/> value, <c>{key}</c> the bill's number,
    /// the MP's or the organisation's slug, the member's public profile id or the tag.
    /// </summary>
    public const string MineOne = ApiRoutes.Prefix + "/me/follows/{kind}/{key}";

    public static string MineOneOf(string kind, string key) => $"{ApiRoutes.Prefix}/me/follows/{Uri.EscapeDataString(kind)}/{Uri.EscapeDataString(key)}";
    public const string Notices = ApiRoutes.Prefix + "/me/notices";
    public const string Bill = ApiRoutes.Prefix + "/bills/{number}/follow";
    public const string Mp = ApiRoutes.Prefix + "/mps/{slug}/follow";
    public const string Organisation = ApiRoutes.Prefix + "/organisations/{slug}/follow";

    /// <summary>The caller's tags, and those to choose from (design 8.11.9).</summary>
    public const string MyTags = ApiRoutes.Prefix + "/me/tags";

    public const string Tag = ApiRoutes.Prefix + "/tags/{tag}/follow";

    public static string TagOf(string tag) => $"{ApiRoutes.Prefix}/tags/{Uri.EscapeDataString(tag)}/follow";

    /// <summary>Stops following every followed bill the Seimas has finished (design 8.11.2, "Nebesekti visų baigtų").</summary>
    public const string FinishedBills = ApiRoutes.Prefix + "/me/follows/finished-bills";

    /// <summary>How many follow a bill (design 8.11.2): a public number, apart from the bill's record and its sides.</summary>
    public const string BillFollowers = ApiRoutes.Prefix + "/bills/{number}/followers";

    public static string BillFollowersOf(string number) => $"{ApiRoutes.Prefix}/bills/{Uri.EscapeDataString(number)}/followers";

    public static string BillOf(string number) => $"{ApiRoutes.Prefix}/bills/{Uri.EscapeDataString(number)}/follow";

    public static string MpOf(string slug) => $"{ApiRoutes.Prefix}/mps/{Uri.EscapeDataString(slug)}/follow";

    public static string OrganisationOf(string slug) => $"{ApiRoutes.Prefix}/organisations/{Uri.EscapeDataString(slug)}/follow";
}

/// <summary>Design 8.11.2: the caller's follows and follow emails. Needs a signed-in member.</summary>
public interface IFollowsApi
{
    Task<ApiResult<MyFollowsResponse>> GetMineAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the caller follows one thing (the follow button): <paramref name="kind"/> a <see cref="FollowKinds"/> value; an
    /// unknown thing is not followed, an unknown kind is <c>not-found</c>.
    /// </summary>
    Task<ApiResult<FollowingResponse>> GetFollowingAsync(string kind, string key, CancellationToken cancellationToken = default);

    Task<ApiResult> FollowBillAsync(string number, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    Task<ApiResult> UnfollowBillAsync(string number, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    /// <summary>Stops following every bill the caller follows that the Seimas has finished (design 8.11.2); the others stay.</summary>
    Task<ApiResult> UnfollowFinishedBillsAsync(CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    Task<ApiResult> FollowMpAsync(string slug, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    Task<ApiResult> UnfollowMpAsync(string slug, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    Task<ApiResult> FollowOrganisationAsync(string slug, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    Task<ApiResult> UnfollowOrganisationAsync(string slug, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    /// <summary>Design 8.25.5: <c>member.not-found</c> for a profile that is not public.</summary>
    Task<ApiResult> FollowMemberAsync(string profileId, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    Task<ApiResult> UnfollowMemberAsync(string profileId, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    /// <summary>The tags the caller follows, those suggested to them and all there are (design 8.11.9).</summary>
    Task<ApiResult<MyTagsResponse>> GetTagsAsync(CancellationToken cancellationToken = default);

    /// <summary>Design 8.11.9: <c>tag.unknown</c> for a tag no bill shown has.</summary>
    Task<ApiResult> FollowTagAsync(string tag, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    Task<ApiResult> UnfollowTagAsync(string tag, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();

    /// <summary>How many follow a bill (public; design 8.11.2).</summary>
    Task<ApiResult<Me.FollowersResponse>> GetBillFollowersAsync(string number, CancellationToken cancellationToken = default);

    Task<ApiResult<NoticeSettingsResponse>> GetNoticesAsync(CancellationToken cancellationToken = default);

    Task<ApiResult> SetNoticesAsync(NoticeSettingsRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IFollowsApi>();
}
