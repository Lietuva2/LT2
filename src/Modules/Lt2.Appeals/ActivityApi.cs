namespace Lt2.Appeals;

// Design 8.35: "Mano veikla". A member's own activity goes to that member alone; the texts of the news are only what their
// bills' pages show everybody.

/// <summary>
/// One thing a member did that stands now (design 8.35.2). A side is the one asked for now, with the moment it was taken or last
/// changed; what it was before is not said.
/// </summary>
/// <param name="Kind">One of <see cref="OwnActivityKinds"/>.</param>
/// <param name="Id">The argument, the comment or the proposal; empty for a side.</param>
public sealed record OwnActivity(string Kind, Guid Id, string BillNumber, DateTimeOffset At)
{
    /// <summary>The side asked for (<see cref="Sides"/>), or the argument's.</summary>
    public string? Side { get; init; }

    /// <summary>What a comment stands under (<see cref="CommentKinds"/>).</summary>
    public string? On { get; init; }

    /// <summary>In whose name a comment stands (<see cref="CommentVoices"/>).</summary>
    public string? Voice { get; init; }

    public string? Text { get; init; }

    /// <summary>An argument's status (<see cref="ReasonStatuses"/>) or a comment's (<see cref="CommentStatuses"/>).</summary>
    public string? Status { get; init; }

    /// <summary>"Man svarbu" of a published argument, or "Sutinku" of a comment, as its bill's page counts them.</summary>
    public int Marks { get; init; }

    /// <summary>The comments under a published argument.</summary>
    public int Comments { get; init; }
}

public sealed record OwnActivityPage(IReadOnlyList<OwnActivity> Items, bool More);

/// <summary>A text as its bill's page shows it, for a member's news (design 8.35.1).</summary>
/// <param name="Side">An argument's side, or the stance of a statement or a response.</param>
/// <param name="Author">Who wrote a comment, by the name shown; null for the other kinds, which their news names.</param>
public sealed record NewsText(Guid Id, string Text, string? Side, CommentAuthor? Author);

public interface IMemberActivity
{
    /// <summary>
    /// What the member did and stands now, the newest first: the sides they ask for, their arguments (waiting and hidden ones too,
    /// which only they see), the comments they wrote in any voice, and the proposals they support; nothing on a bill whose record
    /// the moderators hid.
    /// </summary>
    Task<OwnActivityPage> OfMemberAsync(Guid userId, int take, CancellationToken cancellationToken);

    /// <summary>
    /// The texts of the given arguments, statements, responses and comments (<see cref="NewsTargets"/>) that their bills' pages
    /// show now; one no longer shown is missing.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, NewsText>> TextsAsync(IReadOnlyCollection<(string Kind, Guid Id)> texts, CancellationToken cancellationToken);
}
