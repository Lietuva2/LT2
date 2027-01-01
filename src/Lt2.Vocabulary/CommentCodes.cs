// The codes of comments (design 8.23): stored as text, carried by the API as they are.
namespace Lt2.Vocabulary;

/// <summary>What a comment stands under (design 8.23.1): nothing else takes comments.</summary>
public static class CommentKinds
{
    public const string Reason = "reason";
    public const string Statement = "statement";
    public const string Response = "response";

    public static readonly IReadOnlyList<string> All = [Reason, Statement, Response];
}

/// <summary>In whose name a comment is shown (design 8.23.2), decided by the server, never chosen in the form.</summary>
public static class CommentVoices
{
    public const string Person = "person";
    public const string Organisation = "organisation";
    public const string Mp = "mp";
}

/// <summary>The status of a comment (design 8.23.8).</summary>
public static class CommentStatuses
{
    public const string Published = "published";

    /// <summary>Hidden by a moderator: shown nowhere, nothing in its place; its "Sutinku" went with the hiding (design 8.23.8).</summary>
    public const string Hidden = "hidden";
}

/// <summary>The kinds of a member's own texts (design 8.25.2): an argument, or a comment written in their own voice (8.23.2).</summary>
public static class MemberTextKinds
{
    public const string Argument = "argument";

    public const string Comment = "comment";
}

/// <summary>Why a "Sutinku" was not taken (design 8.23.10), where the page does something about it.</summary>
public static class AgreementCodes
{
    /// <summary>It would be the person's first anywhere, and they have not confirmed that their name will be seen.</summary>
    public const string NameUnconfirmed = "agreement.name-unconfirmed";
}
