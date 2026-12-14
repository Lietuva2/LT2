namespace Lt2.Identity.Domain;

/// <summary>What a session must show before the account's address may change (design 6.2, "Proving it is them first").</summary>
internal enum EmailChangeProof
{
    /// <summary>The session is a passkey session whose passkey proves it (<see cref="EmailChangeRules.PasskeyProves"/>): nothing more.</summary>
    Passkey,

    /// <summary>A code sent to the address in use, typed in the same form.</summary>
    Code,

    /// <summary>
    /// A code session, or a passkey session whose passkey does not prove it, without the code: a passkey session with a passkey
    /// that proves it, or the code to the address in use, is needed.
    /// </summary>
    ProofRequired,

    /// <summary>A staff account outside a session signed in with its staff passkey.</summary>
    StaffPasskeyRequired,

    /// <summary>A staff-passkey session whose passkey was not confirmed in the last ten minutes.</summary>
    ConfirmationRequired,

    /// <summary>The MP's own account (design 8.5.4) outside a passkey session.</summary>
    PasskeyRequired,
}

/// <summary>
/// The rules of changing the account's address (design 6.2). A stolen session must not be enough to move an account: the change
/// starts only in a passkey session whose passkey proves it (<see cref="PasskeyProves"/>) or after a code to the address in use; a staff account needs a staff-passkey session with a
/// fresh confirmation, and the MP's own account a passkey session, as for everything it does. The code to the new address follows
/// <see cref="SignInCodeRules"/>; the old address's link back is good for <see cref="RestoreLifetime"/>.
/// </summary>
internal static class EmailChangeRules
{
    /// <summary>How long the link to the old address puts it back.</summary>
    public static readonly TimeSpan RestoreLifetime = TimeSpan.FromDays(7);

    /// <summary>How old a passkey added outside such a session must be before its passkey session proves an address change.</summary>
    public static readonly TimeSpan PasskeyProofAge = TimeSpan.FromDays(7);

    /// <summary>
    /// Owner, 2026-12-14: whether a member's passkey session proves an address change by its passkey. It does when the passkey was
    /// added in a passkey session whose own passkey proved it (<paramref name="addedInProvingSession"/>), or when the passkey is at
    /// least <see cref="PasskeyProofAge"/> old. A passkey added in a code session does not prove it at once, so a stolen code
    /// session cannot add a passkey and move the account with it; nor does one added in a passkey session of such a passkey.
    /// </summary>
    public static bool PasskeyProves(bool addedInProvingSession, DateTimeOffset addedAt, DateTimeOffset now) =>
        addedInProvingSession || now - addedAt >= PasskeyProofAge;

    /// <summary>
    /// Owner, 2026-12-14: whether "Ne jūs? Grąžinti ankstesnį adresą" removes a passkey: one added at or after the moment the change
    /// it undoes was asked for (<paramref name="changeStartedAt"/>), when whoever made the change already held the session.
    /// </summary>
    public static bool RestoreRemoves(DateTimeOffset addedAt, DateTimeOffset changeStartedAt) => addedAt >= changeStartedAt;

    /// <summary>
    /// Which proof the session gives, or why it gives none. <paramref name="staffAccount"/>: the account has an activated staff
    /// role; <paramref name="staffSession"/>: this session was signed in with its staff passkey; <paramref name="fresh"/>: that
    /// passkey was confirmed in the last ten minutes; <paramref name="mpAccount"/>: the MP's own linked account;
    /// <paramref name="passkeySession"/>: signed in with a passkey still on the account; <paramref name="passkeyProves"/>: that
    /// passkey proves it (<see cref="PasskeyProves"/>); <paramref name="codeGiven"/>: a code to the address in use came with the
    /// request. A staff account and the MP's account never prove it by a code; the MP's account proves it by any passkey session.
    /// </summary>
    public static EmailChangeProof Proof(bool staffAccount, bool staffSession, bool fresh, bool mpAccount, bool passkeySession, bool passkeyProves, bool codeGiven)
    {
        if (staffAccount)
        {
            return !staffSession ? EmailChangeProof.StaffPasskeyRequired
                : fresh ? EmailChangeProof.Passkey
                : EmailChangeProof.ConfirmationRequired;
        }

        if (mpAccount)
        {
            return passkeySession ? EmailChangeProof.Passkey : EmailChangeProof.PasskeyRequired;
        }

        if (passkeySession && passkeyProves)
        {
            return EmailChangeProof.Passkey;
        }

        return codeGiven ? EmailChangeProof.Code : EmailChangeProof.ProofRequired;
    }
}
