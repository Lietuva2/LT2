namespace Lt2.Vocabulary;

/// <summary>How strongly the account's link to a real person was checked (design 6.2).</summary>
public static class VerificationLevels
{
    /// <summary>No code has been confirmed yet: a pending account, or one registered on a trial site without email (design 6.2).</summary>
    public const string None = "none";

    /// <summary>The person proved control of the email address.</summary>
    public const string Email = "email";

    /// <summary>
    /// The person confirmed their identity (design 6.2): with Smart-ID or Mobile-ID, on one account only. Never set without the
    /// address proven first.
    /// </summary>
    public const string Person = "person";
}
