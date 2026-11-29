using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.DemoData;

/// <summary>One invented member for the demonstration data: an address on the reserved <c>.test</c> domain.</summary>
public sealed record InventedMember(Guid Id, string Email, string? DisplayName, DateTimeOffset MemberSince);

/// <summary>
/// The demonstration's invented members (<c>--demo-appeal</c>, <c>--demo-activity</c>, under their refusals): completed member
/// accounts with the age declaration, the consent to store positions and the terms of use in force (design 8.22.2), written in
/// bulk through the Identity module's own model. Whether a member's positions consent or terms are the ones in force is the
/// module's rule (<see cref="IParticipants"/>, <see cref="TermsOfUse.NeedsAcceptance"/>). Every address must be on the reserved
/// <c>.test</c> domain, so no real person can be among them.
/// </summary>
public static class InventedMembers
{
    /// <summary>The domain every invented member's address is on: the one the pages' notice reads.</summary>
    public const string Domain = InventedMembersNotice.Domain;

    /// <summary>How every invented demonstration member's address starts, so the pages say that members' activity is invented.</summary>
    public const string Prefix = InventedMembersNotice.Prefix;

    private const int Chunk = 2000;

    /// <summary>Creates the accounts that do not exist yet (by address); returns how many were created.</summary>
    public static async Task<int> CreateAsync(DemoModules modules, IReadOnlyList<InventedMember> members, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        Check(members);
        await using var scope = modules.Scope();
        var contexts = scope.ServiceProvider.GetRequiredService<IDbContextFactory<IdentityDb>>();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var existing = (await db.Profiles.AsNoTracking().Where(p => p.NormalizedEmail.EndsWith("@" + Domain)).Select(p => p.NormalizedEmail).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        var fresh = members.Where(m => !existing.Contains(EmailAddress.Normalize(m.Email)!)).ToList();
        if (fresh.Count == 0)
        {
            return 0;
        }

        db.ChangeTracker.AutoDetectChangesEnabled = false;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var part in fresh.Chunk(Chunk))
        {
            db.Users.AddRange(part.Select(m => new User
            {
                Id = m.Id,
                UserName = m.Id.ToString("N"),
                NormalizedUserName = m.Id.ToString("N").ToUpperInvariant(),
                Email = m.Email,
                NormalizedEmail = m.Email.ToUpperInvariant(),
                EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString("N"),
                ConcurrencyStamp = Guid.NewGuid().ToString(),
                PhoneNumberConfirmed = false,
                TwoFactorEnabled = false,
                LockoutEnabled = false,
                AccessFailedCount = 0,
            }));
            await SaveAsync(db, cancellationToken);
        }

        foreach (var part in fresh.Chunk(Chunk))
        {
            db.Profiles.AddRange(part.Select(m => new Profile
            {
                UserId = m.Id,
                DisplayName = m.DisplayName,
                NormalizedEmail = EmailAddress.Normalize(m.Email)!,
                VerificationLevel = VerificationLevels.Email,
                CreatedAt = m.MemberSince,
                RegisteredAt = m.MemberSince,
            }));
            db.UserRoles.AddRange(part.Select(m => new IdentityUserRole<Guid> { UserId = m.Id, RoleId = SeedRoles.MemberId }));
            db.Consents.AddRange(part.SelectMany(m => new[]
                {
                    (ConsentKinds.Adult, ConsentKinds.AdultTextVersion),
                    (PositionConsent.Kind, PositionConsent.TextVersion),
                    (ConsentKinds.Terms, TermsOfUse.Version),
                }
                .Select(c => Consent(m, c.Item1, c.Item2))));
            await SaveAsync(db, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return fresh.Count;
    }

    /// <summary>
    /// When each of <paramref name="ids"/> became a member, for those that are invented demonstration accounts (an address on
    /// <see cref="Domain"/>), registered, and with the consent to store positions in force (the Identity module's
    /// <see cref="IParticipants"/>); others are left out. Design 8.26.5: the invented closed bills take their sides only from these.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> SinceAsync(DemoModules modules, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(ids);
        await using var scope = modules.Scope();
        var found = await DemoModules.Get<IParticipants>(scope).FindManyAsync(ids, cancellationToken);
        return found.Values.Where(p => p.HasPositionConsent && p.Email.EndsWith("@" + Domain, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(p => p.UserId, p => p.MemberSince);
    }

    /// <summary>
    /// Design 8.22.2: those of <paramref name="members"/> that exist as members and must accept the terms of use in force
    /// (<see cref="TermsOfUse.NeedsAcceptance"/>) accept them, dated like their other consents, so demonstration accounts made
    /// before the terms (or before a new version) stay consistent. Repeatable. Returns how many accepted now.
    /// </summary>
    public static async Task<int> AcceptTermsAsync(DemoModules modules, IReadOnlyList<InventedMember> members, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        Check(members);
        await using var scope = modules.Scope();
        var registered = await RegisteredAsync(scope, members, cancellationToken);
        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<IdentityDb>>().CreateDbContextAsync(cancellationToken);
        var ids = registered.Select(m => m.Id).ToList();
        var accepted = new Dictionary<Guid, string>();
        foreach (var part in ids.Chunk(Chunk))
        {
            foreach (var row in await db.Consents.AsNoTracking().Where(c => part.Contains(c.UserId) && c.Kind == ConsentKinds.Terms && c.WithdrawnAt == null)
                         .Select(c => new { c.UserId, c.TextVersion }).ToListAsync(cancellationToken))
            {
                if (!accepted.TryGetValue(row.UserId, out var version) || string.CompareOrdinal(row.TextVersion, version) > 0)
                {
                    accepted[row.UserId] = row.TextVersion;
                }
            }
        }

        var due = registered.Where(m => TermsOfUse.NeedsAcceptance(accepted.GetValueOrDefault(m.Id))).ToList();
        db.Consents.AddRange(due.Select(m => Consent(m, ConsentKinds.Terms, TermsOfUse.Version)));
        await db.SaveChangesAsync(cancellationToken);
        return due.Count;
    }

    /// <summary>
    /// Design 6.5: gives the positions consent text in force to those of <paramref name="members"/> that hold the consent only to
    /// an older text, not withdrawn (the module's <see cref="IParticipants"/> says whether the one in force is held), dated like
    /// their other consents, so demonstration accounts made before a new wording keep counting as consenting. As a person giving
    /// it again does, the older row stays; an account that withdrew it, or never gave it, is left as it is. Repeatable. Returns
    /// how many gave it now.
    /// </summary>
    public static async Task<int> GivePositionConsentAsync(DemoModules modules, IReadOnlyList<InventedMember> members, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        Check(members);
        await using var scope = modules.Scope();
        var facts = await DemoModules.Get<IParticipants>(scope).FindManyAsync(members.Select(m => m.Id).ToList(), cancellationToken);
        var without = members.Where(m => facts.TryGetValue(m.Id, out var f) && !f.HasPositionConsent).ToList();
        if (without.Count == 0)
        {
            return 0;
        }

        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<IdentityDb>>().CreateDbContextAsync(cancellationToken);
        var live = new HashSet<Guid>();
        foreach (var part in without.Select(m => m.Id).Chunk(Chunk))
        {
            live.UnionWith(await db.Consents.AsNoTracking().Where(c => part.Contains(c.UserId) && c.Kind == PositionConsent.Kind && c.WithdrawnAt == null)
                .Select(c => c.UserId).ToListAsync(cancellationToken));
        }

        var due = without.Where(m => live.Contains(m.Id)).ToList();
        db.Consents.AddRange(due.Select(m => Consent(m, PositionConsent.Kind, PositionConsent.TextVersion)));
        await db.SaveChangesAsync(cancellationToken);
        return due.Count;
    }

    private static async Task<List<InventedMember>> RegisteredAsync(AsyncServiceScope scope, IReadOnlyList<InventedMember> members, CancellationToken ct)
    {
        var facts = await DemoModules.Get<IParticipants>(scope).FindManyAsync(members.Select(m => m.Id).ToList(), ct);
        return members.Where(m => facts.ContainsKey(m.Id)).ToList();
    }

    private static Consent Consent(InventedMember member, string kind, string version) => new()
    {
        Id = Guid.CreateVersion7(member.MemberSince),
        UserId = member.Id,
        Kind = kind,
        TextVersion = version,
        GivenAt = member.MemberSince,
    };

    private static async Task SaveAsync(IdentityDb db, CancellationToken ct)
    {
        db.ChangeTracker.DetectChanges();
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    private static void Check(IReadOnlyList<InventedMember> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        if (members.Any(m => !m.Email.EndsWith("@" + Domain, StringComparison.Ordinal)))
        {
            throw new ArgumentException($"Invented members must have addresses on {Domain}.", nameof(members));
        }
    }
}
