using System.Net.Http.Headers;
using System.Text;
using Lt2.Notifications.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lt2.Notifications.Push;

/// <summary>
/// Sends the waiting notifications to the browsers' push services (design 8.34). A short statement takes a batch and moves its
/// next try past <see cref="Lease"/>, so no transaction is open while a push service answers and two workers never send the same
/// message; then each is looked at once more and sent, several at once, and deleted, or left for a later try. A worker that stops in between sends the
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

        var participants = scope.ServiceProvider.GetRequiredService<IParticipants>();
        var tried = new Tried[batch.Count];
        await Parallel.ForAsync(0, batch.Count, new ParallelOptions { MaxDegreeOfParallelism = Senders, CancellationToken = cancellationToken }, async (i, ct) =>
            tried[i] = await TryAsync(contexts, participants, batch[i], ct));

        // Only the registration it was sent to: the browser may have been turned on for another account since.
        var gone = new List<string>();
        foreach (var device in tried.Where(t => t.Outcome == PushOutcome.DeviceGone).Select(t => t.Device!).DistinctBy(d => d.Id))
        {
            if (await db.PushDevices.Where(d => d.Id == device.Id && d.UserId == device.UserId && d.AddedAt == device.AddedAt).ExecuteDeleteAsync(cancellationToken) > 0)
            {
                gone.Add(device.Id);
            }
        }

        gone.AddRange(await RefusedAsync(db, Devices(PushOutcome.Sent), Devices(PushOutcome.Refused), now, cancellationToken));
        var done = tried.Where(t => t.Outcome is PushOutcome.Sent or PushOutcome.Refused or PushOutcome.Dropped).Select(t => t.Message.Id).ToList();
        await db.PushMessages.Where(m => done.Contains(m.Id)).ExecuteDeleteAsync(cancellationToken);
        var after = clock.GetUtcNow();
        foreach (var later in tried.Where(t => t.Outcome == PushOutcome.Retry).GroupBy(t => PushRules.MayGoAt(t.Message.Welcome, after + PushRules.RetryAfter(t.Message.Attempts)), t => t.Message.Id))
        {
            var due = later.Key;
            var waiting = later.ToList();
            await db.PushMessages.Where(m => waiting.Contains(m.Id)).ExecuteUpdateAsync(s => s.SetProperty(m => m.DueAt, due), cancellationToken);
        }

        // Put off into the night (design 8.34.1): these wait for the morning, and were not tried.
        if (tried.Where(t => t.Outcome == PushOutcome.Night).Select(t => t.Message.Id).ToList() is { Count: > 0 } night)
        {
            var morning = PushRules.MayGoAt(welcome: false, after);
            await db.PushMessages.Where(m => night.Contains(m.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.DueAt, morning).SetProperty(m => m.Attempts, m => m.Attempts - 1), cancellationToken);
        }

        logger.LogInformation(
            "Phone notifications: {Sent} sent, {Later} to be tried again, {Night} wait for the morning, {Refused} refused, {Dropped} not sent any more, {Gone} devices gone",
            Count(PushOutcome.Sent), Count(PushOutcome.Retry), Count(PushOutcome.Night), Count(PushOutcome.Refused), Count(PushOutcome.Dropped), gone.Count);
        return batch.Count;

        int Count(PushOutcome outcome) => tried.Count(t => t.Outcome == outcome);

        List<string> Devices(PushOutcome outcome) => tried.Where(t => t.Outcome == outcome).Select(t => t.Device!.Id).Distinct().ToList();
    }

    /// <summary>What came of one message, and the device as it was when it was sent to; null when it was not tried.</summary>
    private sealed record Tried(PushMessage Message, PushOutcome Outcome, PushDevice? Device = null);

    /// <summary>
    /// Sends one message, if it may still go: looked at just before it does, since a batch takes a while and a message may have
    /// waited hours for its try. A message goes with its device (removed, or turned on for another account), nothing goes to a
    /// person who is locked or no longer a member (design 8.34.1), and no news goes outside the hours.
    /// </summary>
    private async Task<Tried> TryAsync(IDbContextFactory<NotificationsDb> contexts, IParticipants participants, PushMessage message, CancellationToken cancellationToken)
    {
        PushDevice? device;
        await using (var db = await contexts.CreateDbContextAsync(cancellationToken))
        {
            device = await db.PushMessages.AsNoTracking().Where(m => m.Id == message.Id)
                .Join(db.PushDevices, m => m.DeviceId, d => d.Id, (_, d) => d).FirstOrDefaultAsync(cancellationToken);
        }

        if (device is null || await participants.FindAsync(device.UserId, cancellationToken) is not { IsLocked: false })
        {
            return new Tried(message, PushOutcome.Dropped);
        }

        var now = clock.GetUtcNow();
        return PushRules.MayGoAt(message.Welcome, now) > now
            ? new Tried(message, PushOutcome.Night)
            : new Tried(message, await SendAsync(device, message, now, cancellationToken), device);
    }

    /// <summary>
    /// Notes since when a device's push service has refused everything, forgets it once that has lasted
    /// <see cref="PushRules.RefusedFor"/> (its messages go with it), and clears the note when one was taken; returns the forgotten.
    /// </summary>
    private static async Task<List<string>> RefusedAsync(NotificationsDb db, List<string> taken, List<string> refused, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await db.PushDevices.Where(d => taken.Contains(d.Id) && d.RefusedSince != null)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.RefusedSince, (DateTimeOffset?)null), cancellationToken);
        if (refused.Except(taken).ToList() is not { Count: > 0 } devices)
        {
            return [];
        }

        await db.PushDevices.Where(d => devices.Contains(d.Id) && d.RefusedSince == null)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.RefusedSince, now), cancellationToken);
        var since = now - PushRules.RefusedFor;
        var over = await db.PushDevices.Where(d => devices.Contains(d.Id) && d.RefusedSince <= since).Select(d => d.Id).ToListAsync(cancellationToken);
        await db.PushDevices.Where(d => over.Contains(d.Id)).ExecuteDeleteAsync(cancellationToken);
        return over;
    }

    private async Task<PushOutcome> SendAsync(PushDevice device, PushMessage message, DateTimeOffset now, CancellationToken cancellationToken)
    {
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
