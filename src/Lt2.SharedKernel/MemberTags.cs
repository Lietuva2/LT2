namespace Lt2.SharedKernel;

/// <summary>A shown argument or comment that mentions a member (design 8.36): which text (<paramref name="Kind"/>: MemberTextKinds), on which bill, and when it was first shown.</summary>
public sealed record MemberTag(Guid TextId, string Kind, string BillNumber, DateTimeOffset PublishedAt);

/// <summary>
/// The arguments and comments that mention a member with a public profile (design 8.36), for that member's own news. Implemented by the
/// Appeals module. The texts are public; no side is read or given.
/// </summary>
public interface IMemberTags
{
    /// <summary>
    /// What the bills' pages show that mentions the profile and was first shown at or after <paramref name="since"/>, the newest first,
    /// by the rules of <see cref="IMpTags.OfMpAsync"/>: nothing the <paramref name="reader"/>, whose profile it is, wrote in whatever name, and no
    /// comment in the name of the MP they speak for. Whether the member may be mentioned now is the caller's to ask.
    /// </summary>
    Task<IReadOnlyList<MemberTag>> OfProfileAsync(string profileId, Guid reader, long? speaksFor, DateTimeOffset since, CancellationToken cancellationToken);
}
