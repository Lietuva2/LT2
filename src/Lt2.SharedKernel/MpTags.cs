namespace Lt2.SharedKernel;

/// <summary>A shown argument or comment that mentions an MP (design 8.36): which text (<paramref name="Kind"/>: MemberTextKinds), on which bill, and when it was first shown.</summary>
public sealed record MpTag(Guid TextId, string Kind, string BillNumber, DateTimeOffset PublishedAt);

/// <summary>
/// The arguments and comments that mention an MP (design 8.36), for that MP's own news. Implemented by the Appeals module. The texts
/// are public; no side is read or given.
/// </summary>
public interface IMpTags
{
    /// <summary>
    /// What the bills' pages show that mentions the MP and was first shown at or after <paramref name="since"/>, the newest first:
    /// nothing hidden, withdrawn, waiting for a moderator or under a hidden text, and no comment in that MP's own name.
    /// </summary>
    Task<IReadOnlyList<MpTag>> OfMpAsync(long seimasPersonId, DateTimeOffset since, CancellationToken cancellationToken);
}
