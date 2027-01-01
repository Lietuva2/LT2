namespace Lt2.SharedKernel;

/// <summary>
/// A proposal made to a bill as the modules outside Parliament see it (design 8.33): whether the Seimas can still accept it, and
/// its short description when it has one (<paramref name="Title"/>, <paramref name="Text"/> and <paramref name="Source"/>,
/// <c>ai</c> or <c>moderator</c>, all null otherwise).
/// </summary>
/// <param name="DescribedAt">When it first had a description; a correction keeps it.</param>
public sealed record ProposalFacts(
    Guid Id, string BillNumber, DateOnly RegisteredOn, bool Withdrawn, bool Open, string? Title, string? Text, string? Source, DateTimeOffset? DescribedAt)
{
    public bool Described => Title is not null;

    /// <summary>What the Seimas decided on it in a vote of its own (design 8.33.2), the first vote first; none when the votes do not say.</summary>
    public IReadOnlyList<ProposalDecisionFact> Decisions { get; init; } = [];

    /// <summary>What the main committee thought of it, when a conclusion of its tells (design 8.33.2): an opinion, never the Seimas's decision.</summary>
    public ProposalOpinionFact? Opinion { get; init; }

    /// <summary>
    /// The day the Seimas approved the bill after Svarstymas, when that was on or after the proposal's day, the proposal is still
    /// open and no vote says what became of it: it may be in the bill already. Null otherwise.
    /// </summary>
    public DateOnly? ConsideredOn { get; init; }

    /// <summary>When the import first saw that it was withdrawn; null while it is not, and for one withdrawn before this was kept.</summary>
    public DateTimeOffset? WithdrawnAt { get; init; }
}

/// <summary>
/// The Seimas's decision on a proposal, or on the part of it a vote names ("3 straipsnis"): one of
/// <see cref="Lt2.Vocabulary.ProposalOutcomes"/>, the day, the vote when it can be told which one it was, and whether it was at
/// Priėmimas, after which nothing can be proposed again.
/// </summary>
/// <param name="HeldAt">When the vote was held; of several votes that decided alike, the last one.</param>
public sealed record ProposalDecisionFact(string Outcome, string? Part, DateOnly On, long? VoteId, bool AtAdoption = false, DateTimeOffset? HeldAt = null);

/// <summary>A proposal the source lists, as the bill's followers are told of it (design 8.33.9): when it was registered, and when the site first had it.</summary>
public sealed record ListedProposal(Guid Id, string BillNumber, DateOnly RegisteredOn, DateTimeOffset ListedAt);

/// <summary>The proposal a vote of the Seimas was on, and the part of it the vote names ("3 straipsnis", null for the whole).</summary>
public sealed record VotedProposalFact(ProposalFacts Proposal, string? Part);

/// <summary>
/// The main committee's opinion of a proposal: one for the whole of it, or one for each part its conclusion names, and the
/// conclusion's address on e-seimas.
/// </summary>
public sealed record ProposalOpinionFact(IReadOnlyList<ProposalOpinionPart> Parts, string Url)
{
    /// <summary>The day the conclusion is dated, when its text gives one.</summary>
    public DateOnly? On { get; init; }

    /// <summary>When the site read the conclusion, and so could first show the opinion.</summary>
    public DateTimeOffset? KnownAt { get; init; }
}

/// <summary>One of <see cref="Lt2.Vocabulary.ProposalOutcomes"/>, and the part it is of ("3 straipsnis", <see cref="Lt2.Vocabulary.ProposalParts.Other"/>, null for the whole).</summary>
public sealed record ProposalOpinionPart(string Opinion, string? Part);

/// <summary>Who made a proposal: the MPs' names in the source's order, or the sending institution.</summary>
public sealed record ProposalMakers(IReadOnlyList<string> Names, string? Institution);

/// <summary>
/// A listed, described proposal by its short title, as a text that names it (design 8.33.7) shows it: read live, so a corrected
/// title is corrected there too.
/// </summary>
/// <param name="Makers">Who made it, shown beside the title.</param>
/// <param name="DescribedAt">When it first had a description; a correction keeps it.</param>
public sealed record ProposalTitle(Guid Id, string BillNumber, string Title, bool ByAi, ProposalMakers Makers, DateTimeOffset DescribedAt);

