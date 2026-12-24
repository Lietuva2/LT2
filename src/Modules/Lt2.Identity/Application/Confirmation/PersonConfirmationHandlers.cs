using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Lt2.Identity.Application.Staff;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.IdentityModel.Tokens;

namespace Lt2.Identity.Application.Confirmation;

/// <summary>
/// <see cref="IIdentityConfirmation"/> (design 6.2). Two steps around the provider's page: a start that ties a random state to the
/// account and its session, and a completion that uses it once, asks the provider who came back, and keeps only a keyed hash of the
/// personal code. The mark, the level, the audit entry and what the counts of confirmed persons need
/// (<see cref="IConfirmedPersons"/>) are written in one transaction. An administrator who saw the person's document confirms by
/// hand with the same writes (<see cref="WriteAsync"/>). Audited without a detail; a context of its own per operation.
/// </summary>
internal sealed class PersonConfirmationHandlers(
    IDbContextFactory<IdentityDb> contexts, IPersonProvider provider, PersonKeys keys, IConfirmedPersons counts, AccountEvents events, ISettings settings, TimeProvider clock)
    : IIdentityConfirmation
{
    private static readonly Error Unauthorized = Error.Unauthorized("auth.required");

    public async Task<Result<IdentityConfirmation>> MineAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (user.UserId() is not { } userId)
        {
            return Unauthorized;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var mine = await db.PersonConfirmations.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken);
        return new IdentityConfirmation(await IsOfferedAsync(cancellationToken), mine?.ConfirmedAt, provider.IsInvented, mine?.ByAdministrator ?? false);
    }

    public async Task<Result<Uri>> StartAsync(ClaimsPrincipal user, string returnAddress, CancellationToken cancellationToken)
    {
        if (user.UserId() is not { } userId || SessionOf(user) is not { } sessionId)
        {
            return Unauthorized;
        }

        if (!await IsOfferedAsync(cancellationToken))
        {
            return PersonErrors.Unavailable;
        }

        var perAccount = await settings.GetAsync(SettingKeys.IdentityStartsPerAccount, cancellationToken);
        var perDay = await settings.GetAsync(SettingKeys.IdentityStartsPerDay, cancellationToken);
        var state = Random();
        var nonce = Random();
        var verifier = Random();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            if (await db.PersonConfirmations.AnyAsync(c => c.UserId == userId, cancellationToken))
            {
                return PersonErrors.ConfirmedAlready;
            }

            // Both limits are counted under one lock, so parallel requests cannot pass them together (design 6.8).
            await IdentityLocks.ConfirmationStartsAsync(db, cancellationToken);
            var now = clock.GetUtcNow();
            var dayAgo = now - TimeSpan.FromDays(1);
            var all = await db.PersonConfirmationAttempts.CountAsync(a => a.CreatedAt > dayAgo, cancellationToken);
            var mine = await db.PersonConfirmationAttempts.CountAsync(a => a.UserId == userId && a.CreatedAt > dayAgo, cancellationToken);
            if (!PersonConfirmationRules.MayStart(mine, all, perAccount, perDay))
            {
                return PersonErrors.Limit;
            }

            db.PersonConfirmationAttempts.Add(new PersonConfirmationAttempt
            {
                Id = Ids.New(clock),
                UserId = userId,
                SessionId = sessionId,
                StateHash = Sha256(state),
                Nonce = nonce,
                CodeVerifier = verifier,
                CreatedAt = now,
                ExpiresAt = now + PersonConfirmationRules.Lifetime,
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await provider.AddressAsync(new PersonRequest(returnAddress, state, nonce, Base64UrlEncoder.Encode(Sha256(verifier))), cancellationToken);
    }

    public async Task<Result<Unit>> CompleteAsync(
        ClaimsPrincipal user, string state, string code, string returnAddress, string? ipHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (user.UserId() is not { } userId || SessionOf(user) is not { } sessionId)
        {
            return Unauthorized;
        }

        if (!provider.IsConfigured || !keys.Configured)
        {
            return PersonErrors.Unavailable;
        }

        var stateHash = Sha256(state);
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var attempt = await db.PersonConfirmationAttempts.AsNoTracking().FirstOrDefaultAsync(a => a.StateHash == stateHash, cancellationToken);
        if (attempt is null || !PersonConfirmationRules.MayComplete(attempt, userId, sessionId, now))
        {
            return PersonErrors.AttemptInvalid;
        }

        // Used before the provider is asked, whatever it answers: one attempt brings one answer, and its secrets go.
        var used = await db.PersonConfirmationAttempts.Where(a => a.Id == attempt.Id && a.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.UsedAt, now).SetProperty(a => a.Nonce, "").SetProperty(a => a.CodeVerifier, ""), cancellationToken);
        if (used == 0)
        {
            return PersonErrors.AttemptInvalid;
        }

        var person = await provider.PersonAsync(new PersonAnswer(returnAddress, code, attempt.Nonce, attempt.CodeVerifier), cancellationToken);
        if (!person.IsSuccess)
        {
            return person.Error!;
        }

        return await WriteAsync(db, userId, person.Value, new Actor(userId, Roles.Member, ipHash), notice: null, now, cancellationToken);
    }

    public async Task<Result<Unit>> ConfirmByHandAsync(string email, string personalCode, StaffActor administrator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(personalCode);
        ArgumentNullException.ThrowIfNull(administrator);
        if (!keys.Configured || !await settings.GetAsync(SettingKeys.IdentityEnabled, cancellationToken))
        {
            return PersonErrors.Unavailable;
        }

        var now = clock.GetUtcNow();
        var person = provider.IsInvented
            ? TrialPersonProvider.Person(personalCode.Trim())
            : LithuanianPersonalCode.Person(personalCode, VilniusTime.DateOf(now));
        if (person is null)
        {
            return PersonErrors.CodeInvalid;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await RoleAdministration.FindAccountAsync(db, email, cancellationToken) is not { } account)
        {
            return Error.NotFound("account.not-found");
        }

        return await WriteAsync(
            db, account.UserId, person, new Actor(administrator.UserId, administrator.Role, administrator.IpHash),
            new AccountNoticeEmail(account.Email, AccountNotices.IdentityConfirmed), now, cancellationToken);
    }

    /// <summary>
    /// The confirmation, for either way of confirming. A <paramref name="notice"/> is an administrator's: the person is told, and
    /// the row says it was by hand.
    /// </summary>
    private async Task<Result<Unit>> WriteAsync(
        IdentityDb db, Guid userId, ProvenPerson person, Actor actor, AccountNoticeEmail? notice, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!person.Adult)
        {
            return PersonErrors.Underage;
        }

        var byHand = notice is not null;
        var hash = keys.Hash(person.Country, person.PersonalCode);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.ConfirmationsAsync(db, cancellationToken);
        if (await db.PersonConfirmations.AsNoTracking().Where(c => c.PersonHash == hash).Select(c => (Guid?)c.UserId).FirstOrDefaultAsync(cancellationToken) is { } holder)
        {
            return holder != userId ? PersonErrors.OtherAccount : byHand ? PersonErrors.AccountConfirmed : Result.Ok();
        }

        if (await db.PersonConfirmations.AnyAsync(c => c.UserId == userId, cancellationToken))
        {
            return byHand ? PersonErrors.AccountConfirmed : PersonErrors.ConfirmedAlready;
        }

        db.PersonConfirmations.Add(new PersonConfirmation { UserId = userId, PersonHash = hash, ConfirmedAt = now, ByAdministrator = byHand });
        await db.SaveChangesAsync(cancellationToken);
        await SetLevelAsync(db, userId, VerificationLevels.Person, cancellationToken);
        await counts.AddAsync(userId, transaction.GetDbTransaction(), cancellationToken);
        await events.RecordAsync(transaction.GetDbTransaction(), "identity.confirmed", userId, actor, null, notice, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<Unit>> RemoveAsync(ClaimsPrincipal user, string? ipHash, CancellationToken cancellationToken)
    {
        if (user.UserId() is not { } userId)
        {
            return Unauthorized;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await EraseAsync(db, db.PersonConfirmations.Where(c => c.UserId == userId), userId, new Actor(userId, Roles.Member, ipHash), null, cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<Unit>> RemoveByHandAsync(string email, StaffActor administrator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administrator);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await RoleAdministration.FindAccountAsync(db, email, cancellationToken) is not { } account)
        {
            return Error.NotFound("account.not-found");
        }

        var removed = await EraseAsync(
            db, db.PersonConfirmations.Where(c => c.UserId == account.UserId && c.ByAdministrator), account.UserId,
            new Actor(administrator.UserId, administrator.Role, administrator.IpHash),
            new AccountNoticeEmail(account.Email, AccountNotices.IdentityRemoved), cancellationToken);
        return removed ? Result.Ok() : PersonErrors.NotByHand;
    }

    /// <summary>Deletes the account's confirmation with all that follows from it; false when there was none to delete.</summary>
    private async Task<bool> EraseAsync(
        IdentityDb db, IQueryable<PersonConfirmation> confirmation, Guid userId, Actor actor, AccountNoticeEmail? notice, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.ConfirmationsAsync(db, cancellationToken);
        if (await confirmation.ExecuteDeleteAsync(cancellationToken) == 0)
        {
            return false;
        }

        await SetLevelAsync(db, userId, VerificationLevels.Email, cancellationToken);
        await counts.RemoveAsync(userId, transaction.GetDbTransaction(), cancellationToken);
        await events.RecordAsync(transaction.GetDbTransaction(), "identity.removed", userId, actor, null, notice, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>The setting is on, a provider is configured and so is the key of the hashes.</summary>
    private async Task<bool> IsOfferedAsync(CancellationToken ct) =>
        provider.IsConfigured && keys.Configured && await settings.GetAsync(SettingKeys.IdentityEnabled, ct);

    private static Task<int> SetLevelAsync(IdentityDb db, Guid userId, string level, CancellationToken ct) =>
        db.Profiles.Where(p => p.UserId == userId).ExecuteUpdateAsync(s => s.SetProperty(p => p.VerificationLevel, level), ct);

    private static Guid? SessionOf(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(SessionTicketStore.SessionIdClaim), out var id) ? id : null;

    /// <summary>32 random bytes, URL-safe, 43 characters.</summary>
    private static string Random() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    private static byte[] Sha256(string value) => SHA256.HashData(Encoding.ASCII.GetBytes(value));
}
