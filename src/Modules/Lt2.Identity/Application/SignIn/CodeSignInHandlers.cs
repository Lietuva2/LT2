using System.Security.Claims;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Identity.Application.SignIn;

/// <summary>
/// Requests a sign-in code. Succeeds whether or not the address is registered, so the answer never tells; the one refusal is the
/// proof of work's (design 6.4), checked first, before the address is looked at. An unknown address goes through the same reads,
/// locks and update as a registered one (<see cref="SignInCodeIssuer.IssueToNobodyAsync"/>), so the time it takes does not tell
/// either.
/// </summary>
internal sealed class RequestCodeHandler(IdentityDb db, SignInCodeIssuer codes, BotCheck botCheck)
{
    public async Task<Result<Unit>> HandleAsync(string email, string? solution, CancellationToken cancellationToken)
    {
        if (await botCheck.CheckAsync(solution, cancellationToken) is { } notChecked)
        {
            return notChecked;
        }

        var normalized = EmailAddress.Normalize(email);
        if (normalized is null)
        {
            return Result.Ok();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await db.Profiles.AsNoTracking()
            .Where(p => p.NormalizedEmail == normalized)
            .Join(db.Users.AsNoTracking(), p => p.UserId, u => u.Id, (_, u) => u)
            .FirstOrDefaultAsync(cancellationToken);
        if (user is not null)
        {
            await codes.IssueAsync(user, transaction, cancellationToken);
        }
        else
        {
            await codes.IssueToNobodyAsync(transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }
}

/// <summary>
/// Using one of an account's emailed codes (design 6.2, 8.20.2): signing in, and proving the address in use before the address
/// changes. A browser tries the newest code any browser may use and, when it is known to the account, the newest code it asked
/// for itself; a known browser's code is never tried from elsewhere, so guesses there cannot use it up. A wrong code counts as an
/// attempt against each code it was tried against; the right one is used up atomically, so of two requests with it only one goes on.
/// </summary>
internal static class SignInCodeUse
{
    public static async Task<bool> ConsumeAsync(IdentityDb db, KnownBrowsers browsers, Guid userId, string code, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The codes are read, compared and counted under the account's lock, in one transaction, so parallel requests are
        // compared one after another and each sees the attempts counted before it (design 6.2, five attempts; 6.8).
        await using var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        await IdentityLocks.SignInCodesAsync(db, userId, cancellationToken);
        var used = await CompareAsync(db, browsers, userId, code, now, cancellationToken);
        if (own is not null)
        {
            await own.CommitAsync(cancellationToken);
        }

        return used;
    }

    private static async Task<bool> CompareAsync(IdentityDb db, KnownBrowsers browsers, Guid userId, string code, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var browser = await browsers.RecognisedAsync(userId, cancellationToken);
        var open = await db.SignInCodes.AsNoTracking()
            .Where(c => c.UserId == userId && c.ConsumedAt == null)
            .ToListAsync(cancellationToken);
        var tried = KnownBrowserRules.CodesToTry(open, browser);
        var current = tried.FirstOrDefault(c => SignInCodeRules.Check(c, code, now) == CodeCheck.Valid);
        if (current is null)
        {
            // Run whether or not a code was tried, so a wrong code takes the same statements for an address with an open code, one
            // without and one no account has.
            var mismatched = tried.Where(c => SignInCodeRules.Check(c, code, now) == CodeCheck.Mismatch).Select(c => c.Id).ToList();
            await db.SignInCodes
                .Where(c => mismatched.Contains(c.Id) && c.FailedAttempts < SignInCodeRules.MaxAttempts)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.FailedAttempts, c => c.FailedAttempts + 1), cancellationToken);
            return false;
        }

        var consumed = await db.SignInCodes
            .Where(c => c.Id == current.Id && c.ConsumedAt == null && c.FailedAttempts < SignInCodeRules.MaxAttempts)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, now), cancellationToken);
        return consumed == 1;
    }
}

/// <summary>
/// Signs in with the emailed code. Every failure (unknown address, wrong, expired, used or exhausted code) gives the
/// same error. The first successful code confirms the email address; a pending account then completes its registration.
/// </summary>
internal sealed class CodeSignInHandler(
    IdentityDb db,
    UserManager<User> users,
    SignInManager<User> signIn,
    KnownBrowsers browsers,
    TimeProvider clock)
{
    internal static readonly Error InvalidCode = Error.Validation("auth.code-invalid", "code");

    public async Task<Result<SignInOutcome>> HandleAsync(string email, string code, CancellationToken cancellationToken)
    {
        var normalized = EmailAddress.Normalize(email);
        if (normalized is null)
        {
            return InvalidCode;
        }

        // An unknown address, and a locked account (design 8.3: its code is refused as any wrong code is, and a code asked for
        // before the lock is not spent by a guess), try the code against an id no account has: the same statements run, so the
        // time the refusal takes does not tell whether the address is registered.
        var profile = await db.Profiles.FirstOrDefaultAsync(p => p.NormalizedEmail == normalized, cancellationToken);
        var refused = profile is null || Staff.AccountLocks.IsLocked(profile);
        var tryFor = refused ? Ids.New(clock) : profile!.UserId;
        var used = await SignInCodeUse.ConsumeAsync(db, browsers, tryFor, code, clock.GetUtcNow(), cancellationToken);
        if (profile is null || refused || !used)
        {
            return InvalidCode;
        }

        var user = await users.FindByIdAsync(profile.UserId.ToString());
        if (user is null || !await signIn.CanSignInAsync(user))
        {
            return InvalidCode;
        }

        // The first correct code proves the address. A pending account stays pending: the member role comes with the
        // completed registration (design 6.2).
        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            profile.VerificationLevel = VerificationLevels.Email;
            await users.UpdateAsync(user);
            await db.SaveChangesAsync(cancellationToken);
        }

        // A new session under a new key, whichever account the browser held before (design 6.2): never a silent switch.
        var changed = await SessionSignIn.SignInAsync(signIn, user, AuthenticationMethods.EmailCode);

        // Design 8.20.2: a member's browser becomes known, or is renewed; a pending account's waits for its completion.
        await browsers.RememberAsync(user.Id, cancellationToken);
        return new SignInOutcome(changed);
    }
}
