namespace Lt2.Vocabulary;

/// <summary>Why a session may not speak for an organisation (design 6.2, "Speaking for an organisation"): the answers' codes.</summary>
public static class RepresentativeCodes
{
    /// <summary>The person has not confirmed their identity.</summary>
    public const string IdentityRequired = "representative.identity-required";

    /// <summary>The session was not signed in with a passkey of the account; also: the account's passkeys change only in such a session.</summary>
    public const string PasskeyRequired = "representative.passkey-required";

    /// <summary>One of the two: the page offers the way forward in place of the action.</summary>
    public static bool IsStep(string? refusal) => refusal is IdentityRequired or PasskeyRequired;
}

/// <summary>Whether the account's passkeys may change in this session (design 6.2), in the account's own answer; nothing when they may as any member's.</summary>
public static class PasskeyChanges
{
    /// <summary>Only in a passkey session, or once the confirmed person was shown to be here.</summary>
    public const string Locked = "locked";

    /// <summary>The person was shown to be here a moment ago: a new passkey replaces the others.</summary>
    public const string Replaces = "replaces";
}

/// <summary>What an attempt to prove one's identity is for (design 6.2).</summary>
public static class IdentityPurposes
{
    /// <summary>Confirming the account's person.</summary>
    public const string Confirm = "confirm";

    /// <summary>Showing that the confirmed person is here, to replace a lost passkey.</summary>
    public const string Passkey = "passkey";

    /// <summary>The same shown to an administrator, who hands over a one-time code.</summary>
    public const string PasskeyCode = "passkey-code";
}
