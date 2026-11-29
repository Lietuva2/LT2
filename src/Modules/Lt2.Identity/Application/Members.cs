using System.Security.Claims;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Identity.Application;

/// <summary>
/// A member is an account whose registration is complete (design 6.2: <see cref="Profile.RegisteredAt"/> set); a pending
/// account is not one. The one definition of the check in a query.
/// </summary>
internal static class Members
{
    /// <summary>The profiles of members: completed registrations, not pending accounts.</summary>
    public static IQueryable<Profile> Registered(this IQueryable<Profile> profiles) =>
        profiles.Where(p => p.RegisteredAt != null);

    /// <summary>Whether the account is a member.</summary>
    public static Task<bool> IsMemberAsync(IdentityDb db, Guid userId, CancellationToken cancellationToken) =>
        db.Profiles.AsNoTracking().Registered().AnyAsync(p => p.UserId == userId, cancellationToken);

    /// <summary>The signed-in account's id when it is a member, or null (signed out, pending or gone).</summary>
    public static async Task<Guid?> SignedInMemberAsync(IdentityDb db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        principal.UserId() is { } userId && await IsMemberAsync(db, userId, cancellationToken) ? userId : null;
}
