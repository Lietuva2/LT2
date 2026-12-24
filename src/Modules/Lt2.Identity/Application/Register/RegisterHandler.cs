using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lt2.Identity.Application.Register;

/// <summary>
/// Registration by email and invitation code (design 6.2). It creates a <em>pending</em> account: the normalised address
/// and the invitation code entered, no name, no declaration, no role. The invitation use is counted only when the
/// registration is completed, so addresses nobody confirms cannot use invitations up.
/// The proof of work (design 6.4) is checked before anything else. The response is the same in every case, and a sign-in code is emailed in every case:
/// <list type="bullet">
/// <item>a new address gets a pending account;</item>
/// <item>an address that is still pending keeps its account, and the invitation code it holds is replaced;</item>
/// <item>an address with a completed account is not changed; what was typed is discarded.</item>
/// </list>
/// A pending account at an MP's official address whose profile nobody has taken over gets the take-over link in place of the
/// code (design 8.5.2, <see cref="Politicians.RegistrationTakeoverLinks"/>).
/// On a trial site without email (<see cref="RegistrationWithoutEmail"/>) a new address with a working invitation code (any
/// new address while registering needs none), or a pending one whose address was never proven, gets no code: it is signed in at once and goes on to complete the registration.
/// An address with a completed account, or one already proven, is answered as above, so nobody gets into an account by typing
/// its address.
/// </summary>
internal sealed class RegisterHandler(
    IdentityDb db,
    UserManager<User> users,
    SignInCodeIssuer codes,
    Politicians.RegistrationTakeoverLinks takeoverLinks,
    ISettings settings,
    IMpDirectory mps,
    BotCheck botCheck,
    RegistrationWithoutEmail withoutEmail,
    SignInManager<User> signIn,
    TimeProvider clock)
{
    private static readonly RegistrationOutcome CodeSent = new(SignedIn: false, AccountChanged: false);

    public async Task<Result<RegistrationOutcome>> HandleAsync(Registration registration, CancellationToken cancellationToken)
    {
        // The proof of work first (design 6.4): before anything about the address, so a refusal never depends on it.
        if (await botCheck.CheckAsync(registration.BotCheck, cancellationToken) is { } notChecked)
        {
            return notChecked;
        }

        var normalized = EmailAddress.Normalize(registration.Email);
        if (normalized is null)
        {
            return Error.Validation("email.invalid", "email");
        }

        if (DisposableDomains.Contains(normalized))
        {
            return Error.Validation("email.disposable", "email");
        }

        // The invitation is checked before the address is looked up, so the answer never depends on the address.
        var now = clock.GetUtcNow();
        string? invitationCode = null;
        var invited = false;
        var needsInvitation = await settings.GetAsync(SettingKeys.RegistrationRequiresInvitation, cancellationToken);
        if (!string.IsNullOrWhiteSpace(registration.InvitationCode))
        {
            // Case, dashes and spaces do not matter (design 6.2). One answer for every code that does not work.
            var lookup = InvitationRules.Lookup(registration.InvitationCode);
            var invitation = await db.Invitations.AsNoTracking().FirstOrDefaultAsync(i => i.Lookup == lookup, cancellationToken);
            if (invitation is not null
                && InvitationRules.Usable(invitation, await Invitations.InvitationHandlers.LimitAsync(settings, invitation.Kind, cancellationToken), now))
            {
                // An organisation's code is not written to the pending account (design 8.14.14, stage B): the browser sends it
                // again when the registration is completed, so no row ever ties this address to the organisation.
                invitationCode = InvitationRules.HeldWhilePending(invitation.Kind, invitation.Code);
                invited = true;
            }
            else if (needsInvitation)
            {
                return Error.Validation("invitation.invalid", "invitationCode");
            }

            // Where no invitation is needed, a link's code that no longer works changes nothing: the form has no field to mend it in.
        }
        else if (needsInvitation
            && !await OfficialAddressGate.LetsThroughAsync(settings, mps, registration.Email, cancellationToken))
        {
            // Design 8.5.3 (owner, 2026-11-17): an MP office member's invitation in place of an invitation code. Not kept on the
            // pending account: the office page sends it again when the registration is completed.
            if (string.IsNullOrWhiteSpace(registration.OfficeInvitation))
            {
                return Error.Validation("invitation.required", "invitationCode");
            }

            if (await OfficeInvitationGate.CheckAsync(db, registration.OfficeInvitation, now, cancellationToken) is null)
            {
                return Error.Validation("invitation.invalid", "invitationCode");
            }
        }

        // The trial switch (design 6.2) covers registrations by invitation code, and every registration while none is needed (a code
        // emailed there reaches nobody): not an office invitation, not an MP's address.
        // An MP's official address always gets its email (design 8.5.2: the take-over link), whatever else was typed.
        var allowed = invited || (!needsInvitation && string.IsNullOrWhiteSpace(registration.OfficeInvitation));
        var signInNow = withoutEmail.On && allowed && await mps.OfficialAddressOwnerAsync(registration.Email, cancellationToken) is null;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var existing = await db.Profiles.FirstOrDefaultAsync(p => p.NormalizedEmail == normalized, cancellationToken);
        if (existing is not null)
        {
            if (existing.IsPending)
            {
                existing.InvitationCode = invitationCode;
                await db.SaveChangesAsync(cancellationToken);
            }

            var existingUser = await users.FindByIdAsync(existing.UserId.ToString());
            if (signInNow && existing.IsPending && existingUser is { EmailConfirmed: false } && !Staff.AccountLocks.IsLocked(existing))
            {
                await transaction.CommitAsync(cancellationToken);
                return await SignInAsync(existingUser);
            }

            if (existingUser is not null)
            {
                await SendAsync(existingUser, existing.IsPending, transaction, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return CodeSent;
        }

        var user = new User { Id = Ids.New(clock), Email = registration.Email.Trim(), EmailConfirmed = false };
        user.UserName = user.Id.ToString("N");
        try
        {
            var created = await users.CreateAsync(user);
            if (!created.Succeeded)
            {
                throw new InvalidOperationException(
                    "Creating the account failed: " + string.Join(", ", created.Errors.Select(e => e.Code)));
            }

            db.Profiles.Add(new Profile
            {
                UserId = user.Id,
                NormalizedEmail = normalized,
                VerificationLevel = VerificationLevels.None,
                InvitationCode = invitationCode,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken);

            if (signInNow)
            {
                await transaction.CommitAsync(cancellationToken);
                return await SignInAsync(user);
            }

            await SendAsync(user, pending: true, transaction, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return CodeSent;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent registration of the same address won; answer as for an existing account.
            await transaction.RollbackAsync(cancellationToken);
            return CodeSent;
        }
    }

    /// <summary>
    /// The registration's email: for a pending account at an MP's official address whose profile is free, the take-over link in
    /// place of the code (design 8.5.2); otherwise the sign-in code. The answer is the same either way.
    /// </summary>
    private async Task SendAsync(User user, bool pending, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, CancellationToken cancellationToken)
    {
        if (await takeoverLinks.TryIssueAsync(user, pending, transaction, cancellationToken))
        {
            return;
        }

        await codes.IssueAsync(user, transaction, cancellationToken);
    }

    /// <summary>
    /// The trial's sign-in at registration (design 6.2): a new session under a new key, as after a code, whichever account the
    /// browser held before. The address stays unproven (<c>none</c>); a code typed later proves it as usual.
    /// </summary>
    private async Task<Result<RegistrationOutcome>> SignInAsync(User user)
    {
        var changed = await SessionSignIn.SignInAsync(signIn, user, AuthenticationMethods.EmailCode);
        return new RegistrationOutcome(SignedIn: true, AccountChanged: changed);
    }
}
