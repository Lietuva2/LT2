using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;

namespace Lt2.Identity.Application.Pledges;

/// <summary>
/// The worker's monthly emails (design 8.30.4; owner, 2026-12-05): once the pay link went out (open) or the campaign closed
/// reached, each monthly pledge with something still to come and an address gets the ask to pay its month a calendar month after
/// its last such email. Only where Paysera is offered (the worker knows it from <c>Paysera:ClientId</c>;
/// it holds no secret and calls nothing). One transaction per campaign, under its lock. Logs counts only.
/// </summary>
internal sealed class PledgeMonthlyHandler(IDbContextFactory<IdentityDb> contexts, IOutbox outbox, IConfiguration configuration, TimeProvider clock) : IPledgeMonthly
{
    public async Task<int> SendAsync(CancellationToken cancellationToken)
    {
        if (!PayseraConfiguration.IsOffered(configuration))
        {
            return 0;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var ids = await db.PledgeCampaigns.AsNoTracking()
            .Where(c => (c.ClosedAt == null && c.PayLinkSentAt != null) || c.Outcome == CampaignOutcomes.Reached)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);
        var sent = 0;
        foreach (var id in ids)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await IdentityLocks.PledgeCampaignAsync(db, id, cancellationToken);
            var campaign = await db.PledgeCampaigns.FirstAsync(c => c.Id == id, cancellationToken);
            var open = campaign.ClosedAt is null;
            var now = clock.GetUtcNow();
            var pledges = await db.Pledges
                .Where(p => p.CampaignId == id && p.Kind == PledgeKinds.Monthly && (open || p.KeepUntil != null) && (p.Email != null || p.UserId != null))
                .ToListAsync(cancellationToken);
            var due = pledges.Where(p => PledgeRules.MonthlyDue(p.Kind, PledgeRules.Outstanding(p.Amount, p.Kind, p.Months, p.Paid), p.RemindedAt, now)).ToList();
            var messages = await PledgeHandlers.PayLinkEmailsAsync(db, campaign, due, monthly: true, now, online: true, cancellationToken);
            if (messages.Count > 0)
            {
                await outbox.EnqueueManyAsync(messages, transaction.GetDbTransaction(), cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            db.ChangeTracker.Clear();
            sent += messages.Count;
        }

        return sent;
    }
}
