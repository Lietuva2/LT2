using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lt2.Identity.Application.Passkeys;

/// <summary>
/// The answers one flow gives when its passkey assertion fails, and the names its log lines use. <see cref="Invalid"/>: no
/// pending challenge, or the new signature counter not stored; <see cref="Refused"/>: an assertion that did not verify, an
/// account that cannot sign in (a locked one too, design 8.3), or not the passkey the flow requires; <see cref="OtherAccount"/>:
/// a passkey of another account than the one the flow expects.
/// </summary>
internal sealed record AssertionAnswers(string Ceremony, string Refusal, Error Invalid, Error Refused, Error OtherAccount)
{
    /// <summary>One answer for every failure, as signing in gives (nothing tells why).</summary>
    public static AssertionAnswers Same(string ceremony, string refusal, Error error) => new(ceremony, refusal, error, error, error);
}

/// <summary>An assertion that verified, for an account that may sign in, with its signature counter stored.</summary>
internal sealed record VerifiedPasskey(User User, UserPasskeyInfo Passkey);

/// <summary>
/// The passkey ceremonies of every flow (sign-in, the passkey and staff sessions started in place, the fresh confirmation, the
/// office acceptance, adding a passkey, the MP's take-over) on ASP.NET Core Identity's WebAuthn support, written once: the
/// browser's answer is verified against the pending challenge, then the account is checked (the one expected, and
/// <see cref="SignInManager{TUser}.CanSignInAsync"/>, which refuses a locked account: <see cref="Staff.LockAwareSignInManager"/>).
/// An assertion counts only once its new signature counter is stored. Each flow keeps its own answers; logs name no address.
/// </summary>
internal sealed class PasskeyCeremony(SignInManager<User> signIn, UserManager<User> users, IdentityDb db, ILogger<PasskeyCeremony> logger)
{
    /// <summary>
    /// Verifies an assertion. <paramref name="expectedUserId"/>: the account the passkey must be of (null: any account, as at
    /// sign-in); <paramref name="requiredPasskeyId"/>: the one passkey that counts (the staff passkey), or null for any of the
    /// account's. The checks run in this order, so a flow's answer is the same whatever the account's state:
    /// the assertion, whether the account may sign in, whose passkey it is, which passkey it is; then the counter is stored.
    /// </summary>
    public async Task<Result<VerifiedPasskey>> VerifyAssertionAsync(
        string credentialJson, AssertionAnswers answers, Guid? expectedUserId = null, byte[]? requiredPasskeyId = null)
    {
        ArgumentNullException.ThrowIfNull(answers);
        PasskeyAssertionResult<User> assertion;
        try
        {
            assertion = await signIn.PerformPasskeyAssertionAsync(credentialJson);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogInformation(ex, "{Ceremony} without a pending challenge", answers.Ceremony);
            return answers.Invalid;
        }

        if (!assertion.Succeeded)
        {
            logger.LogInformation("{Refusal}: {Reason}", answers.Refusal, assertion.Failure?.Message);
            return answers.Refused;
        }

        if (!await signIn.CanSignInAsync(assertion.User))
        {
            logger.LogInformation("{Refusal}: {Reason}", answers.Refusal, "the account cannot sign in");
            return answers.Refused;
        }

        if (expectedUserId is { } expected && assertion.User.Id != expected)
        {
            logger.LogInformation("{Refusal}: {Reason}", answers.Refusal, "another account's passkey");
            return answers.OtherAccount;
        }

        if (requiredPasskeyId is not null && !assertion.Passkey.CredentialId.AsSpan().SequenceEqual(requiredPasskeyId))
        {
            logger.LogInformation("{Refusal}: {Reason}", answers.Refusal, "not this account's staff passkey");
            return answers.Refused;
        }

        // The new signature counter and backup state must be stored, or the assertion does not count.
        if (!(await users.AddOrUpdatePasskeyAsync(assertion.User, assertion.Passkey)).Succeeded)
        {
            logger.LogInformation("{Refusal}: {Reason}", answers.Refusal, "the signature counter was not stored");
            return answers.Invalid;
        }

        return new VerifiedPasskey(assertion.User, assertion.Passkey);
    }

    /// <summary>
    /// Verifies an attestation (a passkey made now) for <paramref name="user"/>, who must be the account the creation options
    /// were made for and may sign in (not locked). Nothing is stored: the flow stores the passkey with <see cref="StoreAsync"/>
    /// in its own transaction, once its own checks have passed. Every failure is <see cref="PasskeyHandlers.NotAdded"/>.
    /// </summary>
    public async Task<Result<UserPasskeyInfo>> VerifyAttestationAsync(string credentialJson, User user, string ceremony)
    {
        ArgumentNullException.ThrowIfNull(user);
        PasskeyAttestationResult attestation;
        try
        {
            attestation = await signIn.PerformPasskeyAttestationAsync(credentialJson);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogInformation(ex, "{Ceremony} without a pending challenge", ceremony);
            return PasskeyHandlers.NotAdded;
        }

        if (!attestation.Succeeded || attestation.UserEntity.Id != user.Id.ToString())
        {
            logger.LogInformation("{Ceremony} failed: {Reason}", ceremony, attestation.Failure?.Message);
            return PasskeyHandlers.NotAdded;
        }

        if (!await signIn.CanSignInAsync(user))
        {
            logger.LogInformation("{Ceremony} failed: {Reason}", ceremony, "the account cannot sign in");
            return PasskeyHandlers.NotAdded;
        }

        return attestation.Passkey;
    }

    /// <summary>
    /// Stores a passkey verified by <see cref="VerifyAttestationAsync"/> under <paramref name="name"/>, in the caller's transaction.
    /// <paramref name="addedInProvingSession"/>: the session adding it is a passkey session whose passkey proves an address change
    /// (<see cref="EmailChangeRules.PasskeyProves"/>, owner 2026-12-14), so this passkey proves it at once.
    /// </summary>
    public async Task<Result<Unit>> StoreAsync(User user, UserPasskeyInfo passkey, string name, bool addedInProvingSession = false)
    {
        ArgumentNullException.ThrowIfNull(passkey);
        passkey.Name = name;
        if (!(await users.AddOrUpdatePasskeyAsync(user, passkey)).Succeeded)
        {
            return PasskeyHandlers.NotAdded;
        }

        if (addedInProvingSession)
        {
            await db.Set<IdentityUserPasskey<Guid>>()
                .Where(k => k.UserId == user.Id && k.CredentialId == passkey.CredentialId)
                .ExecuteUpdateAsync(s => s.SetProperty(k => EF.Property<bool>(k, IdentityDb.PasskeyAddedInProvingSession), true));
        }

        return Result.Ok();
    }
}
