namespace Lt2.SharedKernel;

/// <summary>A shown argument or comment that mentions an MP (design 8.36): which text (<paramref name="Kind"/>: MemberTextKinds), on which bill, and when it was first shown.</summary>
public sealed record MpTag(Guid TextId, string Kind, string BillNumber, DateTimeOffset PublishedAt);

/// <summary>An MP and the moment from which the texts about them are counted.</summary>
public readonly record struct MpTextsSince(long SeimasPersonId, DateTimeOffset Since);

/// <summary>How many shown arguments and comments mention an MP, and how many are on bills the MP initiated or name a proposal the MP made. A text may be in both.</summary>
public readonly record struct MpTextCounts(int Mentioning, int OnOwn)
{
    public bool None => Mentioning == 0 && OnOwn == 0;
}

/// <summary>
/// The arguments and comments that mention an MP (design 8.36), for that MP's own news and the line of numbers in a summary. Implemented by the Appeals module. The texts
/// are public; no side is read or given.
/// </summary>
public interface IMpTags
{
    /// <summary>
    /// What the bills' pages show that mentions the MP and was first shown at or after <paramref name="since"/>, the newest first:
    /// nothing hidden, withdrawn, waiting for a moderator or under a hidden text, no comment in that MP's own name, and nothing the
    /// <paramref name="reader"/> wrote, in whatever name.
    /// </summary>
    Task<IReadOnlyList<MpTag>> OfMpAsync(long seimasPersonId, Guid reader, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>
    /// The numbers for every MP asked about (design 8.36), by the rules of <see cref="OfMpAsync"/>, of the texts first shown from each
    /// one's moment until <paramref name="until"/>; one with nothing to count is missing. A few queries, whatever the number of MPs.
    /// </summary>
    Task<IReadOnlyDictionary<MpTextsSince, MpTextCounts>> CountsAsync(IReadOnlyCollection<MpTextsSince> mps, DateTimeOffset until, CancellationToken cancellationToken);
}