/// <summary>Proposals to bills (design 7.2, 8.33). Implemented by the Parliament module, which owns them.</summary>
public interface IBillProposals
{
    /// <summary>One proposal; null for an unknown one.</summary>
    Task<ProposalFacts?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Every proposal of the given bills, the newest first; a bill without one, or unknown, has none.</summary>
    Task<IReadOnlyList<ProposalFacts>> OfBillsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);

    /// <summary>The given proposals, the newest first, without reading the other ones of their bills; an unknown one is missing.</summary>
    Task<IReadOnlyList<ProposalFacts>> OfIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// The titles of the given proposals (design 8.33.7), whether or not they are still considered; one the source no longer lists,
    /// one without a description and an unknown one are missing. One cheap read: nothing is worked out about their state.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, ProposalTitle>> TitlesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// Every open proposal that has a description, the newest first (design 8.33.4); with
    /// <paramref name="numbers"/>, only those to these bills, without reading the others.
    /// </summary>
    Task<IReadOnlyList<ProposalFacts>> OpenDescribedAsync(IReadOnlyCollection<string>? numbers, CancellationToken cancellationToken);

    /// <summary>
    /// The proposals the site first had at or after <paramref name="since"/>, neither withdrawn nor gone from the source (design
    /// 8.33.9). One cheap read: nothing is worked out about whether they are still considered.
    /// </summary>
    Task<IReadOnlyList<ListedProposal>> ListedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>The proposal a vote was on (design 8.18); null for a vote on something else, and when it may have been on another.</summary>
    Task<VotedProposalFact?> OfVoteAsync(long voteId, CancellationToken cancellationToken);

    /// <summary>The proposals the MP made, alone or with others, that the source still lists.</summary>
    Task<IReadOnlyList<MpProposal>> OfMpAsync(long seimasPersonId, CancellationToken cancellationToken);

    /// <summary>The MPs who made each of the given proposals that the source still lists; one no MP made, or unknown, is missing.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<long>>> MpsOfAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Who made each of the given proposals; an unknown one is missing.</summary>
    Task<IReadOnlyDictionary<Guid, ProposalMakers>> MakersAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}

/// <summary>A proposal an MP made, and its bill.</summary>
public sealed record MpProposal(Guid ProposalId, string BillNumber);

/// <summary>A proposal somebody supports, and its bill.</summary>
public sealed record SupportedProposal(Guid ProposalId, string BillNumber);

/// <summary>Somebody's support of a proposal, since when.</summary>
public sealed record ProposalSupporter(Guid ProposalId, Guid UserId, DateTimeOffset Since);

/// <summary>
/// Who supports what, only so that they can be told what became of it (design 8.33.8). A political opinion: read by the follow job
/// and for the member's own news (design 8.35.1), never shown to anyone else, logged or stored with an event. Implemented by the Appeals module, which owns it; the support
/// on a hidden record is left out.
/// </summary>
public interface IProposalSupporters
{
    /// <summary>The proposals with support, on records still open or closed at or after <paramref name="closedSince"/>.</summary>
    Task<IReadOnlyList<SupportedProposal>> SupportedAsync(DateTimeOffset closedSince, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProposalSupporter>> SupportersAsync(IReadOnlyCollection<Guid> proposalIds, CancellationToken cancellationToken);

    /// <summary>The proposals one member supports, on bills whose record is not hidden, for their own "Naujienos" (design 8.35.1) alone.</summary>
    Task<IReadOnlyList<SupportedProposal>> OfMemberAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>The proposal most of one side supports, and how many of that side do.</summary>
public sealed record SideProposal(Guid Id, string Title, bool TitleByAi, int Supporters);

/// <summary>
/// The rule for the line beside a side's number, "iš jų 300 palaiko pasiūlymą „…“" (design 8.33.2, owner 2026-12-23): of the
/// described proposals still considered, the one most of that side's people support; of equals the newest. None when nobody's
/// number may be told.
/// </summary>
public static class SideProposalRules
{
    /// <param name="open">Described open proposals, each with how many of the side support it, or null when too few to say.</param>
    public static SideProposal? Top(IEnumerable<(ProposalFacts Proposal, int? OfSide)> open) =>
        open.Where(p => p.Proposal.Described && p.OfSide > 0)
            .OrderByDescending(p => p.OfSide)
            .ThenByDescending(p => p.Proposal.RegisteredOn)
            .ThenBy(p => p.Proposal.Id)
            .Select(p => new SideProposal(p.Proposal.Id, p.Proposal.Title!, p.Proposal.Source == Lt2.Vocabulary.DescriptionSources.Ai, p.OfSide!.Value))
            .FirstOrDefault();
}
