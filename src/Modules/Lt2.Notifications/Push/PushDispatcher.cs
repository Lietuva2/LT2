using System.Net.Http.Headers;
using System.Text;
using Lt2.Notifications.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lt2.Notifications.Push;

/// <summary>
/// Sends the waiting notifications to the browsers' push services (design 8.34). A short statement takes a batch and moves its
/// next try past <see cref="Lease"/>, so no transaction is open while a push service answers and two workers never send the same
/// message; then each is sent, several at once, and deleted, or left for a later try. A worker that stops in between sends the
/// message again after the lease, and the phone shows it once (its tag). Logs carry counts, the push service and its status:
/// never a device, a person or a text.
/// </summary>
internal sealed class PushDispatcher(
    IServiceScopeFactory scopes, IHttpClientFactory clients, PushKeys keys, TimeProvider clock, ILogger<PushDispatcher> logger) : IPushDispatcher
{
    public const string HttpClientName = "push";

    internal static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    private const int BatchSize = 50;
    private const int Senders = 10;

    public async Task<int> DispatchDueAsync(CancellationToken cancellationToken)
    {
        if (keys.PublicKey is null)
        {
            return 0;
        }

        await using var scope = scopes.CreateAsyncScope();
        var contexts = scope.ServiceProvider.GetRequiredService<IDbContextFactory<NotificationsDb>>();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        await db.PushMessages.Where(m => m.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
        var batch = await db.PushMessages
            .FromSqlRaw(
                """
                UPDATE notify.push_message SET due_at = {1}, attempts = attempts + 1
                WHERE id IN (SELECT id FROM notify.push_message WHERE due_at <= {0} ORDER BY due_at LIMIT {2} FOR UPDATE SKIP LOCKED)
                RETURNING *
                """,
                now, now + Lease, BatchSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (batch.Count == 0)
        {
            return 0;
        }

        var ids = batch.Select(m => m.DeviceId).Distinct().ToList();
        var devices = await db.PushDevices.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, StringComparer.Ordinal, cancellationToken);
        var answers = new PushOutcome[batch.Count];
        await Parallel.ForAsync(0, batch.Count, new ParallelOptions { MaxDegreeOfParallelism = Senders, CancellationToken = cancellationToken }, async (i, ct) =>
            answers[i] = devices.TryGetValue(batch[i].DeviceId, out var device) ? await SendAsync(device, batch[i], ct) : PushOutcome.DeviceGone);

        var gone = Devices(PushOutcome.DeviceGone);
        await db.PushDevices.Where(d => gone.Contains(d.Id)).ExecuteDeleteAsync(cancellationToken);
        var done = batch.Where((_, i) => answers[i] is PushOutcome.Sent or PushOutcome.Refused).Select(m => m.Id).ToList();
        await db.PushMessages.Where(m => done.Contains(m.Id)).ExecuteDeleteAsync(cancellationToken);
        foreach (var later in batch.Where((_, i) => answers[i] == PushOutcome.Retry).GroupBy(m => m.Attempts))
        {
            var due = clock.GetUtcNow() + PushRules.RetryAfter(later.Key);
            var waiting = later.Select(m => m.Id).ToList();
            await db.PushMessages.Where(m => waiting.Contains(m.Id)).ExecuteUpdateAsync(s => s.SetProperty(m => m.DueAt, due), cancellationToken);
        }

        logger.LogInformation(
            "Phone notifications: {Sent} sent, {Later} to be tried again, {Refused} refused, {Gone} devices gone",
            answers.Count(a => a == PushOutcome.Sent), answers.Count(a => a == PushOutcome.Retry), answers.Count(a => a == PushOutcome.Refused), gone.Count);
        return batch.Count;

        List<string> Devices(PushOutcome outcome) => batch.Where((_, i) => answers[i] == outcome).Select(m => m.DeviceId).Distinct().ToList();
    }

    private async Task<PushOutcome> SendAsync(PushDevice device, PushMessage message, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var endpoint = new Uri(device.Endpoint);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.TryAddWithoutValidation("Authorization", keys.Authorization(endpoint, keys.Site, now));
        request.Headers.TryAddWithoutValidation("TTL", ((long)Math.Max(0, (message.ExpiresAt - now).TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("Urgency", "normal");
        request.Content = new ByteArrayContent(WebPush.Encrypt(Encoding.UTF8.GetBytes(message.Payload), device.P256dh, device.Auth));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Content.Headers.ContentEncoding.Add("aes128gcm");
        try
        {
            using var client = clients.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var outcome = PushRules.OutcomeOf((int)response.StatusCode);
            if (outcome == PushOutcome.Refused)
            {
                // The service's own words may name the device; its status is enough to know what to look at (a key, a size).
                logger.LogError("The push service {Service} refused a notification with {Status}", device.Service, (int)response.StatusCode);
            }

            return outcome;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The exception's message can hold the address: only its kind is logged.
            logger.LogWarning("The push service {Service} could not be reached: {Kind}", device.Service, ex.GetType().Name);
            return PushOutcome.Retry;
        }
    }
}
