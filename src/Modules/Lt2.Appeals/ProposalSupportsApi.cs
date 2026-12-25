using Lt2.SharedKernel;

namespace Lt2.Appeals;

/// <summary>
/// How many support a proposal (design 8.33.2), and how many of them ask to vote for and against its bill: each null when there
/// are fewer than <c>Proposals:SideMinimum</c>, so that not even "a few" is told.
/// </summary>
public sealed record ProposalSupportCount(int Supporters, int? For, int? Against)
{
    public static ProposalSupportCount None { get; } = new(0, null, null);

    /// <summary>How many of them confirmed their identity (design 6.6), as of the last night's count; null when too few to say.</summary>
    public int? Confirmed { get; init; }
}

/// <summary>The person's own: the proposals they support, and whether they have given the positions consent (design 6.5).</summary>
public sealed record MyProposalSupports(IReadOnlyList<Guid> Proposals, bool HasPositionConsent);

/// <summary>Design 8.33.2: supporting proposals to bills ("Palaikau"). Never tells who supports what.</summary>
public interface IProposalSupports
{
    /// <summary>
    /// The person supports the proposal; supporting it again changes nothing. Refused without the positions consent
    /// (<c>consent.required</c>), for an MP's own account, once the Seimas has decided (<c>proposal.closed</c>,
    /// <c>record.not-open</c>), and while it has no description (<c>proposal.not-described</c>).
    /// </summary>
    Task<Result<ProposalSupportCount>> SupportAsync(string billNumber, Guid proposalId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Takes the support back; without one it changes nothing. Refused once the Seimas has decided.</summary>
    Task<Result<ProposalSupportCount>> WithdrawAsync(string billNumber, Guid proposalId, Guid userId, CancellationToken cancellationToken);

    /// <summary>What the person supports, for their own never-cached answer only.</summary>
    Task<MyProposalSupports> MineAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The counts of the given proposals; one nobody supports, or whose bill's record is hidden, is missing.</summary>
    Task<IReadOnlyDictionary<Guid, ProposalSupportCount>> CountsAsync(IReadOnlyCollection<Guid> proposalIds, CancellationToken cancellationToken);

    /// <summary>
    /// The same with the caller's numbers in place of the settings: <paramref name="sideMinimum"/> of <c>Proposals:SideMinimum</c>, which a
    /// prepared summary keeps its own of, and <paramref name="confirmedMinimum"/> of <c>Identity:GroupMinimum</c>, null for no number of
    /// confirmed persons (design 6.6).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, ProposalSupportCount>> CountsAsync(
        IReadOnlyCollection<Guid> proposalIds, int sideMinimum, int? confirmedMinimum, CancellationToken cancellationToken);
}
