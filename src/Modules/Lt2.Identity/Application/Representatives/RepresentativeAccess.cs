using System.Security.Claims;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Identity.Application.Representatives;

/// <summary>
/// The current session as the rules of speaking for an organisation see it (design 6.2; <see cref="RepresentativeRules"/>), read from
/// the database per request as the staff's and the MPs' are (<see cref="SessionFactsReader"/>). Which account represents an
/// organisation is the Appeals module's to say (<see cref="IOrganisationRoles"/>), asked only while the requirement holds.
/// </summary>
internal sealed class RepresentativeAccess(
    IDbContextFactory<IdentityDb> contexts, SessionFactsReader facts, ISettings settings, IOrganisationRoles organisations, TimeProvider clock) : IRepresentatives
{
    public static readonly Error PasskeyRequired = Error.Forbidden(RepresentativeCodes.PasskeyRequired);

    public async Task<RepresentativeStanding> StandingAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var (inForce, from) = await RequirementAsync(cancellationToken);
        var read = from is null ? null : await facts.ForAsync(user, cancellationToken);
        var confirmed = read?.PersonConfirmed == true;
        var passkeySession = PasskeySession(read);
        return new RepresentativeStanding(RepresentativeRules.Refusal(inForce, confirmed, passkeySession), from, inForce);
    }

    /// <summary>Whether this session may change the account's passkeys, as far as representing an organisation goes.</summary>
    public async Task<PasskeyChange> PasskeyChangeAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var (inForce, _) = await RequirementAsync(cancellationToken);
        if (!inForce || await facts.ForAsync(user, cancellationToken) is not { HasPasskey: true } read || PasskeySession(read)
            || !await organisations.RepresentsAsync(read.UserId, cancellationToken))
        {
            return PasskeyChange.Free;
        }

        return RepresentativeRules.PasskeyChange(true, true, true, false, await ProvenAsync(read, cancellationToken));
    }

    private async Task<bool> ProvenAsync(SessionFacts read, CancellationToken cancellationToken)
    {
        if (read.Session is not { } session)
        {
            return false;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await Proofs(db, read.UserId, session.Id, clock.GetUtcNow()).AnyAsync(cancellationToken);
    }

    /// <summary>The session's proofs that the account's person is here, still good.</summary>
    public static IQueryable<PersonConfirmationAttempt> Proofs(IdentityDb db, Guid userId, Guid sessionId, DateTimeOffset now)
    {
        var since = now - RepresentativeRules.ProofLifetime;
        return db.PersonConfirmationAttempts.Where(a => a.UserId == userId && a.SessionId == sessionId && a.ProvenAt > since);
    }

    private static bool PasskeySession(SessionFacts? read) => read is { Session: not null, SessionPasskeyOnAccount: true };

    private async Task<(bool InForce, DateOnly? From)> RequirementAsync(CancellationToken cancellationToken)
    {
        var from = await settings.GetAsync(SettingKeys.IdentityRepresentativesFrom, cancellationToken);
        if (SettingKeys.DateOf(from) is not { } day || !await settings.GetAsync(SettingKeys.IdentityEnabled, cancellationToken))
        {
            return (false, null);
        }

        return (RepresentativeRules.InForce(true, from, VilniusTime.DateOf(clock.GetUtcNow())), day);
    }
}
