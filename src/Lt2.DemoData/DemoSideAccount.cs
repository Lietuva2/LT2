using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.DemoData;

/// <summary>What looking up the account named to <c>--demo-sides-for</c> found.</summary>
public enum DemoSideAccountStatus
{
    Found,

    /// <summary>No completed registration with that address (or the address is not usable).</summary>
    Unknown,

    /// <summary>The consent to store positions (design 6.5) is not given, or withdrawn.</summary>
    NoPositionConsent,

    /// <summary>An MP's own linked account, which takes no side (design 8.5.4).</summary>
    MpAccount,
}

/// <summary>The account named to <c>--demo-sides-for</c>; the address itself is never part of it.</summary>
public sealed record DemoSideAccountLookup(DemoSideAccountStatus Status, Guid UserId, DateTimeOffset MemberSince);

/// <summary>
/// Design 8.26.5, <c>--demo-sides-for</c> only (which refuses unless <c>Demo:Allowed</c> and the parliament data is invented):
/// finds one existing account by its address, matched as sign-in matches it (the normalised address,
/// <see cref="EmailAddress.Normalize"/>); whether it holds the positions consent in force and whether it is an MP's own account
/// is the Identity module's answer (<see cref="IParticipants"/>).
/// </summary>
public static class DemoSideAccount
{
    public static async Task<DemoSideAccountLookup> FindAsync(DemoModules modules, string email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var normalized = EmailAddress.Normalize(email);
        if (normalized is null)
        {
            return new DemoSideAccountLookup(DemoSideAccountStatus.Unknown, Guid.Empty, default);
        }

        await using var scope = modules.Scope();
        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<IdentityDb>>().CreateDbContextAsync(cancellationToken);
        var id = await db.Profiles.AsNoTracking().Where(p => p.NormalizedEmail == normalized && p.RegisteredAt != null)
            .Select(p => (Guid?)p.UserId).FirstOrDefaultAsync(cancellationToken);
        if (id is not { } userId || await DemoModules.Get<IParticipants>(scope).FindAsync(userId, cancellationToken) is not { } facts)
        {
            return new DemoSideAccountLookup(DemoSideAccountStatus.Unknown, Guid.Empty, default);
        }

        var status = facts.IsMpAccount ? DemoSideAccountStatus.MpAccount
            : !facts.HasPositionConsent ? DemoSideAccountStatus.NoPositionConsent
            : DemoSideAccountStatus.Found;
        return new DemoSideAccountLookup(status, userId, facts.MemberSince);
    }
}
