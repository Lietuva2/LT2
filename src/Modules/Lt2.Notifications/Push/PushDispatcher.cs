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

        var gone = await OfAsync(db, ForgetGone, Devices(PushOutcome.DeviceGone), now, cancellationToken);
        gone += await RefusedAsync(db, Devices(PushOutcome.Sent), Devices(PushOutcome.Refused), now, cancellationToken);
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
            Count(PushOutcome.Sent), Count(PushOutcome.Retry), Count(PushOutcome.Night), Count(PushOutcome.Refused), Count(PushOutcome.Dropped), gone);
        return batch.Count;

        int Count(PushOutcome outcome) => tried.Count(t => t.Outcome == outcome);

        List<Registration> Devices(PushOutcome outcome) =>
            tried.Where(t => t.Outcome == outcome).Select(t => new Registration(t.Device!.Id, t.Device.UserId, t.Device.AddedAt)).Distinct().ToList();
    }

    /// <summary>
    /// The device as it was when a message was sent to it. The browser may have been turned on for another account while the push
    /// service answered: its row has the same id then, and the answer says nothing about it.
    /// </summary>
    private sealed record Registration(string Id, Guid UserId, DateTimeOffset AddedAt);

    /// <summary>
    /// The devices (<c>d</c>) that are still the registrations a statement of <see cref="OfAsync"/> is given; its further conditions
    /// are looked at together with these, as the row is when it is changed.
    /// </summary>
    private const string StillThese = "unnest({0}, {1}, {2}) AS s(id, user_id, added_at) WHERE d.id = s.id AND d.user_id = s.user_id AND d.added_at = s.added_at";

    private const string ForgetGone = $"DELETE FROM notify.push_device d USING {StillThese}";
    private const string NoteTaken = $"UPDATE notify.push_device d SET refused_since = NULL FROM {StillThese} AND d.refused_since IS NOT NULL";
    private const string NoteRefused = $"UPDATE notify.push_device d SET refused_since = {{3}} FROM {StillThese} AND d.refused_since IS NULL";
    private const string ForgetRefused = $"DELETE FROM notify.push_device d USING {StillThese} AND d.refused_since <= {{3}}";

    /// <summary>Runs one of the statements above on the devices sent to, with <paramref name="at"/> as its time; returns how many it changed.</summary>
    private static async Task<int> OfAsync(NotificationsDb db, string statement, List<Registration> sentTo, DateTimeOffset at, CancellationToken cancellationToken) =>
        sentTo.Count == 0
            ? 0
            : await db.Database.ExecuteSqlRawAsync(
                statement,
                [sentTo.Select(d => d.Id).ToArray(), sentTo.Select(d => d.UserId).ToArray(), sentTo.Select(d => d.AddedAt).ToArray(), at],
                cancellationToken);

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
    /// <see cref="PushRules.RefusedFor"/> (its messages go with it), and clears the note when one was taken; returns how many were forgotten.
    /// </summary>
    private static async Task<int> RefusedAsync(NotificationsDb db, List<Registration> taken, List<Registration> refused, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await OfAsync(db, NoteTaken, taken, now, cancellationToken);
        var devices = refused.Except(taken).ToList();
        await OfAsync(db, NoteRefused, devices, now, cancellationToken);
        return await OfAsync(db, ForgetRefused, devices, now - PushRules.RefusedFor, cancellationToken);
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
