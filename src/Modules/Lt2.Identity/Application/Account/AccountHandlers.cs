using System.Security.Claims;
using Lt2.Identity.Application.Staff;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Lt2.Identity.Application.Account;

/// <summary>
/// The signed-in person's account and sessions. A context of its own per call: a page's components read the account while
/// others read at the same time, so the account, its roles and passkeys are read here rather than through the request's
/// <see cref="UserManager{TUser}"/>.
/// </summary>
internal sealed class AccountHandlers(
    IDbContextFactory<IdentityDb> contexts, SessionFactsReader sessionFacts, Politicians.PoliticianHandlers politicians,
    Representatives.RepresentativeAccess representatives, Confirmation.IPersonProvider provider, PersonKeys personKeys,
    ISettings settings, IMpDirectory mps, TimeProvider clock)
{
    /// <summary>
    /// The account for <c>GET /me</c>: one statement for the account and one for this session's staff and MP state (shared with
    /// the request's other checks); with <paramref name="withMp"/> also the MP offer or link (design 8.5.1, 8.5.4), which only
    /// the browser's own answer carries.
    /// </summary>
    public async Task<Result<AccountSummary>> GetAsync(ClaimsPrincipal principal, bool withMp, CancellationToken cancellationToken)
    {
        if (principal.UserId() is not { } userId)
        {
            return Error.Unauthorized("auth.required");
        }

        var now = clock.GetUtcNow();
        var account = await ReadAsync(userId, now, cancellationToken);
        if (account is null)
        {
            return Error.Unauthorized("auth.required");
        }

        var profile = account.Profile;
        var facts = await sessionFacts.ForAsync(principal, cancellationToken);
        var state = facts is null ? null : StaffAccess.From(facts, now);
        var session = state?.ToSession() ?? StaffSession.None;
        var politician = facts is null ? null : Politicians.PoliticianAccess.From(facts);

        // Design 8.5.1, 8.5.4: the offer to take over a profile, or the link, only in the account's own answer.
        var (offer, link) = !withMp || profile.IsPending || politician is null
            ? (null, null)
            : await politicians.MineAsync(politician, account.Email, cancellationToken);
        return new AccountSummary(
            userId,
            account.Email,
            profile.DisplayName,
            PersonConfirmationRules.LevelOf(account.PersonConfirmed, account.EmailProven),
            account.EmailProven,
            account.Roles.Order(StringComparer.Ordinal).ToList(),
            account.Passkeys,
            profile.CreatedAt,
            !profile.IsPending,
            session.ActiveRoles,
            account.AwaitingActivation,
            account.PositionConsent,
            state?.AccountHasActiveStaffRole == true,
            offer,
            link,
            Consents.TermsHandlers.Required(!profile.IsPending, account.TermsVersion),
            politician?.PasskeySession == true,

            // Design 6.5 (owner, 2026-11-19): the consent in force, and whether a consent to an older text is all the person has.
            !account.PositionConsent && account.LivePositionConsent,

            // Design 8.25.1 (owner, 2026-11-19): a profile on under an earlier consent text stays on; its person is asked on the account page.
            profile.PublicProfileId is not null && !account.PublicProfileConsent,

            // Design 6.2 (owner, 2026-12-14): this passkey session's passkey proves an address change without a code.
            politician?.PasskeyProves == true,

            // Design 6.2: a representative's passkeys change only in a passkey session or after the person was shown to be here; asked for the browser only.
            !withMp || profile.IsPending ? null : await representatives.PasskeyChangeAsync(principal, cancellationToken) switch
            {
                PasskeyChange.Locked => PasskeyChanges.Locked,
                PasskeyChange.Replaces => PasskeyChanges.Replaces,
                _ => null,
            },
            profile is { IsPending: true, InvitationCode: null }
                && await settings.GetAsync(SettingKeys.RegistrationRequiresInvitation, cancellationToken)
                && !await Register.OfficialAddressGate.LetsThroughAsync(settings, mps, account.Email, cancellationToken),
            profile.NameConfirmed && await settings.ConfirmedNamesAsync(cancellationToken),

            // Design 6.2: "Profilis" invites who can confirm at the provider now and has not; an MP's own account takes no side, so it is not asked.
            !account.PersonConfirmed && !profile.IsPending && politician?.IsMp != true && provider.IsConfigured
                && await Confirmation.PersonConfirmationHandlers.IsPossibleAsync(personKeys, settings, cancellationToken));
    }

    /// <summary>What the menu offers this session (design 8.21): the staff and MP rules applied to the request's one read of them.</summary>
    public async Task<SessionMenu> MenuAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        if (await sessionFacts.ForAsync(principal, cancellationToken) is not { HasProfile: true } facts)
        {
            return SessionMenu.Plain;
        }

        var staff = StaffAccess.From(facts, clock.GetUtcNow());
        var roles = staff.ToSession().ActiveRoles;
        return new SessionMenu(
            roles,
            staff.AccountHasActiveStaffRole && roles.Count == 0,
            facts.Registered && facts.Link is not null,
            Consents.TermsHandlers.Required(facts.Registered, facts.TermsVersion),
            facts.Name);
    }

    private sealed record AccountRow(
        string Email,
        bool EmailProven,
        bool PersonConfirmed,
        Profile Profile,
        List<string> Roles,
        int Passkeys,
        bool AwaitingActivation,
        bool PositionConsent,
        bool LivePositionConsent,
        string? TermsVersion,
        bool PublicProfileConsent);

    /// <summary>The account, its profile, roles, passkeys and consents in one statement.</summary>
    private async Task<AccountRow?> ReadAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // Queries kept in locals are inlined into the one statement (written inside the projection, EF would run each apart).
        var positionConsent = CurrentPositionConsent.Of(db.Consents, userId);
        var livePositionConsent = CurrentPositionConsent.Live(db.Consents, userId);
        var termsVersion = Consents.TermsHandlers.AcceptedVersion(db.Consents, userId);
        var profileConsent = Profiles.PublicProfileConsents.Current(db.Consents, userId);
        return await (from p in db.Profiles.AsNoTracking()
                      join u in db.Users.AsNoTracking() on p.UserId equals u.Id
                      where p.UserId == userId
                      select new AccountRow(
                          u.Email!,
                          u.EmailConfirmed,
                          db.PersonConfirmations.Any(c => c.UserId == userId),
                          p,
                          (from ur in db.UserRoles
                           join r in db.Roles on ur.RoleId equals r.Id
                           where ur.UserId == userId
                           select r.Name!).ToList(),
                          db.Set<IdentityUserPasskey<Guid>>().Count(k => k.UserId == userId),
                          db.RoleActivations.Any(a => a.UserId == userId && a.UsedAt == null && a.ExpiresAt > now),
                          positionConsent.Any(),
                          livePositionConsent.Any(),
                          termsVersion.FirstOrDefault(),
                          profileConsent.Any()))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SessionSummary>> SessionsAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        if (principal.UserId() is not { } userId)
        {
            return [];
        }

        var current = principal.FindFirstValue(SessionTicketStore.SessionIdClaim);
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var sessions = await db.Sessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .Select(s => new { s.Id, s.CreatedAt, s.LastSeenAt, s.Device, s.Method })
            .ToListAsync(cancellationToken);
        return sessions
            .Select(s => new SessionSummary(s.Id, s.CreatedAt, s.LastSeenAt, s.Device, s.Method, s.Id.ToString() == current))
            .ToList();
    }

    public async Task<Result<Unit>> EndSessionAsync(ClaimsPrincipal principal, Guid sessionId, CancellationToken cancellationToken)
    {
        if (principal.UserId() is not { } userId)
        {
            return Error.Unauthorized("auth.required");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var deleted = await db.Sessions
            .Where(s => s.Id == sessionId && s.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted == 1 ? Result.Ok() : Error.NotFound("session.not-found");
    }

}

/// <summary>
/// Housekeeping: old sign-in codes, used proof-of-work challenges past their expiry (design 6.4) and codes of an address change, used or expired links back to an old address, expired sessions, known browsers not seen for a year (design 8.20.2), and accounts
/// still pending after the configured number of days (design 6.2), so an address typed by a stranger is not kept, nor any unsent email to it (design 6.8).
/// One context for the run.
/// </summary>
internal sealed class MaintenanceHandler(IDbContextFactory<IdentityDb> contexts, IOutbox outbox, ISettings settings, TimeProvider clock) : IIdentityMaintenance
{
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var codeCutoff = now - TimeSpan.FromDays(1);
        var codes = await db.SignInCodes.Where(c => c.CreatedAt < codeCutoff).ExecuteDeleteAsync(cancellationToken);

        // Design 6.2, changing the email address: the codes to new addresses after a day, as sign-in codes; the old address's
        // link back once used or past its seven days, so no earlier address is kept longer.
        codes += await db.EmailChanges.Where(c => c.CreatedAt < codeCutoff).ExecuteDeleteAsync(cancellationToken);
        codes += await db.EmailRestores.Where(r => r.UsedAt != null || r.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken);

        // Design 6.2, confirming an identity: an attempt counts towards the day's limits, then goes.
        codes += await db.PersonConfirmationAttempts.Where(a => a.CreatedAt < codeCutoff).ExecuteDeleteAsync(cancellationToken);

        // Design 8.30.2: a visitor's pledge request is kept a day.
        codes += await Pledges.PledgeHandlers.DeleteOldRequestsAsync(db, now, cancellationToken);

        // Design 8.30.1: a reached campaign's pledger address, kept for reminders, goes after its last day.
        codes += await Pledges.PledgeHandlers.ForgetExpiredAsync(db, VilniusTime.Today(clock), cancellationToken);

        // Design 8.30.5: a Paysera webhook's identifier, kept to drop repeats, goes after 30 days.
        codes += await Pledges.PledgeHandlers.DeleteOldCallbacksAsync(db, now, cancellationToken);

        // Design 8.30.5: a payment started at Paysera and never paid goes after 7 days.
        codes += await Pledges.PledgeHandlers.DeleteUnpaidPaymentsAsync(db, now, cancellationToken);
        var sessions = await db.Sessions.Where(s => s.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken);

        // Design 6.4: a used proof-of-work challenge is kept only until its own expiry, after which it cannot be presented anyway.
        sessions += await db.BotCheckUses.Where(u => u.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken);

        // Design 8.20.2: a browser not seen for a year is a stranger again; its codes go with it.
        var staleBefore = KnownBrowserRules.StaleBefore(now);
        var browsers = await db.KnownDevices.Where(d => d.LastSeenAt < staleBefore).ExecuteDeleteAsync(cancellationToken);

        var pendingCutoff = now - TimeSpan.FromDays(await settings.GetAsync(SettingKeys.PendingAccountDays, cancellationToken));
        var expired = db.Users.Where(u => db.Profiles.Any(p => p.UserId == u.Id && p.RegisteredAt == null && p.CreatedAt < pendingCutoff));
        int pending;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var addresses = await expired.Where(u => u.Email != null).Select(u => u.Email!).ToListAsync(cancellationToken);
            if (addresses.Count > 0)
            {
                await outbox.ForgetAsync(addresses, transaction.GetDbTransaction(), cancellationToken);
            }

            pending = await expired.ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        // Feedback is kept for the setting's months (design 8.10).
        var feedback = await Feedback.FeedbackHandlers.DeleteOldAsync(
            db, FeedbackRules.KeepFrom(VilniusTime.Today(clock), await settings.GetAsync(SettingKeys.FeedbackKeepMonths, cancellationToken)), cancellationToken);
        return codes + sessions + browsers + pending + feedback;
    }
}