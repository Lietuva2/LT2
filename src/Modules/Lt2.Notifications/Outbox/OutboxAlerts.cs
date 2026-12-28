using Lt2.Notifications.Alerts;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Lt2.Notifications.Outbox;

/// <summary>What a stream looks like now, for <see cref="OutboxAlertRules"/>.</summary>
/// <param name="Stream">One of <see cref="EmailStreams.All"/>.</param>
/// <param name="WaitingSince">Since when its longest-waiting due email waits; null when none is due.</param>
/// <param name="LastSentAt">When an email last went on it, within the time sends are kept; null when none did.</param>
/// <param name="AtCeiling">Whether it has sent its daily ceiling (design 8.19.3), so its emails wait on purpose.</param>
internal sealed record StreamState(string Stream, DateTimeOffset? WaitingSince, DateTimeOffset? LastSentAt, bool AtCeiling);

/// <summary>When sending email counts as stopped (design 9.4): pure rules over the outbox's state.</summary>
internal static class OutboxAlertRules
{
    /// <summary>How long the worker may go without looking for due emails: longer than a deploy's restart.</summary>
    public static readonly TimeSpan WorkerSilence = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long a due code may wait: past one pause for an unreachable mail server (<see cref="Transports.SmtpRefusals.UnreachablePause"/>),
    /// well inside the ten minutes a code is good for.
    /// </summary>
    public static readonly TimeSpan CodeWait = TimeSpan.FromMinutes(3);

    /// <summary>How long emails of another stream may wait while none of them goes; a long batch that is going is no alert.</summary>
    public static readonly TimeSpan StandStill = TimeSpan.FromMinutes(30);

    /// <summary>How long one email of another stream may wait whatever goes meanwhile: the daily ceiling's own window.</summary>
    public static readonly TimeSpan LongestWait = StreamCeilings.Window;

    /// <summary>
    /// How many emails that gave up in <see cref="FailedWindow"/> are more than chance. An address refused for good is not among
    /// them, unless such refusals come in an unbroken run (<see cref="Transports.SmtpRefusals.IsDeadMailbox"/>).
    /// </summary>
    public const int FailedLimit = 5;

    public static readonly TimeSpan FailedWindow = TimeSpan.FromHours(24);

    /// <summary>The words of <see cref="EmailAlertCodes"/> for what has stopped, the worker first; empty when all is well.</summary>
    public static IReadOnlyList<string> Stopped(DateTimeOffset now, DateTimeOffset? workerSeenAt, IEnumerable<StreamState> streams, long gaveUp)
    {
        var stopped = new List<string>();
        if (workerSeenAt is not { } seen || now - seen >= WorkerSilence)
        {
            stopped.Add(EmailAlertCodes.Worker);
        }

        stopped.AddRange(streams.Where(s => IsStopped(now, s)).Select(s => CodeOf(s.Stream)));
        if (gaveUp >= FailedLimit)
        {
            stopped.Add(EmailAlertCodes.Failed);
        }

        return stopped;
    }

    private static bool IsStopped(DateTimeOffset now, StreamState stream)
    {
        if (stream.WaitingSince is not { } waitingSince)
        {
            return false;
        }

        if (stream.Stream == EmailStreams.Codes)
        {
            // Somebody waits for each code, so other codes going, or a ceiling reached, is no excuse.
            return now - waitingSince >= CodeWait;
        }

        if (now - waitingSince >= LongestWait)
        {
            return true;
        }

        var stillSince = stream.LastSentAt is { } sent && sent > waitingSince ? sent : waitingSince;
        return !stream.AtCeiling && now - stillSince >= StandStill;
    }

    private static string CodeOf(string stream) => stream switch
    {
        EmailStreams.Codes => EmailAlertCodes.Codes,
        EmailStreams.Notices => EmailAlertCodes.Notices,
        EmailStreams.Mp => EmailAlertCodes.Mp,
        EmailStreams.Alerts => EmailAlertCodes.Alerts,
        _ => throw new ArgumentOutOfRangeException(nameof(stream), stream, "Unknown email stream."),
    };
}

