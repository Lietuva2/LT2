using System.Data.Common;

namespace Lt2.SharedKernel;

/// <summary>A tag of the bills shown on the site (design 8.13.5), as a member finds and follows it (8.11.9).</summary>
/// <param name="Key">The form all its writings share (<see cref="SearchText.Fold"/>); a follow is kept by it.</param>
/// <param name="Tag">As most bills have it, without "#".</param>
/// <param name="Open">How many of the bills "Projektai" offers as open have it.</param>
public sealed record TagFacts(string Key, string Tag, int Open);

/// <summary>The bills' tags, for following them (design 8.11.9). Implemented by the Appeals module; it keeps nothing of what it is asked.</summary>
public interface ITagDirectory
{
    /// <summary>The tag as typed or written, with or without "#"; null when no bill shown has it. Read afresh.</summary>
    Task<TagFacts?> FindAsync(string tag, CancellationToken cancellationToken);

    /// <summary>Every tag a bill shown has, by name.</summary>
    Task<IReadOnlyList<TagFacts>> AllAsync(CancellationToken cancellationToken);

    /// <summary>The bills shown, open and finished, with any of the given tags (by key), each with those of them it has, as it writes them.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> BillsWithAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);

    /// <summary>
    /// Up to <paramref name="take"/> tags for the member to follow: of the given bills of theirs and of those they wrote an argument or
    /// a comment on; when these give none, the ones most open bills have. None of <paramref name="except"/> (by key).
    /// </summary>
    Task<IReadOnlyList<TagFacts>> SuggestedAsync(Guid userId, IReadOnlyCollection<string> billNumbers, IReadOnlyCollection<string> except, int take, CancellationToken cancellationToken);
}

/// <summary>
/// The follows of a tag go where a moderator takes the tag (design 8.11.9): to its new name, to the tag it became part of, or away with it; in the caller's
/// transaction. Implemented by Notifications, which owns follows; no follower is told.
/// </summary>
public interface ITagFollows
{
    /// <param name="from">The old tag's key.</param>
    /// <param name="to">The new one's; null when the tag was taken off every bill.</param>
    Task MovedAsync(string from, string? to, DbTransaction transaction, CancellationToken cancellationToken);
}
