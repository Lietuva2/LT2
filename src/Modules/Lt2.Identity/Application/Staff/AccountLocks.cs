using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Identity.Application.Staff;

/// <summary>
/// Design 8.3, the full lock of an account: while an administrator's lock stands no sign-in works. Signing in asks
/// <see cref="LockAwareSignInManager.CanSignInAsync"/>, which asks here; a place that decides before it reaches that check (sending
/// a sign-in code or a take-over link, a typed code before it is used up, the trial's sign-in at registration) asks here itself,
/// so the answers stay those of an unknown address (no code sent, the ordinary invalid-code and invalid-passkey answers) and
/// nothing tells whether an address is registered or locked.
/// </summary>
internal static class AccountLocks
{
    /// <summary>The same rule for a profile already read.</summary>
    public static bool IsLocked(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.LockedAt is not null;
    }

    public static Task<bool> IsLockedAsync(IdentityDb db, Guid userId, CancellationToken cancellationToken) =>
        db.Profiles.AsNoTracking().AnyAsync(p => p.UserId == userId && p.LockedAt != null, cancellationToken);
}
