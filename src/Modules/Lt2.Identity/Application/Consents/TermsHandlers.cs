using System.Security.Claims;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Identity.Application.Consents;

/// <summary>
/// The terms of use (design 8.22.2): a member's accepted version is a consent of kind <c>terms</c> with its text version. A
/// member whose newest accepted version is behind the one in force (or who never accepted, an account older than the terms)
/// must accept before writing; <see cref="TermsOfUse.NeedsAcceptance"/> is the rule. A context of its own per operation: every
/// request asks whether the terms are behind (<c>TermsGate</c>), and pages ask while their other components read.
/// </summary>
internal sealed class TermsHandlers(IDbContextFactory<IdentityDb> contexts, TimeProvider clock)
{
    public async Task<Result<Unit>> AcceptAsync(ClaimsPrincipal principal, string textVersion, CancellationToken cancellationToken)
    {
        if (principal.UserId() is not { } userId)
        {
            return Error.Unauthorized("auth.required");
        }

        if (textVersion != TermsOfUse.Version)
        {
            // The page showed another version: the person must see the text in force.
            return Error.Conflict("terms.outdated");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var profile = await db.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (profile is null)
        {
            return Error.Unauthorized("auth.required");
        }

        // A pending account accepts the terms with the rest of its registration (design 6.2, 8.22.2).
        if (profile.IsPending)
        {
            return Error.Conflict("registration.pending");
        }

        if (!TermsOfUse.NeedsAcceptance(await AcceptedVersionAsync(db, userId, cancellationToken)))
        {
            return Result.Ok();
        }

        db.Consents.Add(Given(userId, clock));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }

    /// <summary>Whether the account is a member who must accept the terms in force first; false for a pending or unknown account.</summary>
    public async Task<bool> RequiredAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        if (principal.UserId() is not { } userId)
        {
            return false;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await RequiredAsync(db, userId, cancellationToken);
    }

    /// <summary>
    /// The same question in one statement (it runs for every write of a signed-in session): the member's profile with the newest
    /// version they accepted, or no row for a pending or unknown account.
    /// </summary>
    public static async Task<bool> RequiredAsync(IdentityDb db, Guid userId, CancellationToken cancellationToken)
    {
        var accepted = AcceptedVersion(db.Consents.AsNoTracking(), userId);
        var member = await db.Profiles.AsNoTracking().Registered()
            .Where(p => p.UserId == userId)
            .Select(p => new { Version = accepted.FirstOrDefault() })
            .FirstOrDefaultAsync(cancellationToken);
        return Required(member is not null, member?.Version);
    }

    /// <summary>
    /// The rule: a member (not a pending account) whose newest accepted version is behind the one in force, or who never accepted
    /// (<see cref="TermsOfUse.NeedsAcceptance"/>), must accept before writing.
    /// </summary>
    public static bool Required(bool member, string? acceptedVersion) => member && TermsOfUse.NeedsAcceptance(acceptedVersion);

    /// <summary>The consent row for the version in force, given now.</summary>
    public static Consent Given(Guid userId, TimeProvider clock) => new()
    {
        Id = Ids.New(clock),
        UserId = userId,
        Kind = ConsentKinds.Terms,
        TextVersion = TermsOfUse.Version,
        GivenAt = clock.GetUtcNow(),
    };

    /// <summary>The newest version the account accepted and did not withdraw, or null.</summary>
    private static Task<string?> AcceptedVersionAsync(IdentityDb db, Guid userId, CancellationToken cancellationToken) =>
        AcceptedVersion(db.Consents.AsNoTracking(), userId).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The versions the account accepted and did not withdraw, newest first, as a query (the first is the one that counts).</summary>
    internal static IQueryable<string?> AcceptedVersion(IQueryable<Consent> consents, Guid userId) =>
        consents
            .Where(c => c.UserId == userId && c.Kind == ConsentKinds.Terms && c.WithdrawnAt == null)
            .OrderByDescending(c => c.TextVersion)
            .Select(c => (string?)c.TextVersion);
}
