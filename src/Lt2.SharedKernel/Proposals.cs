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

    /// <summary>
    /// The day the Seimas approved the bill after Svarstymas, when that was on or after the proposal's day and no vote says what
    /// became of the proposal: it is open, but may be settled already. Null otherwise.
    /// </summary>
    public DateOnly? ConsideredOn { get; init; }
}

/// <summary>
/// The Seimas's decision on a proposal, or on the part of it a vote names ("3 straipsnis"): one of
/// <see cref="Lt2.Vocabulary.ProposalOutcomes"/>, the day, and the vote when it can be told which one it was.
/// </summary>
public sealed record ProposalDecisionFact(string Outcome, string? Part, DateOnly On, long? VoteId);

/// <summary>Who made a proposal: the MPs' names in the source's order, or the sending institution.</summary>
public sealed record ProposalMakers(IReadOnlyList<string> Names, string? Institution);

/// <summary>Proposals to bills (design 7.2, 8.33). Implemented by the Parliament module, which owns them.</summary>
public interface IBillProposals
{
    /// <summary>One proposal; null for an unknown one.</summary>
    Task<ProposalFacts?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Every proposal of the given bills, the newest first; a bill without one, or unknown, has none.</summary>
    Task<IReadOnlyList<ProposalFacts>> OfBillsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);

    /// <summary>Every open proposal that has a description, the newest first (design 8.33.4).</summary>
    Task<IReadOnlyList<ProposalFacts>> OpenDescribedAsync(CancellationToken cancellationToken);

    /// <summary>Who made each of the given proposals; an unknown one is missing.</summary>
    Task<IReadOnlyDictionary<Guid, ProposalMakers>> MakersAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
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
