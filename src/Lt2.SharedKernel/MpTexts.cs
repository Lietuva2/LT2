namespace Lt2.SharedKernel;

/// <summary>A published text that concerns an MP: an argument or a comment (<see cref="MemberTextKinds"/>), its bill and when it became public. No text, no writer.</summary>
public sealed record MpTextFacts(Guid Id, string Kind, string BillNumber, DateTimeOffset PublishedAt)
{
    /// <summary>The proposals asked about that it names, in its author's order.</summary>
    public IReadOnlyList<Guid> ProposalIds { get; init; } = [];
}

/// <summary>
/// The texts the news of an MP's account tells of (design 8.35.1): only what the bill's page shows everybody, and none the MP wrote as
/// the MP or the <c>reader</c> wrote. Implemented by the Appeals module.
/// </summary>
public interface IMpTextFeed
{
    /// <summary>The comments written since <paramref name="since"/> under the MP's answers.</summary>
    Task<IReadOnlyList<MpTextFacts>> UnderAnswersAsync(long seimasPersonId, Guid reader, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>The arguments and comments made public since <paramref name="since"/> that name any of the proposals (design 8.33.7).</summary>
    Task<IReadOnlyList<MpTextFacts>> NamingProposalsAsync(
        IReadOnlyCollection<Guid> proposalIds, long seimasPersonId, Guid reader, DateTimeOffset since, CancellationToken cancellationToken);
}
