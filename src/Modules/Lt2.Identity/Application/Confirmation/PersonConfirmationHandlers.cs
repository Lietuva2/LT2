using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Lt2.Identity.Application.Representatives;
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
/// personal code. The mark, the audit entry and what the counts of confirmed persons need
/// (<see cref="IConfirmedPersons"/>) are written in one transaction. An administrator who saw the person's document confirms by
/// hand with the same writes (<see cref="WriteAsync"/>). Audited without a detail; a context of its own per operation.
/// </summary>
internal sealed class PersonConfirmationHandlers(
    IDbContextFactory<IdentityDb> contexts, IPersonProvider provider, PersonKeys keys, IConfirmedPersons counts, AccountEvents events,
    RepresentativeAccess representatives, IWritingRestrictions restrictions, ISettings settings, TimeProvider clock)
    : IIdentityConfirmation
{
    private static readonly Error Unauthorized = Error.Unauthorized("auth.required");

    private static readonly Error AccountNotFound = Error.NotFound("account.not-found");

    public async Task<Result<IdentityConfirmation>> MineAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (user.UserId() is not { } userId)
        {
            return Unauthorized;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var mine = await db.PersonConfirmations.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken);
        var possible = await IsPossibleAsync(cancellationToken);
        var names = await settings.ConfirmedNamesAsync(cancellationToken);
        var named = await db.Profiles.AnyAsync(p => p.UserId == userId && p.NameConfirmed, cancellationToken);
        return new IdentityConfirmation(
            possible && provider.IsConfigured, mine?.ConfirmedAt, provider.IsInvented, mine?.ByAdministrator ?? false, possible && !provider.IsConfigured,
            await settings.GetAsync(SettingKeys.IdentityEnabled, cancellationToken),
            names && possible && provider.IsConfigured,
            names && named,
            named);
    }

    public async Task<Result<Uri>> StartAsync(ClaimsPrincipal user, string purpose, bool withName, string returnAddress, CancellationToken cancellationToken)
    {
        if (user.UserId() is not { } userId || SessionOf(user) is not { } sessionId)
        {
            return Unauthorized;
        }

        if (!provider.IsConfigured || !await IsPossibleAsync(cancellationToken))
        {
            return PersonErrors.Unavailable;
        }

        if (await StartRefusalAsync(user, purpose, cancellationToken) is { } refused)
        {
            return refused;
        }

        // The name is for confirming only (design 6.2, "Confirmed name"), and a restricted member's name does not change (design 8.3).
        withName = withName && purpose == IdentityPurposes.Confirm;
        if (withName && !await settings.ConfirmedNamesAsync(cancellationToken))
        {
            return PersonErrors.NameUnavailable;
        }

        if (withName && await restrictions.IsRestrictedAsync(userId, cancellationToken))
        {
            return Error.Forbidden("writing.restricted");
        }

        var perAccount = await settings.GetAsync(SettingKeys.IdentityStartsPerAccount, cancellationToken);
        var perDay = await settings.GetAsync(SettingKeys.IdentityStartsPerDay, cancellationToken);
        var state = Random();
        var nonce = Random();
        var verifier = Random();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            // One lock for all of it: a confirmation removed at this moment is either gone here, or its removal finds this start and ends
            // it; and parallel requests cannot pass the two limits together (design 6.8).
            await IdentityLocks.ConfirmationsAsync(db, cancellationToken);
            if (await db.PersonConfirmations.AnyAsync(c => c.UserId == userId, cancellationToken) != (purpose == IdentityPurposes.Passkey))
            {
                return purpose == IdentityPurposes.Passkey ? PersonErrors.ConfirmFirst : PersonErrors.ConfirmedAlready;
            }

            var now = clock.GetUtcNow();
            var dayAgo = now - TimeSpan.FromDays(1);
            var starts = db.PersonConfirmationAttempts.Where(a => a.CreatedAt > dayAgo && a.Purpose != IdentityPurposes.PasskeyCode);
            var all = await starts.CountAsync(cancellationToken);
            var mine = await starts.CountAsync(a => a.UserId == userId, cancellationToken);
            if (!PersonConfirmationRules.MayStart(mine, all, perAccount, perDay))
            {
                return PersonErrors.Limit;
            }

            db.PersonConfirmationAttempts.Add(new PersonConfirmationAttempt
            {
                Id = Ids.New(clock),
                UserId = userId,
                Purpose = purpose,
                WithName = withName,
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

        return await provider.AddressAsync(new PersonRequest(returnAddress, state, nonce, Base64UrlEncoder.Encode(Sha256(verifier)), withName), cancellationToken);
    }

    /// <summary>
    /// What a start for this purpose is refused for. Confirming on a representative's account asks for its passkey first, so somebody in
    /// the mailbox cannot remove the confirmation and put their own in its place; replacing a passkey is only for an account whose
    /// passkeys are locked (design 6.2).
    /// </summary>
    private async Task<Error?> StartRefusalAsync(ClaimsPrincipal user, string purpose, CancellationToken cancellationToken)
    {
        var change = await representatives.PasskeyChangeAsync(user, cancellationToken);
        return purpose switch
        {
            IdentityPurposes.Confirm => change == PasskeyChange.Free ? null : RepresentativeAccess.PasskeyRequired,
            IdentityPurposes.Passkey => change == PasskeyChange.Locked ? null : PersonErrors.NothingToProve,
            _ => PersonErrors.AttemptInvalid,
        };
    }

    public async Task<Result<IdentityProof>> CompleteAsync(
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

        var person = await provider.PersonAsync(new PersonAnswer(returnAddress, code, attempt.Nonce, attempt.CodeVerifier, attempt.WithName), cancellationToken);
        if (!person.IsSuccess)
        {
            return person.Error!;
        }

        if (attempt.Purpose == IdentityPurposes.Passkey)
        {
            return await ProveAsync(db, attempt.Id, userId, sessionId, person.Value, now, cancellationToken) is { } notProven ? notProven : new IdentityProof(attempt.Purpose);
        }

        // Asked again: the account may have become a representative's while the person was at the provider.
        if (await StartRefusalAsync(user, attempt.Purpose, cancellationToken) is { } refused)
        {
            return refused;
        }

        var written = await WriteAsync(db, userId, person.Value, new Actor(userId, Roles.Member, ipHash), (attempt.Id, sessionId), now, cancellationToken);
        return written.IsSuccess ? new IdentityProof(attempt.Purpose, attempt.WithName ? written.Value : null) : written.Error!;
    }

    /// <summary>
    /// The account's confirmed person was shown to be here, in this session: null, or why not. Nothing about the person is written. An
    /// attempt whose confirmation was removed while the provider was asked has lost its session (<see cref="EraseAsync"/>) and proves
    /// nothing, also when the same person has been confirmed again since.
    /// </summary>
    private async Task<Error?> ProveAsync(
        IdentityDb db, Guid attemptId, Guid userId, Guid sessionId, ProvenPerson person, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var hash = keys.Hash(person.Country, person.PersonalCode);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.ConfirmationsAsync(db, cancellationToken);
        if (!await db.PersonConfirmations.AnyAsync(c => c.UserId == userId && c.PersonHash == hash, cancellationToken))
        {
            return PersonErrors.OtherPerson;
        }

        var proven = await db.PersonConfirmationAttempts.Where(a => a.Id == attemptId && a.SessionId == sessionId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ProvenAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return proven == 0 ? PersonErrors.AttemptInvalid : null;
    }

    public async Task<Result<string>> PasskeyCodeByHandAsync(string email, string personalCode, StaffActor administrator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(personalCode);
        ArgumentNullException.ThrowIfNull(administrator);
        if (!keys.Configured)
        {
            return PersonErrors.Unavailable;
        }

        var now = clock.GetUtcNow();
        if (PersonByHand(personalCode, now) is not { } person)
        {
            return PersonErrors.CodeInvalid;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await RoleAdministration.FindAccountAsync(db, email, cancellationToken) is not { } account)
        {
            return AccountNotFound;
        }

        // The person is compared and the code written under the lock of the confirmations, so a code is only ever for the person confirmed now.
        var code = OneTimeCode.New();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.ConfirmationsAsync(db, cancellationToken);
        if (await db.PersonConfirmations.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == account.UserId, cancellationToken) is not { } confirmed)
        {
            return PersonErrors.AccountNotConfirmed;
        }

        if (!CryptographicOperations.FixedTimeEquals(confirmed.PersonHash, keys.Hash(person.Country, person.PersonalCode)))
        {
            return PersonErrors.OtherPerson;
        }

        await db.PersonConfirmationAttempts.Where(a => a.UserId == account.UserId && a.Purpose == IdentityPurposes.PasskeyCode && a.UsedAt == null)
            .ExecuteDeleteAsync(cancellationToken);
        db.PersonConfirmationAttempts.Add(new PersonConfirmationAttempt
        {
            Id = Ids.New(clock),
            UserId = account.UserId,
            Purpose = IdentityPurposes.PasskeyCode,
            StateHash = OneTimeCode.Hash(code),
            CreatedAt = now,
            ExpiresAt = now + RepresentativeRules.CodeLifetime,
        });
        await db.SaveChangesAsync(cancellationToken);
        await events.RecordAsync(
            transaction.GetDbTransaction(), "identity.passkey-code", account.UserId,
            new Actor(administrator.UserId, administrator.Role, administrator.IpHash), null, null, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return code;
    }

    public async Task<Result<Unit>> UsePasskeyCodeAsync(ClaimsPrincipal user, string code, CancellationToken cancellationToken)
    {
        if (user.UserId() is not { } userId || SessionOf(user) is not { } sessionId)
        {
            return Unauthorized;
        }

        if (await representatives.PasskeyChangeAsync(user, cancellationToken) == PasskeyChange.Free)
        {
            return PersonErrors.NothingToProve;
        }

        var hash = OneTimeCode.Hash(code);
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.ConfirmationsAsync(db, cancellationToken);
        var used = await db.PersonConfirmationAttempts
            .Where(a => a.StateHash == hash && a.UserId == userId && a.Purpose == IdentityPurposes.PasskeyCode && a.UsedAt == null && a.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.UsedAt, now).SetProperty(a => a.ProvenAt, now).SetProperty(a => a.SessionId, sessionId), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return used == 0 ? PersonErrors.PasskeyCodeInvalid : Result.Ok();
    }

    /// <summary>The person of a code an administrator typed: a Lithuanian personal code, or on a trial site an invented person's number.</summary>
    private ProvenPerson? PersonByHand(string personalCode, DateTimeOffset now) => provider.IsInvented
        ? TrialPersonProvider.Person(personalCode.Trim())
        : LithuanianPersonalCode.Person(personalCode, VilniusTime.DateOf(now));

    public async Task<Result<Unit>> ConfirmByHandAsync(string email, string personalCode, StaffActor administrator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(personalCode);
        ArgumentNullException.ThrowIfNull(administrator);
        if (!await IsPossibleAsync(cancellationToken))
        {
            return PersonErrors.Unavailable;
        }

        var now = clock.GetUtcNow();
        if (PersonByHand(personalCode, now) is not { } person)
        {
            return PersonErrors.CodeInvalid;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await RoleAdministration.FindAccountAsync(db, email, cancellationToken) is not { } account)
        {
            return AccountNotFound;
        }

        var written = await WriteAsync(
            db, account.UserId, person, new Actor(administrator.UserId, administrator.Role, administrator.IpHash), attempt: null, now, cancellationToken);
        return written.IsSuccess ? Result.Ok() : written.Error!;
    }

    /// <summary>
    /// The confirmation, for either way of confirming; the person is told by email of both. An account deleted meanwhile is not confirmed:
    /// the deletion holds the same lock, and the counts' own list of the confirmed (Appeals) has no key to the account. Nor is one whose
    /// <paramref name="attempt"/> (null: confirmed by hand) was ended while the provider was asked: a confirmation was removed since
    /// (<see cref="EraseAsync"/>), and a late answer does not bring it back. Answers whether the person's name, when it came with them,
    /// became the account's.
    /// </summary>
    private async Task<Result<bool>> WriteAsync(
        IdentityDb db, Guid userId, ProvenPerson person, Actor actor, (Guid Id, Guid SessionId)? attempt, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var byHand = attempt is null;
        if (!person.Adult)
        {
            return PersonErrors.Underage;
        }

        var hash = keys.Hash(person.Country, person.PersonalCode);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.ConfirmationsAsync(db, cancellationToken);
        if (await db.Users.Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(cancellationToken) is not { } address)
        {
            return byHand ? AccountNotFound : Unauthorized;
        }

        if (attempt is { } started && !await db.PersonConfirmationAttempts.AnyAsync(a => a.Id == started.Id && a.SessionId == started.SessionId, cancellationToken))
        {
            return PersonErrors.AttemptInvalid;
        }

        if (await db.PersonConfirmations.AsNoTracking().Where(c => c.PersonHash == hash).Select(c => (Guid?)c.UserId).FirstOrDefaultAsync(cancellationToken) is { } holder)
        {
            return holder != userId ? PersonErrors.OtherAccount : byHand ? PersonErrors.AccountConfirmed : false;
        }

        if (await db.PersonConfirmations.AnyAsync(c => c.UserId == userId, cancellationToken))
        {
            return byHand ? PersonErrors.AccountConfirmed : PersonErrors.ConfirmedAlready;
        }

        db.PersonConfirmations.Add(new PersonConfirmation { UserId = userId, PersonHash = hash, ConfirmedAt = now, ByAdministrator = byHand });
        await db.SaveChangesAsync(cancellationToken);
        await counts.AddAsync(userId, transaction.GetDbTransaction(), cancellationToken);
        var named = person.Name is { } name && await TakeNameAsync(db, userId, name, actor, transaction.GetDbTransaction(), cancellationToken);

        var notice = new AccountNoticeEmail(address, byHand ? AccountNotices.IdentityConfirmed : AccountNotices.IdentityConfirmedSelf);
        await events.RecordAsync(transaction.GetDbTransaction(), "identity.confirmed", userId, actor, null, notice, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return named;
    }

    /// <summary>
    /// The confirmed name becomes the display name (design 6.2, "Confirmed name"), as a change by hand is written: under the profile's lock,
    /// and audited without the names. False, and nothing is written, when showing names was switched off or the member restricted since they
    /// asked for it: asked here, under the lock, so a change that was made while this waited counts.
    /// </summary>
    private async Task<bool> TakeNameAsync(
        IdentityDb db, Guid userId, string name, Actor actor, System.Data.Common.DbTransaction transaction, CancellationToken cancellationToken)
    {
        await IdentityLocks.ProfileAsync(db, userId, cancellationToken);
        if (!await settings.CommittedConfirmedNamesAsync(cancellationToken) || await restrictions.IsRestrictedAsync(userId, cancellationToken))
        {
            return false;
        }

        var profile = await db.Profiles.FirstAsync(p => p.UserId == userId, cancellationToken);
        var changes = ProfileRules.IsChange(profile.DisplayName, name);
        profile.DisplayName = name;
        profile.NameConfirmed = true;
        await db.SaveChangesAsync(cancellationToken);
        if (changes)
        {
            await events.RecordAsync(transaction, "profile.display-name-changed", userId, actor, null, null, cancellationToken);
        }

        await events.RecordAsync(transaction, "profile.name-confirmed", userId, actor, null, null, cancellationToken);
        return true;
    }

    public async Task<Result<Unit>> RemoveAsync(ClaimsPrincipal user, string? ipHash, CancellationToken cancellationToken)
    {
        if (user.UserId() is not { } userId)
        {
            return Unauthorized;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await EraseAsync(db, db.PersonConfirmations.Where(c => c.UserId == userId), userId, new Actor(userId, Roles.Member, ipHash), AccountNotices.IdentityRemovedSelf, cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<Unit>> RemoveByHandAsync(string email, StaffActor administrator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administrator);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await RoleAdministration.FindAccountAsync(db, email, cancellationToken) is not { } account)
        {
            return AccountNotFound;
        }

        var removed = await EraseAsync(
            db, db.PersonConfirmations.Where(c => c.UserId == account.UserId && c.ByAdministrator), account.UserId,
            new Actor(administrator.UserId, administrator.Role, administrator.IpHash), AccountNotices.IdentityRemoved, cancellationToken);
        return removed ? Result.Ok() : PersonErrors.NotByHand;
    }

    /// <summary>
    /// Deletes the account's confirmation with all that follows from it; false when there was none to delete. What was started, handed
    /// out or proven goes too: a confirmation started in another tab must not bring back what was removed, and a proof for replacing a
    /// passkey (design 6.2, "Lost passkey") was about the person confirmed until now, and another may be confirmed next. The rows stay, being counted towards the day's starts, but without a session: so an answer the
    /// provider is still giving finds its attempt ended, not only used.
    /// </summary>
    private async Task<bool> EraseAsync(
        IdentityDb db, IQueryable<PersonConfirmation> confirmation, Guid userId, Actor actor, string notice, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.ConfirmationsAsync(db, cancellationToken);
        if (await confirmation.ExecuteDeleteAsync(cancellationToken) == 0)
        {
            return false;
        }

        var now = clock.GetUtcNow();
        await db.PersonConfirmationAttempts.Where(a => a.UserId == userId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(a => a.UsedAt, a => a.UsedAt ?? now).SetProperty(a => a.ProvenAt, (DateTimeOffset?)null)
                    .SetProperty(a => a.SessionId, (Guid?)null).SetProperty(a => a.Nonce, "").SetProperty(a => a.CodeVerifier, ""),
                cancellationToken);
        await counts.RemoveAsync(userId, transaction.GetDbTransaction(), cancellationToken);

        // A name nobody vouches for any more keeps no mark; the name itself is the member's and stays (design 6.2, "Confirmed name").
        await IdentityLocks.ProfileAsync(db, userId, cancellationToken);
        await db.Profiles.Where(p => p.UserId == userId && p.NameConfirmed).ExecuteUpdateAsync(s => s.SetProperty(p => p.NameConfirmed, false), cancellationToken);
        var address = await db.Users.Where(u => u.Id == userId).Select(u => u.Email!).FirstAsync(cancellationToken);
        await events.RecordAsync(transaction.GetDbTransaction(), "identity.removed", userId, actor, null, new AccountNoticeEmail(address, notice), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>The setting is on and the key of the hashes is there: an administrator can confirm, and a provider where one is configured.</summary>
    private Task<bool> IsPossibleAsync(CancellationToken ct) => IsPossibleAsync(keys, settings, ct);

    /// <summary>Confirming is on and the site has the key for it, at a provider or by an administrator.</summary>
    internal static async Task<bool> IsPossibleAsync(PersonKeys keys, ISettings settings, CancellationToken ct) =>
        keys.Configured && await settings.GetAsync(SettingKeys.IdentityEnabled, ct);

    private static Guid? SessionOf(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(SessionTicketStore.SessionIdClaim), out var id) ? id : null;

    /// <summary>32 random bytes, URL-safe, 43 characters.</summary>
    private static string Random() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    private static byte[] Sha256(string value) => SHA256.HashData(Encoding.ASCII.GetBytes(value));
}
