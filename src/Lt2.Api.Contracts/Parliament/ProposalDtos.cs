using FluentValidation;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Microsoft.Extensions.Localization;

namespace Lt2.Api.Contracts.Parliament;

/// <summary>
/// How many proposals one read of a bill gives (design 8.33.1), of those still considered and of those decided each: the page
/// shows <see cref="First"/> and grows by <see cref="Lt2.Vocabulary.ListPaging.RowStep"/>; a limit out of range is the default.
/// </summary>
public static class ProposalLimits
{
    public const int First = 5;

    public const int Max = 2000;

    /// <summary>The longest title and text of a proposal's description (design 8.33.3), in characters.</summary>
    public const int TitleMaxLength = 90;

    public const int TextMaxLength = 400;

    /// <summary>How many of a bill's proposals the list of all proposals shows (design 8.33.4).</summary>
    public const int PerBill = 3;

    /// <summary>
    /// How many of the texts that name a proposal its row lists (design 8.33.7), the newest: the first few, and for the one an
    /// address or a reader asks for, up to <see cref="AllMentions"/>.
    /// </summary>
    public const int Mentions = 5;

    public const int AllMentions = 200;

    /// <summary>A whole number from 1 up, at most <see cref="Max"/>; <see cref="First"/> for anything else.</summary>
    public static int Of(int? limit) => limit is { } n && n >= 1 ? Math.Min(n, Max) : First;
}

/// <summary>One author of a proposal (design 7.2): the name as the source writes it, and the MP's profile when it matches one.</summary>
public sealed record ProposalAuthorResponse(string Name, MpLink? Mp);

/// <summary>
/// A proposal made to a bill (design 7.2, 8.33): its date, the revision it is made to (<c>XVP-0412(2)</c>), its e-seimas
/// document, whether it was withdrawn, and who made it: the MPs, or the sending institution (<paramref name="Institution"/>).
/// </summary>
public sealed record BillProposalResponse(
    Guid Id, DateOnly RegisteredOn, string Revision, string Url, bool Withdrawn, IReadOnlyList<ProposalAuthorResponse> Authors, string? Institution)
{
    /// <summary>What it would change, in a short title; null, with <see cref="Text"/>, while nobody has described it (design 8.33.3).</summary>
    public string? Title { get; init; }

    public string? Text { get; init; }

    /// <summary>Who wrote the description: <c>ai</c> or <c>moderator</c>; null without one.</summary>
    public string? Source { get; init; }

    /// <summary>How many support it (design 8.33.2).</summary>
    public int Supporters { get; init; }

    /// <summary>How many of them ask to vote against the bill; null when there are too few to say so.</summary>
    public int? Against { get; init; }

    /// <summary>How many of them confirmed their identity (design 6.6), as of the last night's count; null when too few to say.</summary>
    public int? Confirmed { get; init; }

    /// <summary>What the Seimas decided on it in votes of its own (design 8.33.2), the first vote first; none when the votes do not say.</summary>
    public IReadOnlyList<ProposalDecisionResponse> Decisions { get; init; } = [];

    /// <summary>What the main committee thought of it, when a conclusion of its tells; it decides nothing.</summary>
    public ProposalOpinionResponse? Opinion { get; init; }

    /// <summary>For one still open: the day the Seimas approved the bill after Svarstymas, when no vote says what became of this proposal then.</summary>
    public DateOnly? ConsideredOn { get; init; }

    /// <summary>The arguments and comments that name it (design 8.33.7); null when none does.</summary>
    public ProposalMentionsResponse? Mentions { get; init; }
}

/// <summary>
/// How many shown arguments and comments name a proposal (design 8.33.7), and the newest of them
/// (<see cref="ProposalLimits.Mentions"/>, or <see cref="ProposalLimits.AllMentions"/> of the one asked for). No support, and no side.
/// </summary>
public sealed record ProposalMentionsResponse(int Reasons, int Comments, IReadOnlyList<ProposalMentionResponse> Latest)
{
    public int Total => Reasons + Comments;
}

