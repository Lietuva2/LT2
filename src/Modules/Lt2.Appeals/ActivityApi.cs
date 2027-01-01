using Lt2.SharedKernel;

namespace Lt2.Appeals;

// Design 8.35: "Veikla". A member's own activity goes to that member alone; the texts of the news are only what their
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

    /// <summary>The argument, statement or response a comment stands under.</summary>
    public Guid OnId { get; init; }

    /// <summary>In whose name a comment stands (<see cref="CommentVoices"/>).</summary>
    public string? Voice { get; init; }

    public string? Text { get; init; }

    /// <summary>An argument's status (<see cref="ReasonStatuses"/>) or a comment's (<see cref="CommentStatuses"/>).</summary>
    public string? Status { get; init; }

    /// <summary>"Man svarbu" of a published argument, or "Sutinku" of a comment, as its bill's page counts them.</summary>
    public int Marks { get; init; }

    /// <summary>The comments under a published argument, or of the discussion a published comment is in.</summary>
    public int Comments { get; init; }
}

/// <param name="Bills">One entry a bill, the one with the newest thing first.</param>
/// <param name="More">The member did something on more bills.</param>
public sealed record OwnActivityPage(IReadOnlyList<BillFeedEntry<OwnActivity>> Bills, bool More);

/// <summary>A text as its bill's page shows it, for a member's news (design 8.35.1).</summary>
/// <param name="Side">An argument's side, or the stance of a statement or a response.</param>
/// <param name="Author">Who wrote an argument or a comment, by the name shown; null for the other kinds, which their news names.</param>
/// <param name="On">Whose comments answer it (<see cref="CommentKinds"/>): its own, or for a comment those of the text it stands under.</param>
public sealed record NewsText(Guid Id, string Text, string? Side, CommentAuthor? Author, string On, Guid OnId)
{
    /// <summary>The comments under <see cref="OnId"/>.</summary>
    public int Comments { get; init; }

    /// <summary>"Man svarbu" of an argument, or "Sutinku" of a comment, as the bill's page counts them.</summary>
    public int Marks { get; init; }

    /// <summary>The reader's own mark on it; null when it takes none from them (another kind of text, their own, an MP's account, a closed bill).</summary>
    public ReaderMark? Mark { get; init; }
}

/// <summary>The reader's own "Man svarbu" or "Sutinku" on a text; for that reader alone.</summary>
/// <param name="Counted">Counted in the text's number: a "Man svarbu" only while they ask for the argument's side.</param>
/// <param name="Side">The side the reader asks for on the bill, when the text is an argument.</param>
public sealed record ReaderMark(bool Given, bool Counted, string? Side);

public interface IMemberActivity
{
    /// <summary>
    /// What the member did and stands now, by bill, the <paramref name="take"/> bills with the newest: the sides they ask for, their arguments (waiting and hidden ones too,
    /// which only they see), the comments they wrote in any voice, and the proposals they support; nothing on a bill whose record
    /// the moderators hid.
    /// </summary>
    Task<OwnActivityPage> OfMemberAsync(Guid userId, int take, CancellationToken cancellationToken);

    /// <summary>
    /// The texts of the given arguments, statements, responses and comments (<see cref="NewsTargets"/>) that their bills' pages
    /// show now, with their numbers and the reader's own mark; one no longer shown is missing.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, NewsText>> TextsAsync(Guid reader, IReadOnlyCollection<(string Kind, Guid Id)> texts, CancellationToken cancellationToken);

    /// <summary>The sides the reader asks for on the given bills, by number; null for an MP's own account, which takes none (design 8.5.4).</summary>
    Task<IReadOnlyDictionary<string, string>?> SidesAsync(Guid reader, IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);
}
