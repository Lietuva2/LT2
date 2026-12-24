using System.Data.Common;
using System.Text.Json;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// An administrator set the day from which speaking for an organisation needs a confirmed identity and a passkey (design 6.2): each
/// representative of each organisation that is not closed is told by email, in the setting's own transaction. Taking the day away
/// tells nobody. Who already meets it is not known here, so the email says that they need do nothing.
/// </summary>
internal sealed class RepresentativeNotices(IDbContextFactory<AppealsDb> contexts, OrganisationReads reads, IOutbox outbox) : ISettingEffect
{
    public async Task ChangedAsync(string key, JsonElement value, DbTransaction transaction, CancellationToken cancellationToken)
    {
        if (key != SettingKeys.IdentityRepresentativesFrom.Name
            || !SettingKeys.IdentityRepresentativesFrom.TryRead(value, out var typed)
            || SettingKeys.DateOf(typed) is not { } from)
        {
            return;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var organisations = await db.Organisations.AsNoTracking()
            .Where(o => o.Status != OrganisationStatuses.Closed)
            .Select(o => new { o.Id, o.Name, o.Slug })
            .ToListAsync(cancellationToken);
        foreach (var o in organisations)
        {
            foreach (var address in await reads.RepresentativeAddressesAsync(db, o.Id, cancellationToken))
            {
                await outbox.EnqueueAsync(
                    OutboxMessage.Create(
                        MessageKinds.OrganisationNoticeEmail,
                        new OrganisationNoticeEmail(address, OrganisationNotices.RepresentativesFrom, o.Name, "/o/" + o.Slug, null, null, From: from)),
                    transaction,
                    cancellationToken);
            }
        }
    }
}