/// <summary>One of them: <paramref name="Kind"/> is one of <see cref="MemberTextKinds"/>; the name it is shown under, its beginning and when it was published.</summary>
public sealed record ProposalMentionResponse(string Kind, Guid Id, CommentAuthorResponse Author, string Excerpt, DateTimeOffset PublishedAt);

/// <summary>
/// A decision of the Seimas on a proposal: <paramref name="Outcome"/> is one of <see cref="Lt2.Vocabulary.ProposalOutcomes"/>,
/// <paramref name="Part"/> the part a vote names ("3 straipsnis", null for the whole proposal), <paramref name="VoteId"/> the
/// vote, null when it cannot be told which of several it was, and <paramref name="AtAdoption"/> whether it was at Priėmimas, after
/// which what it was on cannot be put to a vote again.
/// </summary>
public sealed record ProposalDecisionResponse(string Outcome, string? Part, DateOnly On, long? VoteId, bool AtAdoption = false);

/// <summary>The main committee's opinion of a proposal, the whole of it or part by part, and the conclusion's address on e-seimas.</summary>
public sealed record ProposalOpinionResponse(IReadOnlyList<ProposalOpinionPartResponse> Parts, string Url);

/// <summary><paramref name="Opinion"/> is one of <see cref="Lt2.Vocabulary.ProposalOutcomes"/>; <paramref name="Part"/> is "3 straipsnis", <c>other</c> for one without an article, or null for the whole proposal.</summary>
public sealed record ProposalOpinionPartResponse(string Opinion, string? Part);

/// <summary>
/// Beside a side's number, the proposal still considered that most of that side support (design 8.33.2): its title, whether AI
/// wrote it, and how many of the side support it.
/// </summary>
public sealed record SideProposalResponse(Guid Id, string Title, bool TitleByAi, int Supporters);

/// <summary>A bill's proposals (design 8.33.1): those still considered, the most supported first.</summary>
/// <param name="Total">How many are still considered in all.</param>
public sealed record BillProposalsResponse(IReadOnlyList<BillProposalResponse> Items, int Total)
{
    /// <summary>Those the Seimas has decided on and those withdrawn, the newest first.</summary>
    public IReadOnlyList<BillProposalResponse> Decided { get; init; } = [];

    /// <summary>How many are decided or withdrawn in all.</summary>
    public int DecidedTotal { get; init; }

    /// <summary>How many of all of them have a description, and so may be named in an argument or a comment (design 8.33.7).</summary>
    public int Described { get; init; }

    /// <summary>The support of every proposal still considered, added up: of support given, not of people.</summary>
    public int Support { get; init; }

    /// <summary>The proposal most of those asking to vote for the bill support; null when too few to say, or none.</summary>
    public SideProposalResponse? For { get; init; }

    /// <summary>The same for those asking to vote against it.</summary>
    public SideProposalResponse? Against { get; init; }
}

/// <summary>How many support a proposal now (design 8.33.2), the answer to supporting it or taking the support back.</summary>
public sealed record ProposalSupportResponse(int Supporters, int? Against, int? Confirmed = null);

/// <summary>
/// A bill on the list of proposals (design 8.33.4): its next planned date, up to <see cref="ProposalLimits.PerBill"/> of its
/// described proposals still considered, the most supported first, and how many are still considered in all (<paramref name="Open"/>).
/// </summary>
public sealed record ProposalBillResponse(BillLink Bill, PlannedDateResponse? Planned, bool BroadInterest, IReadOnlyList<BillProposalResponse> Proposals, int Open);

/// <param name="Total">How many bills the list has in all.</param>
/// <param name="AllTotal">How many it has without <c>broadInterest</c>.</param>
/// <param name="BroadInterestTotal">How many of <paramref name="AllTotal"/> are marked "Aktualus" (design 8.13.4).</param>
public sealed record ProposalBillsResponse(IReadOnlyList<ProposalBillResponse> Items, int Total, string? NextCursor, int AllTotal, int BroadInterestTotal);