/// <summary>Reads the outbox's state for <see cref="OutboxAlertRules"/>, in the web host too: the worker may be what has stopped.</summary>
internal sealed class OutboxHealth(NpgsqlDataSource dataSource, IServiceScopeFactory scopes, TimeProvider clock) : IOutboxHealth
{
    public async Task<IReadOnlyList<string>> StoppedAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        DateTimeOffset? workerSeenAt = null;
        var gaveUp = 0L;
        var waiting = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var sent = new Dictionary<string, (DateTimeOffset Last, long Count)>(StringComparer.Ordinal);

        await using (var batch = dataSource.CreateBatch())
        {
            // A row written after its due time waits from when it was written. A code between two failed attempts still waits, since it
            // was first due. One that expired or was replaced unsent counts as waiting until one goes: the codes are no less stopped
            // because nobody has asked for another, or because somebody has.
            var due = new NpgsqlBatchCommand(
                """
                SELECT kind, min(CASE WHEN kind = ANY(@codeKinds) THEN coalesce(waiting_since, greatest(due_at, created_at)) ELSE greatest(due_at, created_at) END)
                FROM notify.outbox
                WHERE (failed_at IS NULL AND (due_at <= @now OR (waiting_since IS NOT NULL AND kind = ANY(@codeKinds))))
                    OR (failed_at > @failedSince AND useful_until <= @now
                        AND failed_at > coalesce((SELECT max(sent_at) FROM notify.stream_send WHERE stream = @codes), '-infinity'))
                GROUP BY kind
                """);
            due.Parameters.AddWithValue("now", now);
            due.Parameters.AddWithValue("codes", EmailStreams.Codes);
            due.Parameters.AddWithValue("codeKinds", OutboxDispatcher.FirstKinds);
            due.Parameters.AddWithValue("failedSince", now - OutboxAlertRules.FailedWindow);
            batch.BatchCommands.Add(due);

            var sends = new NpgsqlBatchCommand(
                "SELECT stream, max(sent_at), count(*) FILTER (WHERE sent_at > @since) FROM notify.stream_send GROUP BY stream");
            sends.Parameters.AddWithValue("since", now - StreamCeilings.Window);
            batch.BatchCommands.Add(sends);

            var rest = new NpgsqlBatchCommand(
                "SELECT (SELECT good_at FROM notify.pulse WHERE name = @pulse), (SELECT count(*) FROM notify.outbox WHERE failed_at > @failedSince AND last_error IS DISTINCT FROM @replaced)");
            rest.Parameters.AddWithValue("replaced", OutboxWriter.Replaced);
            rest.Parameters.AddWithValue("pulse", Pulse.Outbox);
            rest.Parameters.AddWithValue("failedSince", now - OutboxAlertRules.FailedWindow);
            batch.BatchCommands.Add(rest);

            await using var reader = await batch.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                // A kind without a stream fails like one without a template, and is then counted as given up.
                var kind = reader.GetString(0);
                if (EmailStreams.Kinds.Contains(kind))
                {
                    var stream = EmailStreams.Of(kind);
                    var since = reader.GetFieldValue<DateTimeOffset>(1);
                    waiting[stream] = waiting.TryGetValue(stream, out var earlier) && earlier < since ? earlier : since;
                }
            }

            await reader.NextResultAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                sent[reader.GetString(0)] = (reader.GetFieldValue<DateTimeOffset>(1), reader.GetInt64(2));
            }

            await reader.NextResultAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            workerSeenAt = await reader.IsDBNullAsync(0, cancellationToken) ? null : reader.GetFieldValue<DateTimeOffset>(0);
            gaveUp = reader.GetInt64(1);
        }

        var streams = new List<StreamState>();
        await using var scope = scopes.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISettings>();
        foreach (var stream in EmailStreams.All)
        {
            var ceiling = await StreamCeilings.OfAsync(stream, settings, cancellationToken);
            DateTimeOffset? lastSent = null;
            var count = 0;
            if (sent.TryGetValue(stream, out var sends))
            {
                lastSent = sends.Last;
                count = (int)Math.Min(int.MaxValue, sends.Count);
            }

            streams.Add(new StreamState(
                stream, waiting.TryGetValue(stream, out var since) ? since : null, lastSent, StreamCeilings.Reached(ceiling, count)));
        }

        return OutboxAlertRules.Stopped(now, workerSeenAt, streams, gaveUp);
    }
}
