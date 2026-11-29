using System.Text.Json;
using Lt2.Notifications.Digests;
using Lt2.Notifications.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.DemoData;

/// <summary>One bill of an invented past summary, frozen as the summary would have frozen it (design 8.4, 8.19.2).</summary>
public sealed record InventedDigestItem(
    Guid RecordId,
    string BillNumber,
    string BillTitle,
    int For,
    int ForOlderThan30Days,
    int Against,
    int AgainstOlderThan30Days,
    int ForReasons,
    int AgainstReasons,
    IReadOnlyList<DigestReason> Reasons);

/// <summary>One invented past weekly summary: its Monday, when it went (07:00 Vilnius) and its bills in their order.</summary>
public sealed record InventedDigestRun(Guid Id, DateOnly Monday, DateTimeOffset At, IReadOnlyList<InventedDigestItem> Items);

/// <summary>
/// The trial's invented past summaries (<c>--demo-activity</c>, design 8.26.5), under its refusals: weekly summaries stored as
/// dry runs only, as a summary made while sending is off is stored (8.19.7), with each recipient MP's delivery row as a dry run,
/// through the Notifications module's model. Never <c>sent</c>, never an outbox row: nothing can be sent from them.
/// </summary>
public static class InventedDigests
{
    /// <summary>
    /// Writes each run whose week has no summary yet (a week that has one, of any status, is left as it is, as the weekly
    /// rule leaves it). Returns how many runs were written.
    /// </summary>
    public static async Task<int> WriteDryRunsAsync(
        DemoModules modules, IReadOnlyList<InventedDigestRun> runs, IReadOnlyList<(string Slug, long SeimasPersonId)> mps, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(mps);
        await using var scope = modules.Scope();
        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<NotificationsDb>>().CreateDbContextAsync(cancellationToken);
        var written = 0;
        foreach (var run in runs.Where(r => r.Items.Count > 0))
        {
            var next = run.Monday.AddDays(7);
            if (await db.DigestRuns.AnyAsync(r => r.Kind == DigestRules.Weekly && r.RunDate >= run.Monday && r.RunDate < next, cancellationToken))
            {
                continue;
            }

            db.DigestRuns.Add(new DigestRun
            {
                Id = run.Id,
                Kind = DigestRules.Weekly,
                RunDate = run.Monday,
                CreatedAt = run.At.AddHours(-24),
                DueAt = run.At,
                Status = DigestRunStatuses.DryRun,
                MpCount = mps.Count,
                SentAt = run.At,
                SentCount = 0,
            });
            db.DigestItems.AddRange(run.Items.Select((item, i) => new DigestItem
            {
                Id = Guid.CreateVersion7(run.At.AddMinutes(i)),
                RunId = run.Id,
                Position = i + 1,
                RecordId = item.RecordId,
                BillNumber = item.BillNumber,
                BillTitle = item.BillTitle,
                ForCount = item.For,
                ForOlderThan30Days = item.ForOlderThan30Days,
                AgainstCount = item.Against,
                AgainstOlderThan30Days = item.AgainstOlderThan30Days,
                ForReasonCount = item.ForReasons,
                AgainstReasonCount = item.AgainstReasons,
                Reasons = JsonSerializer.Serialize(item.Reasons, JsonSerializerOptions.Web),
                Organisations = "[]",
            }));
            db.DigestDeliveries.AddRange(mps.Select(mp => new DigestDelivery
            {
                RunId = run.Id,
                MpSlug = mp.Slug,
                Recipient = Recipients.Official,
                OfficeUserId = Guid.Empty,
                SeimasPersonId = mp.SeimasPersonId,
                Status = DeliveryStatuses.DryRun,
                PartyNumbers = "[]",
            }));
            await db.SaveChangesAsync(cancellationToken);
            written++;
        }

        return written;
    }
}
