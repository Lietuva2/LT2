namespace Lt2.Vocabulary;

/// <summary>The kinds of item an administrator locks the author of (design 8.3): the same places the writing restriction is reached from, and a public profile.</summary>
public static class LockTargets
{
    public const string Reason = "reason";
    public const string Comment = "comment";
    public const string Statement = "statement";
    public const string Profile = "profile";

    public static readonly IReadOnlyList<string> All = [Reason, Comment, Statement, Profile];
}
