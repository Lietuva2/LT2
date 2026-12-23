namespace Lt2.Appeals;

/// <summary>
/// A shown text that names a proposal (design 8.33.7), for the list under it: what it is (<see cref="MemberTextKinds"/>), the name
/// it is shown under on the bill's page, its beginning and when it was published. Never a side.
/// </summary>
public sealed record ProposalMention(string Kind, Guid Id, CommentAuthor Author, string Excerpt, DateTimeOffset PublishedAt);

/// <summary>How many shown arguments and comments name a proposal, and the newest of them first.</summary>
public sealed record ProposalMentions(int Reasons, int Comments, IReadOnlyList<ProposalMention> Latest)
{
    public static ProposalMentions None { get; } = new(0, 0, []);
}

/// <summary>
/// Which arguments and comments name a proposal (design 8.33.7). The naming itself is written with the text
/// (<see cref="NewReason"/>, <see cref="CommentDraft"/>); it is no support, and no count or order anywhere is made of it.
/// </summary>
public interface IProposalMentions
{
    /// <summary>
    /// Of the given proposals, those that a text the bill's page shows names, each with at most <paramref name="latest"/> of them;
    /// one nobody names is missing.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, ProposalMentions>> OfAsync(IReadOnlyCollection<Guid> proposalIds, int latest, CancellationToken cancellationToken);
}
