using System.Data.Common;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lt2.Appeals.Application;

/// <summary>
/// <see cref="IOrganisationRoles"/> (design 8.5.4, owner 2026-12-14): at the take-over the MP's own account stops representing
/// organisations, as leaving does (its unused links go too), and is refused while it is the only representative of one that
/// is not closed. Each organisation is changed under its own lock, the one leaving and removal take, so the count of the
/// others holds.
/// </summary>
internal sealed class OrganisationRoles(IDbContextFactory<AppealsDb> contexts, TimeProvider clock) : IOrganisationRoles
{
    public async Task<bool> IsOnlyRepresentativeAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await OnlyRepresentativeOf(db, userId).AnyAsync(cancellationToken);
    }

    public async Task<bool> RepresentsAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from r in db.OrganisationRepresentatives
                      join o in db.Organisations on r.OrganisationId equals o.Id
                      where r.UserId == userId && r.EndedAt == null && o.Status != OrganisationStatuses.Closed
                      select r.Id).AnyAsync(cancellationToken);
    }

    public async Task<int?> EndAllAsync(Guid userId, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (transaction is not NpgsqlTransaction { Connection: { } connection } npgsql)
        {
            throw new ArgumentException("Ending representative roles needs a PostgreSQL transaction.", nameof(transaction));
        }

        await using var db = new AppealsDb(AppealsDb.Options(connection));
        await db.Database.UseTransactionAsync(npgsql, cancellationToken);
        var mine = await db.OrganisationRepresentatives.AsNoTracking()
            .Where(r => r.UserId == userId && r.EndedAt == null)
            .Select(r => r.OrganisationId)
            .Distinct()
            .OrderBy(id => id)
            .ToListAsync(cancellationToken);
        foreach (var id in mine)
        {
            await AdvisoryLocks.OrganisationAsync(db, id, cancellationToken);
        }

        if (await OnlyRepresentativeOf(db, userId).AnyAsync(cancellationToken))
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var ended = await db.OrganisationRepresentatives.Where(r => r.UserId == userId && r.EndedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.EndedAt, now), cancellationToken);
        await db.OrganisationInvites.Where(i => i.CreatedByUserId == userId && i.UsedAt == null).ExecuteDeleteAsync(cancellationToken);
        return ended;
    }

    /// <summary>The organisations, not closed, of which the account is the only current representative.</summary>
    private static IQueryable<Guid> OnlyRepresentativeOf(AppealsDb db, Guid userId) =>
        from r in db.OrganisationRepresentatives
        join o in db.Organisations on r.OrganisationId equals o.Id
        where r.UserId == userId && r.EndedAt == null && o.Status != OrganisationStatuses.Closed
            && !db.OrganisationRepresentatives.Any(x => x.OrganisationId == r.OrganisationId && x.EndedAt == null && x.UserId != userId)
        select o.Id;
}
