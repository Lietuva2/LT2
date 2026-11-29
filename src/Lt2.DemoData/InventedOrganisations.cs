using Lt2.Appeals.Domain;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.DemoData;

/// <summary>An invented organisation's statement on a bill, for the demonstration data.</summary>
public sealed record InventedStatement(string BillNumber, string Stance, string Text, string? Link, int? Goal);

/// <summary>
/// An invented organisation for the demonstration data (design 8.14.14): its profile, how it is confirmed
/// (<c>domain</c>, <c>moderator</c> or null), its one representative (an invented account with no side anywhere) and its
/// statement.
/// </summary>
public sealed record InventedOrganisationSpec(
    string Slug, string Name, string Description, string? Website, string? ConfirmedBy, Guid RepresentativeUserId, InventedStatement Statement);

/// <summary>
/// The demonstration's invented organisations (<c>--demo-appeal</c>, <c>--demo-activity</c>, under their refusals), written
/// through the Appeals module's model and checked by its rules (<see cref="OrganisationRules"/>), so "Organizacijų pozicijos"
/// can be seen.
/// </summary>
public static class InventedOrganisations
{
    /// <summary>Writes each organisation that is not there yet (by its slug); returns how many were created.</summary>
    public static async Task<int> SeedAsync(DemoModules modules, IReadOnlyList<InventedOrganisationSpec> specs, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(specs);
        await using var scope = modules.Scope();
        await using var db = await InventedRecord.Context(scope, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var created = 0;
        var n = 0;
        foreach (var spec in specs)
        {
            n++;
            if (OrganisationRules.CheckStatement(spec.Statement.Stance, spec.Statement.Text, spec.Statement.Link, spec.Statement.Goal, SettingKeys.TextsMaxLength.Default) is not null
                || OrganisationRules.CheckName(spec.Name) is not null)
            {
                throw new ArgumentException($"Invented organisation {spec.Slug} breaks a rule.", nameof(specs));
            }

            if (await db.Organisations.AnyAsync(o => o.Slug == spec.Slug, cancellationToken))
            {
                continue;
            }

            var registered = at.AddDays(-20 + n);
            var id = Guid.CreateVersion7(registered);
            db.Organisations.Add(new Organisation
            {
                Id = id,
                Slug = spec.Slug,
                Name = spec.Name,
                NameKey = OrganisationRules.NameKey(spec.Name),
                Description = spec.Description,
                Website = spec.Website,
                RegisteredByUserId = spec.RepresentativeUserId,
                RegisteredAt = registered,
                Status = OrganisationStatuses.Active,
                ConfirmedBy = spec.ConfirmedBy,
                ConfirmedDomain = spec.ConfirmedBy == ConfirmationKinds.Domain ? OrganisationRules.WebsiteHost(spec.Website) : null,
                ConfirmedAt = spec.ConfirmedBy is null ? null : registered.AddDays(1),
                ConfirmationNote = spec.ConfirmedBy == ConfirmationKinds.Moderator ? "Demonstraciniai duomenys." : null,
                SeenAt = registered,
                ScreeningFlags = [],
                ChangedAt = registered,
            });
            db.OrganisationRepresentatives.Add(new OrganisationRepresentative
            {
                Id = Guid.CreateVersion7(registered),
                OrganisationId = id,
                UserId = spec.RepresentativeUserId,
                GrantedAt = registered,
            });
            var published = registered.AddDays(2);
            db.OrganisationStatements.Add(new OrganisationStatement
            {
                Id = Guid.CreateVersion7(published),
                OrganisationId = id,
                BillNumber = spec.Statement.BillNumber,
                Stance = spec.Statement.Stance,
                Text = spec.Statement.Text,
                Link = spec.Statement.Link,
                Goal = spec.Statement.Goal,
                Status = StatementStatuses.Published,
                ScreeningFlags = [],
                SeenAt = published,
                PublishedAt = published,
                FirstPublicAt = published,
                WrittenByUserId = spec.RepresentativeUserId,
            });
            await db.SaveChangesAsync(cancellationToken);
            created++;
        }

        await transaction.CommitAsync(cancellationToken);
        return created;
    }
}
