namespace Lt2.Vocabulary;

/// <summary>How strongly the account's link to a real person was checked (design 6.2).</summary>
public static class VerificationLevels
{
    /// <summary>No code has been confirmed yet: a pending account, or one registered on a trial site without email (design 6.2).</summary>
    public const string None = "none";

    /// <summary>The person proved control of the email address.</summary>
    public const string Email = "email";

    /// <summary>
    /// The person confirmed their identity (design 6.2): with Smart-ID or Mobile-ID, or shown to an administrator, on one account only.
    /// On a trial site without email the address may still be unproven.
    /// </summary>
    public const string Person = "person";
}

/// <summary>The role every account has (design 6.3), so nothing on a page says it.</summary>
public static class AccountRoles
{
    public const string Member = "member";
}
