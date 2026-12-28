using Lt2.Identity.Application.SignIn;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Lt2.Identity.Application;

/// <summary>
/// Issues sign-in codes (design 6.2): applies the per-address limits (an hour and a day, both settings), replaces any
/// earlier code, and writes the email to the outbox. A code belongs to the address and works in any browser.
/// A browser known to the account (design 8.20.2) has its own allowance instead: the same two settings, counted for it alone,
/// and a code it asks for replaces only its own earlier one and is accepted only from it.
/// </summary>
internal sealed class SignInCodeIssuer(IdentityDb db, IOutbox outbox, ISettings settings, KnownBrowsers browsers, TimeProvider clock, ILogger<SignInCodeIssuer> logger)
{
    /// <summary>
    /// Must be called inside <paramref name="transaction"/>, so the code and its email commit together. <paramref name="purpose"/>
    /// (<see cref="SignInCodePurposes"/>) only chooses the email's words: the code is the account's code like any other.
    /// </summary>
    public Task IssueAsync(User user, IDbContextTransaction transaction, CancellationToken cancellationToken, string? purpose = null)
    {
        ArgumentNullException.ThrowIfNull(user);
        return RunAsync(user.Id, user.Email, transaction, purpose, cancellationToken);
    }

    /// <summary>
    /// The same work for an address no account has, so the answer takes as long whether or not the address is registered (design
    /// 6.2: the answer never tells): every read, lock and update of <see cref="IssueAsync"/>, run for an id no account has, and the
    /// code made and hashed; only the code row and its email are not written.
    /// </summary>
    public Task IssueToNobodyAsync(IDbContextTransaction transaction, CancellationToken cancellationToken) =>
        RunAsync(null, null, transaction, null, cancellationToken);

    private async Task RunAsync(Guid? userId, string? address, IDbContextTransaction transaction, string? purpose, CancellationToken cancellationToken)
    {
        // An id no account has stands in for an unknown address, and for an account that gets nothing, so that every statement
        // runs either way and none of them changes a row that is not to change.
        var nobody = Ids.New(clock);
        var account = userId ?? nobody;

        // Design 8.3: a locked account is sent nothing, whoever asks and whatever the answer says.
        var locked = await Staff.AccountLocks.IsLockedAsync(db, account, cancellationToken);

        // The limits are counted under the account's lock, so parallel requests cannot pass them together (design 6.8).
        await IdentityLocks.SignInCodesAsync(db, account, cancellationToken);
        var now = clock.GetUtcNow();
        var hourAgo = now - SignInCodeRules.Hour;
        var dayAgo = now - SignInCodeRules.Day;
        var browser = await browsers.RecognisedAsync(account, cancellationToken);
        var limits = new CodeLimits(
            await settings.GetAsync(SettingKeys.SignInCodesPerHour, cancellationToken),
            await settings.GetAsync(SettingKeys.SignInCodesPerDay, cancellationToken));

        // The same two limits for every allowance, counted separately: the codes of the browsers the account does not know
        // (design 6.2), or those of this known browser alone (design 8.20.2). Nothing asked for elsewhere counts against it.
        var inLastDay = await db.SignInCodes.CountAsync(c => c.UserId == account && c.KnownDeviceId == browser && c.CreatedAt > dayAgo, cancellationToken);
        var inLastHour = await db.SignInCodes.CountAsync(c => c.UserId == account && c.KnownDeviceId == browser && c.CreatedAt > hourAgo, cancellationToken);
        var allowed = browser is null
            ? SignInCodeRules.MayIssue(inLastHour, inLastDay, limits)
            : KnownBrowserRules.MayIssue(inLastHour, inLastDay, limits);
        if (userId is not null && !locked && !allowed)
        {
            logger.LogWarning("Sign-in code limit reached for account {UserId}; no email sent", userId);
        }

        var sends = userId is not null && !locked && allowed;
        var replaced = sends ? account : nobody;

        // A new code replaces the earlier one of the same allowance: a request from elsewhere never cancels a known browser's code.
        await db.SignInCodes
            .Where(c => c.UserId == replaced && c.ConsumedAt == null && c.KnownDeviceId == browser)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, now), cancellationToken);

        // Its email goes with it if it was not sent yet: several emails go at once, so it could arrive after the new one (design 6.8).
        // The key is the allowance's: the known browser's, else the account's.
        var replaceKey = $"sign-in-code:{(sends ? browser ?? account : nobody)}";
        await outbox.WithdrawAsync(replaceKey, transaction.GetDbTransaction(), cancellationToken);

        var id = Ids.New(clock);
        var code = SignInCodeRules.Generate();
        var hash = SignInCodeRules.Hash(id, code);
        if (!sends)
        {
            return;
        }

        db.SignInCodes.Add(new SignInCode
        {
            Id = id,
            UserId = account,
            CodeHash = hash,
            CreatedAt = now,
            ExpiresAt = now + SignInCodeRules.Lifetime,
            KnownDeviceId = browser,
        });
        await db.SaveChangesAsync(cancellationToken);

        var email = new SignInCodeEmail(address!, code, (int)SignInCodeRules.Lifetime.TotalMinutes, purpose, SameBrowser: browser is not null);
        await outbox.EnqueueAsync(
            OutboxMessage.Create(MessageKinds.SignInCodeEmail, email) with { ReplaceKey = replaceKey, UsefulUntil = now + SignInCodeRules.Lifetime },
            transaction.GetDbTransaction(),
            cancellationToken);
    }
}
