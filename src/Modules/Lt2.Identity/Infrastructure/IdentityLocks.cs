using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lt2.Identity.Infrastructure;

/// <summary>
/// The module's transaction advisory locks, each held until its transaction ends, so the rules of design 6.8 hold under
/// parallel requests: one current code per member or organisation, and the sign-in code limits per address.
/// </summary>
internal static class IdentityLocks
{
    private const string Sql = "SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))";

    /// <summary>A member's personal invitation code is made or replaced one request at a time.</summary>
    public static Task PersonalCodeAsync(IdentityDb db, Guid userId, CancellationToken ct) => TakeAsync(db, "lt2.personal-code:" + userId.ToString("N"), ct);

    /// <summary>An organisation's invitation code is made or replaced one request at a time.</summary>
    public static Task OrganisationCodeAsync(IdentityDb db, Guid organisationId, CancellationToken ct) =>
        TakeAsync(db, "lt2.organisation-code:" + organisationId.ToString("N"), ct);

    /// <summary>Sign-in codes for one account are counted and issued one request at a time.</summary>
    public static Task SignInCodesAsync(IdentityDb db, Guid userId, CancellationToken ct) => TakeAsync(db, "lt2.sign-in-code:" + userId.ToString("N"), ct);

    /// <summary>
    /// The codes of one account's address change are issued and tried one request at a time (design 6.8): the newest alone is open and
    /// alone waits to be sent, and five attempts stay five. Held also by whatever ends or undoes the address: putting the earlier one
    /// back, and deleting the account, which must know the address the waiting emails are at. Taken first, before
    /// <see cref="EmailAddressAsync"/> and any row, never after them.
    /// </summary>
    public static Task EmailChangeCodesAsync(IdentityDb db, Guid userId, CancellationToken ct) => TakeAsync(db, "lt2.email-change-code:" + userId.ToString("N"), ct);

    /// <summary>
    /// One normalised address (design 6.2, changing the email address): the change codes sent to it are counted and issued, and
    /// an account takes it or gives it back, one request at a time.
    /// </summary>
    public static Task EmailAddressAsync(IdentityDb db, string normalizedEmail, CancellationToken ct) => TakeAsync(db, "lt2.email:" + normalizedEmail, ct);

    /// <summary>One account's known browsers (design 8.20.2) are added and capped one request at a time.</summary>
    public static Task KnownDevicesAsync(IdentityDb db, Guid userId, CancellationToken ct) => TakeAsync(db, "lt2.known-device:" + userId.ToString("N"), ct);

    /// <summary>
    /// One MP's links and tokens (design 8.5.2, 8.5.3) change one request at a time: three take-over links a day, one
    /// account as the MP, five office members.
    /// </summary>
    public static Task MpAsync(IdentityDb db, long seimasPersonId, CancellationToken ct) =>
        TakeAsync(db, "lt2.mp:" + seimasPersonId.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);

    /// <summary>
    /// One account's profile (design 8.25): "Viešas profilis", "Apie mane" and the display name change one request at a time,
    /// so a name cannot be emptied while the profile is being switched on.
    /// </summary>
    public static Task ProfileAsync(IdentityDb db, Guid userId, CancellationToken ct) => TakeAsync(db, "lt2.profile:" + userId.ToString("N"), ct);

    /// <summary>One pledge campaign (design 8.30.1) is edited or closed one request at a time.</summary>
    public static Task PledgeCampaignAsync(IdentityDb db, Guid campaignId, CancellationToken ct) => TakeAsync(db, "lt2.pledge-campaign:" + campaignId.ToString("N"), ct);

    /// <summary>Opening a pledge campaign: one at a time, so two cannot be open together.</summary>
    public static Task PledgeCampaignsAsync(IdentityDb db, CancellationToken ct) => TakeAsync(db, "lt2.pledge-campaigns", ct);

    /// <summary>
    /// Confirming an identity (design 6.2): one at a time, so one person never lands on two accounts. Held also by what depends on who is
    /// confirmed: starting at the provider (the day's starts are counted under it too), removing it, deleting the account, and showing
    /// that the person is here again to replace a lost passkey. Never held while the provider is asked.
    /// </summary>
    public static Task ConfirmationsAsync(IdentityDb db, CancellationToken ct) => TakeAsync(db, "lt2.person-confirmations", ct);

    private static Task<int> TakeAsync(IdentityDb db, string key, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync(Sql, [new NpgsqlParameter("key", key)], ct);
}
