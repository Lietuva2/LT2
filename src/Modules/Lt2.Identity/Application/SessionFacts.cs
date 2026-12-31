using System.Security.Claims;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Identity.Application;

/// <summary>The columns of the current session row the staff and MP rules use; never its ticket.</summary>
internal sealed record SessionKeys(Guid Id, byte[]? PasskeyId, DateTimeOffset? PasskeyConfirmedAt);

/// <summary>
/// What the staff rules (design 6.2) and an MP's link (design 8.5.4) need to know about the signed-in account and this
/// session, read in one statement.
/// </summary>
/// <param name="HasProfile">The account exists (its profile row is made with it).</param>
/// <param name="Session">This session's row, while it has not ended or expired; null otherwise.</param>
/// <param name="SessionPasskeyOnAccount">The session was signed in with a passkey that is still on the account.</param>
/// <param name="SessionPasskeyProves">That passkey proves an address change (<see cref="EmailChangeRules.PasskeyProves"/>).</param>
/// <param name="Link">The account's open link to an MP, or null.</param>
/// <param name="PersonConfirmed">The account's person is confirmed (design 6.2).</param>
/// <param name="HasPasskey">The account has a passkey, whichever this session was signed in with.</param>
/// <param name="ActivatedRoles">Roles granted to the account whose activation code was used (whatever the staff passkey).</param>
/// <param name="Registered">The account is a member's, its registration completed.</param>
/// <param name="TermsVersion">The newest version of the terms of use the account accepted, or null (design 8.22.2).</param>
/// <param name="Name">What the person is called on their own pages: the display name, or the address while there is none (design 8.21).</param>
internal sealed record SessionFacts(
    Guid UserId,
    bool HasProfile,
    byte[]? StaffPasskeyId,
    SessionKeys? Session,
    bool SessionPasskeyOnAccount,
    bool SessionPasskeyProves,
    PoliticianLink? Link,
    bool PersonConfirmed,
    bool HasPasskey,
    IReadOnlyList<string> ActivatedRoles,
    bool Registered,
    string? TermsVersion,
    string? Name);

/// <summary>
/// Reads <see cref="SessionFacts"/> from the database, once per request: the
/// authorization handler, the moderators' actions, the fresh-confirmation check and the account all ask, often at the same
/// time while a page's components render, and share one read through <see cref="SessionStateMemo"/>. Each read takes a
/// context of its own, so no two callers share one. Any write to the Identity schema in the request forgets the memo
/// (<see cref="SessionStateWrites"/>), so a read after a sign-in, a confirmation, an activation, a sign-out, a lock or a
/// change of roles, passkeys or links sees the database again; the next request always reads afresh.
/// </summary>
internal sealed class SessionFactsReader(IDbContextFactory<IdentityDb> contexts, SessionStateMemo memo, TimeProvider clock)
{
    public Task<SessionFacts?> ForAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        if (principal.UserId() is not { } userId)
        {
            return Task.FromResult<SessionFacts?>(null);
        }

        var sessionId = Guid.TryParse(principal.FindFirstValue(SessionTicketStore.SessionIdClaim), out var id) ? id : (Guid?)null;
        return memo.GetAsync((userId, sessionId), token => ReadAsync(userId, sessionId, token), cancellationToken);
    }

    private async Task<SessionFacts?> ReadAsync(Guid userId, Guid? sessionId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var sessions = db.Sessions.Where(s => sessionId != null && s.Id == sessionId && s.UserId == userId && s.ExpiresAt > now);
        var terms = Consents.TermsHandlers.AcceptedVersion(db.Consents, userId);
        var row = await db.Profiles.AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => new
            {
                p.StaffPasskeyId,
                Session = sessions.Select(s => new { s.Id, s.PasskeyId, s.PasskeyConfirmedAt }).FirstOrDefault(),
                Passkey = sessions
                    .SelectMany(s => db.Set<IdentityUserPasskey<Guid>>().Where(k => s.PasskeyId != null && k.UserId == userId && k.CredentialId == s.PasskeyId))
                    .Select(k => new { k.Data.CreatedAt, Proving = EF.Property<bool>(k, IdentityDb.PasskeyAddedInProvingSession) })
                    .FirstOrDefault(),
                Link = db.PoliticianLinks.Where(l => l.UserId == userId && l.EndedAt == null).FirstOrDefault(),
                Confirmed = db.PersonConfirmations.Any(c => c.UserId == userId),
                HasPasskey = db.Set<IdentityUserPasskey<Guid>>().Any(k => k.UserId == userId),
                Roles = (from ur in db.UserRoles
                         join r in db.Roles on ur.RoleId equals r.Id
                         where ur.UserId == userId
                             && db.RoleActivations.Any(a => a.UserId == userId && a.UsedAt != null && a.Role == r.Name)
                         select r.Name!).ToList(),
                Registered = p.RegisteredAt != null,
                TermsVersion = terms.FirstOrDefault(),
                Name = p.DisplayName ?? db.Users.Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefault(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null
            ? new SessionFacts(userId, false, null, null, false, false, null, false, false, [], false, null, null)
            : new SessionFacts(
                userId,
                true,
                row.StaffPasskeyId,
                row.Session is { } s ? new SessionKeys(s.Id, s.PasskeyId, s.PasskeyConfirmedAt) : null,
                row.Passkey is not null,
                row.Passkey is { } k && EmailChangeRules.PasskeyProves(k.Proving, k.CreatedAt, now),
                row.Link,
                row.Confirmed,
                row.HasPasskey,
                row.Roles,
                row.Registered,
                row.TermsVersion,
                row.Name);
    }
}
