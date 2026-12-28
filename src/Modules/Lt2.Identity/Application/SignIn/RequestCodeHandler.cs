using Lt2.Identity.Application.Register;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lt2.Identity.Application.SignIn;

/// <summary>
/// The one request of signing in and registering (design 6.2): an address, and a code emailed to it whatever it is.
/// <list type="bullet">
/// <item>an address with a completed account gets a sign-in code; nothing else about it changes;</item>
/// <item>a new address gets a <em>pending</em> account: the normalised address and, when a link brought one that works, the
/// invitation code; no name, no declaration, no role;</item>
/// <item>an address still pending keeps its account, and a working code that came with this request replaces the one it holds.</item>
/// </list>
/// The answer is the same in every case and never says which it was. An invitation code that is missing or does not work is not
/// refused here: the registration's completion asks for it once the address is proven (<see cref="CompleteRegistrationHandler"/>),
/// so the form need not ask everyone for a code only a new member needs. The proof of work (design 6.4) is checked before
/// anything else, and an office invitation (design 8.5.3) that does not work is refused before the address is looked at.
/// A pending account at an MP's official address whose profile nobody has taken over gets the take-over link in place of the
/// code (design 8.5.2, <see cref="Politicians.RegistrationTakeoverLinks"/>), once it may register: while registering needs an
/// invitation, only with one.
/// On a trial site without email (<see cref="RegistrationWithoutEmail"/>) a new address, or a pending one never proven, gets no
/// code: it is signed in at once and goes on to complete the registration. An address with a completed account, or one already
/// proven, is answered as above, so nobody gets into an account by typing its address.
/// </summary>
internal sealed class RequestCodeHandler(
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
    private static readonly CodeRequestOutcome CodeSent = new(SignedIn: false, AccountChanged: false);

    public async Task<Result<CodeRequestOutcome>> HandleAsync(CodeRequest request, CancellationToken cancellationToken)
    {
        // The proof of work first (design 6.4): before anything about the address, so a refusal never depends on it.
        if (await botCheck.CheckAsync(request.BotCheck, cancellationToken) is { } notChecked)
        {
            return notChecked;
        }

        var normalized = EmailAddress.Normalize(request.Email);
        if (normalized is null)
        {
            return Error.Validation("email.invalid", "email");
        }

        if (DisposableDomains.Contains(normalized))
        {
            return Error.Validation("email.disposable", "email");
        }

        // The invitation is looked up before the address, so nothing about it depends on the address.
        var now = clock.GetUtcNow();
        var needsInvitation = await settings.GetAsync(SettingKeys.RegistrationRequiresInvitation, cancellationToken);
        var officeInvitation = !string.IsNullOrWhiteSpace(request.OfficeInvitation);
        if (needsInvitation && officeInvitation
            && await OfficeInvitationGate.CheckAsync(db, request.OfficeInvitation, now, cancellationToken) is null)
        {
            // Design 8.5.3: not kept on the pending account; the office page sends it again when the registration is completed.
            return Error.Validation("invitation.invalid", "invitationCode");
        }

        var (invited, invitationCode) = await InvitationAsync(request.InvitationCode, now, cancellationToken);

        // Who may register now: the take-over link goes only to them (design 8.5.1, 8.5.2).
        var mayRegister = !needsInvitation || invited || officeInvitation
            || await OfficialAddressGate.LetsThroughAsync(settings, mps, request.Email, cancellationToken);

        // The trial switch (design 6.2) is not for an office invitation, nor for an MP's official address, which always gets its email.
        var signInNow = withoutEmail.On && !officeInvitation && await mps.OfficialAddressOwnerAsync(request.Email, cancellationToken) is null;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var existing = await db.Profiles.FirstOrDefaultAsync(p => p.NormalizedEmail == normalized, cancellationToken);
        if (existing is not null)
        {
            if (existing.IsPending && invited)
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
                await SendAsync(existingUser, existing.IsPending && (mayRegister || existing.InvitationCode is not null), transaction, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return CodeSent;
        }

        var user = new User { Id = Ids.New(clock), Email = request.Email.Trim(), EmailConfirmed = false };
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
                InvitationCode = invitationCode,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken);

            if (signInNow)
            {
                await transaction.CommitAsync(cancellationToken);
                return await SignInAsync(user);
            }

            await SendAsync(user, mayRegister, transaction, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return CodeSent;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent request for the same address won; answer as for an existing account.
            await transaction.RollbackAsync(cancellationToken);
            return CodeSent;
        }
    }

    /// <summary>
    /// Whether a link's invitation code works now, and the code the pending account holds until the registration is completed.
    /// Case, dashes and spaces do not matter. An organisation's code is never written to the account (design 8.14.14, stage B):
    /// the browser sends it again on completion, so no row ever ties this address to the organisation.
    /// </summary>
    private async Task<(bool Works, string? Held)> InvitationAsync(string? code, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return (false, null);
        }

        var lookup = InvitationRules.Lookup(code);
        var invitation = await db.Invitations.AsNoTracking().FirstOrDefaultAsync(i => i.Lookup == lookup, cancellationToken);
        return invitation is not null
            && InvitationRules.Usable(invitation, await Invitations.InvitationHandlers.LimitAsync(settings, invitation.Kind, cancellationToken), now)
            ? (true, InvitationRules.HeldWhilePending(invitation.Kind, invitation.Code))
            : (false, null);
    }

    /// <summary>
    /// The email: for a pending account that may register, at an MP's official address whose profile is free, the take-over link in
    /// place of the code (design 8.5.2); otherwise the sign-in code. The answer is the same either way.
    /// </summary>
    private async Task SendAsync(User user, bool registering, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, CancellationToken cancellationToken)
    {
        if (await takeoverLinks.TryIssueAsync(user, registering, transaction, cancellationToken))
        {
            return;
        }

        await codes.IssueAsync(user, transaction, cancellationToken);
    }

    /// <summary>
    /// The trial's sign-in of a new address (design 6.2): a new session under a new key, as after a code, whichever account the
    /// browser held before. The address stays unproven (<c>none</c>); a code typed later proves it as usual.
    /// </summary>
    private async Task<Result<CodeRequestOutcome>> SignInAsync(User user)
    {
        var changed = await SessionSignIn.SignInAsync(signIn, user, AuthenticationMethods.EmailCode);
        return new CodeRequestOutcome(SignedIn: true, AccountChanged: changed);
    }
}
