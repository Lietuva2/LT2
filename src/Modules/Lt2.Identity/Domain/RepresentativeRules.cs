using Lt2.SharedKernel;
using Lt2.Vocabulary;

namespace Lt2.Identity.Domain;

/// <summary>Whether the account's passkeys may change now (design 6.2, "Speaking for an organisation").</summary>
internal enum PasskeyChange
{
    /// <summary>As any member's.</summary>
    Free,

    /// <summary>Only in a passkey session, or once the confirmed person was shown to be here.</summary>
    Locked,

    /// <summary>The person was shown to be here: the new passkey replaces the others.</summary>
    Replaces,
}

/// <summary>
/// The rules of speaking for an organisation (design 6.2, owner 2026-12-24): a confirmed identity says one real adult stands behind
/// the account, the passkey that the person acting is its owner.
/// </summary>
internal static class RepresentativeRules
{
    /// <summary>How long a proof that the person is here lets them replace a lost passkey.</summary>
    public static readonly TimeSpan ProofLifetime = TimeSpan.FromMinutes(10);

    /// <summary>How long an administrator's code for the same is good.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromHours(24);

    /// <summary>Whether the requirement holds today: confirming is on and the day set has come.</summary>
    public static bool InForce(bool identityEnabled, string from, DateOnly today) =>
        identityEnabled && SettingKeys.DateOf(from) is { } day && day <= today;

    /// <summary>Why the session may not speak for an organisation, or null: first the identity, then the passkey.</summary>
    public static string? Refusal(bool inForce, bool personConfirmed, bool passkeySession) =>
        !inForce ? null
        : !personConfirmed ? RepresentativeCodes.IdentityRequired
        : !passkeySession ? RepresentativeCodes.PasskeyRequired
        : null;

    /// <summary>
    /// A representative's passkeys do not change on an emailed code alone, or a stolen mailbox would be enough. The first passkey of an
    /// account that has none is made as any member's.
    /// </summary>
    public static PasskeyChange PasskeyChange(bool inForce, bool represents, bool hasPasskey, bool passkeySession, bool proven) =>
        !inForce || !represents || !hasPasskey || passkeySession ? Domain.PasskeyChange.Free
        : proven ? Domain.PasskeyChange.Replaces
        : Domain.PasskeyChange.Locked;
}