/// <summary>The caller's own (design 8.33.2): the proposals they support, and whether they have given the positions consent (6.5).</summary>
public sealed record MyProposalsResponse(IReadOnlyList<Guid> Supported, bool HasPositionConsent);

/// <summary>The main committee's conclusions on a bill (design 8.33.3): how many the site knows, and how many of them it has read.</summary>
public sealed record BillConclusionsResponse(int Found, int Read);

/// <summary>A moderator's description of a proposal (design 8.33.3): one line, and one or two sentences on what would change.</summary>
public sealed record ProposalDescriptionRequest
{
    public string Title { get; init; } = "";

    public string Text { get; init; } = "";
}

public sealed class ProposalDescriptionRequestValidator : AbstractValidator<ProposalDescriptionRequest>
{
    public ProposalDescriptionRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.Title).Cascade(CascadeMode.Stop)
            .Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage(l["ProposalTitle.Required"])
            .Must(t => !t.Contains('\r') && !t.Contains('\n')).WithMessage(l["PlainTitle.Multiline"])
            .Must(t => t.Trim().Length <= ProposalLimits.TitleMaxLength).WithMessage(l["PlainTitle.TooLong"])
            .OverridePropertyName("title");
        RuleFor(x => x.Text).Cascade(CascadeMode.Stop)
            .Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage(l["ProposalText.Required"])
            .Must(t => t.Trim().Length <= ProposalLimits.TextMaxLength).WithMessage(l["ProposalText.TooLong"])
            .OverridePropertyName("text");
    }
}

/// <summary>Design 8.33: supporting proposals to bills, the list of them, and the moderators' descriptions.</summary>
public interface IProposalsApi
{
    /// <summary>
    /// Public (design 8.33.4): the bills with described proposals still considered, only those <paramref name="query"/> finds
    /// (every word of it in the bill or in one of its proposals), in the order <paramref name="sort"/>
    /// (<see cref="Lt2.Vocabulary.ProposalSorts"/>), <paramref name="limit"/> of them (<see cref="BillListLimits"/>) from <paramref name="cursor"/> on;
    /// with <paramref name="committee"/> (its slug) only the bills it leads as the main committee (design 8.32.4).
    /// With <paramref name="mine"/> ("Mano"), only the bills the signed-in member follows: the caller's own answer, never
    /// cached; a visitor gets 401.
    /// </summary>
    Task<ApiResult<ProposalBillsResponse>> GetProposalsAsync(
        string? query = null, string? sort = null, bool broadInterest = false, int? limit = null, string? cursor = null, string? committee = null, bool mine = false,
        CancellationToken cancellationToken = default);

    /// <summary>The caller's own support, never cached.</summary>
    Task<ApiResult<MyProposalsResponse>> GetMineAsync(CancellationToken cancellationToken = default);

    /// <summary>PUT: supports the proposal; again, it changes nothing.</summary>
    Task<ApiResult<ProposalSupportResponse>> SupportAsync(string billNumber, Guid id, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IProposalsApi>();

    /// <summary>DELETE: takes the support back.</summary>
    Task<ApiResult<ProposalSupportResponse>> WithdrawAsync(string billNumber, Guid id, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IProposalsApi>();

    /// <summary>PUT, moderator: writes or corrects a proposal's description.</summary>
    Task<ApiResult> DescribeAsync(Guid id, ProposalDescriptionRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IProposalsApi>();

    /// <summary>DELETE, moderator: removes it.</summary>
    Task<ApiResult> RemoveDescriptionAsync(Guid id, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IProposalsApi>();

    /// <summary>POST, moderator: the server's AI reads the proposal's document and describes it now; it answers once that is done.</summary>
    Task<ApiResult> DescribeByAiAsync(Guid id, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IProposalsApi>();

    /// <summary>POST, moderator: the server looks up and reads the main committee's conclusions on the bill now; it answers once that is done.</summary>
    Task<ApiResult<BillConclusionsResponse>> LookUpConclusionsAsync(string billNumber, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IProposalsApi>();
}
