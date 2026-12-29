using System.Collections.Concurrent;
using Lt2.Notifications.Alerts;
using Lt2.Notifications.Transports;
using Lt2.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace Lt2.Notifications.Outbox;

/// <summary>
/// Sends due outbox messages in three steps, so no transaction is open while the mail server is talking (design 6.8). A short
/// transaction claims a batch (<c>FOR UPDATE SKIP LOCKED</c>, then <c>claimed_until</c> set to a lease), so several workers never
/// send the same message; the batch's rows are then sent several at once (<see cref="OutboxOptions.Senders"/>), each rendered with
/// its kind's template and sent outside any transaction, over connections kept from batch to batch while messages are due and
/// closed when none are; each is then finished in its own short transaction: deleted on success, rescheduled with backoff on failure, given back untried when the mail server could not be reached. A row that could not be finished, or whose worker stopped, comes due again when its lease runs out: delivery is at
/// least once, and a duplicate is possible only for that one row. Just before a row is started it is read again (<see cref="CurrentAsync"/>),
/// so what was taken out of the outbox after the claim is not sent. Codes go first (design 6.8), so bulk mail cannot hold one past
/// its lifetime: they are claimed first, and a code that comes due while a batch is going out stops the batch after the messages
/// being sent, the rest given back untried. A stream (design 8.19.3) that has sent its daily ceiling, whose sender or account
/// the mail server refused, or whose mail server could not be reached, is left out of the batch for a while: its messages wait
/// untouched while the other streams go on.
/// </summary>
internal sealed class OutboxDispatcher(
    NpgsqlDataSource dataSource,
    IEnumerable<IEmailRenderer> renderers,
    IEmailTransport transport,
    IOptions<OutboxOptions> options,
    MpMail.MailKeys keys,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<OutboxDispatcher> logger) : INotificationsDispatcher, IAsyncDisposable, IDisposable
{
    /// <summary>Kinds on the codes stream: sent before any other due message, so bulk mail cannot hold a code past its lifetime.</summary>
    internal static readonly string[] FirstKinds = EmailStreams.KindsOf(EmailStreams.Codes);

    /// <summary>How long a message that gave up is kept for a person to look at (design 6.8).</summary>
    internal static readonly TimeSpan KeepFailed = TimeSpan.FromDays(30);

    /// <summary>How long the count of sends is kept: the ceiling counts 24 hours, and a day's margin is plenty.</summary>
    internal static readonly TimeSpan KeepSends = TimeSpan.FromDays(2);

    /// <summary>How long a claimed row belongs to the worker that claimed it; after that it is due again to anyone.</summary>
    internal static readonly TimeSpan Lease = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long after the claim a row may still be started. A row not started by then is given back untried, so the send of the
    /// last one started (MailKit's own timeout is two minutes a command) ends well inside the lease and no other worker takes it meanwhile.
    /// </summary>
    internal static readonly TimeSpan StartWithin = TimeSpan.FromMinutes(10);

    /// <summary>How often the worker writes that it is looking for due emails: well inside <see cref="OutboxAlertRules.WorkerSilence"/>.</summary>
    internal static readonly TimeSpan PulseEvery = TimeSpan.FromSeconds(30);

    /// <summary>The emails about the site's own work, sent only to who holds a staff role when they go (design 8.19.2, 9.4).</summary>
    internal static readonly string[] StaffKinds = [MessageKinds.AlertEmail, MessageKinds.AlertTestEmail, MessageKinds.DigestReviewEmail];

    /// <summary>The end of every demonstration address (never a real one).</summary>
    private const string DemoDomain = "@pavyzdys.test";

    private readonly Dictionary<string, IEmailRenderer> _renderers = renderers.ToDictionary(h => h.Kind, StringComparer.Ordinal);

    /// <summary>
    /// Until when each stream is paused because its sender or account was refused or its mail server could not be reached; this
    /// worker's memory, so a restart tries again.
    /// </summary>
    private readonly ConcurrentDictionary<string, DateTimeOffset> _pausedUntil = new(StringComparer.Ordinal);

    /// <summary>The mail connections kept from one batch to the next while the outbox has due messages, one a sender; closed when it has none.</summary>
    private readonly ConcurrentBag<IEmailConnection> _held = [];

    /// <summary>When this worker last wrote its pulse; null before the first.</summary>
    private DateTimeOffset? _pulsedAt;

    public async Task<int> DispatchDueAsync(CancellationToken cancellationToken)
    {
        await PulseAsync(cancellationToken);
        var claimed = await ClaimAsync(cancellationToken);
        if (claimed.Rows.Count == 0)
        {
            // Nothing due: the mail server is not kept waiting on idle connections.
            await CloseAsync();
            return 0;
        }

        var batch = new Batch(claimed);
        try
        {
            var senders = Math.Clamp(options.Value.Senders, 1, claimed.Rows.Count);
            await Task.WhenAll(Enumerable.Range(0, senders).Select(_ => SendRowsAsync(batch, cancellationToken)));
        }
        finally
        {
            // A code came due, the worker is stopping or a sender broke off: the rows not yet started go back untried at once
            // rather than when their lease runs out. A row that was being sent then keeps its lease, since it may have gone.
            while (batch.Next() is { } rest)
            {
                await FinishAsync(rest, (c, t) => ReleaseAsync(c, t, rest, claimed.Lease, CancellationToken.None), CancellationToken.None);
            }
        }

        if (batch.Handled == 0)
        {
            // A batch that sent nothing (its rows all went back) leaves the connections idle as well.
            await CloseAsync();
        }

        return batch.Handled;
    }

    /// <summary>
    /// Writes that a worker is looking for due emails (design 9.4), at most every <see cref="PulseEvery"/>, so the web host can tell
    /// when none does. Of several workers any one keeps the row fresh.
    /// </summary>
    private async Task PulseAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (_pulsedAt is { } last && now - last < PulseEvery)
        {
            return;
        }

        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO notify.pulse (name, good_at, failures) VALUES (@name, @now, 0)
            ON CONFLICT (name) DO UPDATE SET good_at = excluded.good_at
            """);
        command.Parameters.AddWithValue("name", Pulse.Outbox);
        command.Parameters.AddWithValue("now", now);
        await command.ExecuteNonQueryAsync(cancellationToken);
        _pulsedAt = now;
    }

    /// <summary>One sender of a batch: takes the next row until none is left or the batch stops, over a connection of its own.</summary>
    private async Task SendRowsAsync(Batch batch, CancellationToken cancellationToken)
    {
        var claimed = batch.Claimed;
        IEmailConnection? mail = null;
        ClaimedRow? untried = null;
        var whole = false;
        var first = true;
        try
        {
            while (!batch.Stopped && batch.Next() is { } row)
            {
                untried = row;
                var stream = StreamOf(row.Kind);
                if (clock.GetUtcNow() >= claimed.StartBefore || (stream is not null && IsPaused(stream, clock.GetUtcNow())))
                {
                    // The batch ran long, or the server refused the stream's sender or could not be reached earlier in this batch: the row goes back as it was.
                    await FinishAsync(row, (c, t) => ReleaseAsync(c, t, row, claimed.Lease, cancellationToken), cancellationToken);
                    untried = null;
                    continue;
                }

                if (!first && stream != EmailStreams.Codes && await CodesWaitingAsync(claimed, cancellationToken))
                {
                    // A code came due while this batch was going out: the rest goes back untried and the next claim takes the code first.
                    batch.Stop();
                    break;
                }

                // A connection of the run so far, if this worker has one free.
                mail ??= _held.TryTake(out var held) ? held : await transport.ConnectAsync(cancellationToken);
                if (await CurrentAsync(row, claimed.Lease, cancellationToken) is not { } current)
                {
                    // Taken out of the outbox after the claim, or a code that expired (design 6.8): it is not sent.
                    untried = null;
                    continue;
                }

                first = false;
                untried = null;
                batch.Count();
                var outcome = await SendAsync(mail, current, claimed.Lease, stream, cancellationToken);
                if (outcome is (Outcome.SenderRefused or Outcome.RefusalRun or Outcome.Unreachable) && stream is not null)
                {
                    // Not the recipient's fault, or (a run of mailbox refusals) likely not: the stream stops for a while.
                    _pausedUntil[stream] = clock.GetUtcNow() + (outcome == Outcome.Unreachable ? SmtpRefusals.UnreachablePause : SmtpRefusals.StreamPause);
                }
            }

            whole = true;
        }
        finally
        {
            if (!whole)
            {
                batch.Stop();
            }

            if (untried is { } back)
            {
                // Taken from the batch and not started.
                await FinishAsync(back, (c, t) => ReleaseAsync(c, t, back, claimed.Lease, CancellationToken.None), CancellationToken.None);
            }

            // Kept for the next batch of the run; closed if this sender broke off, or if other calls have kept enough meanwhile.
            if (mail is not null)
            {
                if (whole && _held.Count < options.Value.Senders)
                {
                    _held.Add(mail);
                }
                else
                {
                    await mail.DisposeAsync();
                }
            }
        }
    }

    /// <summary>Closes the connections kept between batches when the worker stops.</summary>
    public ValueTask DisposeAsync() => CloseAsync();

    /// <inheritdoc cref="DisposeAsync"/>
    public void Dispose() => CloseAsync().AsTask().GetAwaiter().GetResult();

    private async ValueTask CloseAsync()
    {
        while (_held.TryTake(out var held))
        {
            await held.DisposeAsync();
        }
    }

    /// <summary>
    /// Whether a code is due and unclaimed while a batch is going out (design 6.8: codes go first). Not asked while the codes stream
    /// is held or paused, since such a code would not be claimed and the batch would only stop for nothing.
    /// </summary>
    private async Task<bool> CodesWaitingAsync(Claim claimed, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (claimed.CodesHeld || IsPaused(EmailStreams.Codes, now))
        {
            return false;
        }

        await using var command = dataSource.CreateCommand(
            """
            SELECT EXISTS (
                SELECT 1 FROM notify.outbox
                WHERE failed_at IS NULL AND due_at <= @now AND (claimed_until IS NULL OR claimed_until <= @now) AND kind = ANY(@first))
            """);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("first", NpgsqlDbType.Array | NpgsqlDbType.Text, FirstKinds);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// A claimed row as it is now, asked just before it is started; null when it is not to be sent. Since the claim a newer code may
    /// have replaced it, or an account, a consent or a profile may have taken it, or a part of a gathered email, out of the outbox
    /// (<see cref="IOutbox"/>), or its address may have changed. One whose time ran out is not started either: it is given up once
    /// its lease runs out (<see cref="GiveUpUselessAsync"/>). A staff email to somebody no longer staff is deleted; one
    /// whose address changed while that was asked is looked at again, at its new address. What changes after this read finds the
    /// email already being sent.
    /// </summary>
    private async Task<ClaimedRow?> CurrentAsync(ClaimedRow row, DateTimeOffset lease, CancellationToken cancellationToken)
    {
        while (await ReadAsync(row, lease, cancellationToken) is { } current)
        {
            if (!StaffKinds.Contains(row.Kind) || await IsStaffAsync(current.Recipient, cancellationToken))
            {
                return row with { Payload = current.Payload };
            }

            int? deleted = null;
            await FinishAsync(
                row,
                async (c, t) =>
                {
                    await using var command = new NpgsqlCommand(
                        "DELETE FROM notify.outbox WHERE id = @id AND claimed_until = @lease AND recipient IS NOT DISTINCT FROM @recipient", c, t);
                    command.Parameters.AddWithValue("id", row.Id);
                    command.Parameters.AddWithValue("lease", lease);
                    command.Parameters.AddWithValue("recipient", NpgsqlDbType.Text, (object?)current.Recipient ?? DBNull.Value);
                    deleted = await command.ExecuteNonQueryAsync(cancellationToken);
                },
                cancellationToken);
            if (deleted != 0)
            {
                // Deleted, or the database could not be asked: the row is due again when its claim runs out.
                if (deleted is not null)
                {
                    logger.LogInformation("Outbox message {MessageId} of kind {Kind} not sent: its address is no longer a staff member's", row.Id, row.Kind);
                }

                return null;
            }
        }

        return null;
    }

    /// <summary>What a claimed row says now and to whom; null when it is out of the outbox, no longer this claim's or past its use.</summary>
    private async Task<(string Payload, string? Recipient)?> ReadAsync(ClaimedRow row, DateTimeOffset lease, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT payload::text, recipient FROM notify.outbox WHERE id = @id AND claimed_until = @lease AND (useful_until IS NULL OR useful_until > @now)");
        command.Parameters.AddWithValue("id", row.Id);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        command.Parameters.AddWithValue("lease", lease);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? (reader.GetString(0), await reader.IsDBNullAsync(1, cancellationToken) ? null : reader.GetString(1))
            : null;
    }

    /// <summary>
    /// Whether the address is that of an account whose moderator's or administrator's role is active now. A demonstration email
    /// (<c>--demo-emails</c>) has no account: it goes where every email is caught.
    /// </summary>
    private async Task<bool> IsStaffAsync(string? recipient, CancellationToken cancellationToken)
    {
        if (options.Value.MailCaught && recipient?.EndsWith(DemoDomain, StringComparison.Ordinal) == true)
        {
            return true;
        }

        await using var scope = scopes.CreateAsyncScope();
        var staff = await scope.ServiceProvider.GetRequiredService<IStaffAddresses>().AddressesByAccountAsync(cancellationToken);
        return staff.Values.Any(a => string.Equals(a.Trim(), recipient, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<int> PurgeFailedAsync(CancellationToken cancellationToken)
    {
        await using var sends = dataSource.CreateCommand("DELETE FROM notify.stream_send WHERE sent_at < @cutoff");
        sends.Parameters.AddWithValue("cutoff", clock.GetUtcNow() - KeepSends);
        await sends.ExecuteNonQueryAsync(cancellationToken);

        // An expired code is never made due again, so its address is kept only as long as the alert counts it (design 9.4).
        await using var command = dataSource.CreateCommand(
            "DELETE FROM notify.outbox WHERE failed_at < @cutoff OR (failed_at < @uselessCutoff AND useful_until <= @now)");
        command.Parameters.AddWithValue("cutoff", clock.GetUtcNow() - KeepFailed);
        command.Parameters.AddWithValue("uselessCutoff", clock.GetUtcNow() - OutboxAlertRules.FailedWindow);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The stream of a kind; null for a kind without one, which then fails like a kind without a template.</summary>
    private static string? StreamOf(string kind) => EmailStreams.Kinds.Contains(kind) ? EmailStreams.Of(kind) : null;

    private bool IsPaused(string stream, DateTimeOffset now) => _pausedUntil.TryGetValue(stream, out var until) && now < until;

    /// <summary>
    /// The claim (design 6.8): in one short transaction, the due rows of a batch are taken with <c>FOR UPDATE SKIP LOCKED</c>, codes
    /// first, the streams that are held or paused left out and each stream's share cut to what its ceiling has left, and given a
    /// lease. A row under an unexpired lease is due to nobody else.
    /// </summary>
    internal async Task<Claim> ClaimAsync(CancellationToken cancellationToken)
    {
        var ceilings = await CeilingsAsync(cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var now = clock.GetUtcNow();

        // PostgreSQL keeps microseconds: the lease is cut to them, so the finish can match the row's lease exactly.
        var lease = now + Lease;
        lease = lease.AddTicks(-(lease.Ticks % 10));

        await GiveUpUselessAsync(connection, transaction, now, cancellationToken);
        var remaining = await RemainingAsync(connection, transaction, ceilings, now, cancellationToken);
        var heldKinds = EmailStreams.All.Where(s => remaining[s] <= 0 || IsPaused(s, now)).SelectMany(EmailStreams.KindsOf).ToArray();

        var rows = new List<ClaimedRow>();
        await using (var select = new NpgsqlCommand(
            """
            SELECT id, kind, payload::text, attempts
            FROM notify.outbox
            WHERE failed_at IS NULL AND due_at <= @now AND (claimed_until IS NULL OR claimed_until <= @now) AND kind <> ALL(@held)
            ORDER BY kind = ANY(@first) DESC, due_at
            LIMIT @batch
            FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction))
        {
            select.Parameters.AddWithValue("now", now);
            select.Parameters.AddWithValue("first", NpgsqlDbType.Array | NpgsqlDbType.Text, FirstKinds);
            select.Parameters.AddWithValue("held", NpgsqlDbType.Array | NpgsqlDbType.Text, heldKinds);
            select.Parameters.AddWithValue("batch", options.Value.BatchSize);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var row = new ClaimedRow(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3));
                if (StreamOf(row.Kind) is { } stream)
                {
                    if (remaining[stream] <= 0)
                    {
                        // What is left of the ceiling went to rows earlier in the batch: this one waits as it is.
                        continue;
                    }

                    remaining[stream] = remaining[stream] == int.MaxValue ? int.MaxValue : remaining[stream] - 1;
                }

                rows.Add(row);
            }
        }

        if (rows.Count > 0)
        {
            await using var claim = new NpgsqlCommand("UPDATE notify.outbox SET claimed_until = @lease WHERE id = ANY(@ids)", connection, transaction);
            claim.Parameters.AddWithValue("lease", lease);
            claim.Parameters.AddWithValue("ids", rows.Select(r => r.Id).ToArray());
            await claim.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new Claim(rows, lease, now + StartWithin, remaining[EmailStreams.Codes] <= 0 || IsPaused(EmailStreams.Codes, now));
    }

    /// <summary>
    /// Gives up the messages that waited past the time they were of use (<see cref="OutboxMessage.UsefulUntil"/>, design 6.8): a
    /// code the mail server would not take while it still worked never arrives later. They count as given up, so an outage that
    /// cost people their codes is still seen (<see cref="OutboxHealth"/>). A paused or held stream's rows too.
    /// </summary>
    private async Task GiveUpUselessAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE notify.outbox SET failed_at = @now, claimed_until = NULL, last_error = coalesce(last_error, @expired)
            WHERE id IN (
                SELECT id FROM notify.outbox
                WHERE useful_until <= @now AND failed_at IS NULL AND (claimed_until IS NULL OR claimed_until <= @now)
                FOR UPDATE SKIP LOCKED)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("expired", Expired);
        if (await command.ExecuteNonQueryAsync(cancellationToken) is > 0 and var expired)
        {
            logger.LogWarning("{Count} codes expired before their email could be sent; they are not sent", expired);
        }
    }

    /// <summary>The <c>last_error</c> of a message given up without a failed attempt, because its time ran out.</summary>
    internal const string Expired = "Expired";

    /// <summary>Each stream's daily ceiling (design 8.19.3), read from the settings.</summary>
    private async Task<Dictionary<string, int>> CeilingsAsync(CancellationToken cancellationToken)
    {
        var ceilings = new Dictionary<string, int>();
        await using var scope = scopes.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISettings>();
        foreach (var stream in EmailStreams.All)
        {
            ceilings[stream] = await StreamCeilings.OfAsync(stream, settings, cancellationToken);
        }

        return ceilings;
    }

    /// <summary>
    /// How many more emails each stream may claim now under its daily ceiling (design 8.19.3): the ceiling less the sends of the
    /// last 24 hours and the rows other claims hold. A row's finish turns its claim into a send in one transaction and the two are
    /// counted in one statement, so a row is counted once. With any ceiling set the count is taken under an advisory lock held to
    /// the claim's commit, so two workers cannot both claim the last of it; with none set no lock is taken.
    /// </summary>
    private static async Task<Dictionary<string, int>> RemainingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Dictionary<string, int> ceilings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var used = new Dictionary<string, long>();
        if (ceilings.Values.Any(c => c > 0))
        {
            await using (var gate = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended('lt2.notify.stream-ceilings', 0))", connection, transaction))
            {
                await gate.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var count = new NpgsqlCommand(
                """
                SELECT false, stream, count(*) FROM notify.stream_send WHERE sent_at > @since GROUP BY stream
                UNION ALL
                SELECT true, kind, count(*) FROM notify.outbox WHERE claimed_until > @now GROUP BY kind
                """,
                connection,
                transaction);
            count.Parameters.AddWithValue("since", now - StreamCeilings.Window);
            count.Parameters.AddWithValue("now", now);
            await using var reader = await count.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var stream = reader.GetBoolean(0) ? StreamOf(reader.GetString(1)) : reader.GetString(1);
                if (stream is not null)
                {
                    used[stream] = used.GetValueOrDefault(stream) + reader.GetInt64(2);
                }
            }
        }

        return EmailStreams.All.ToDictionary(s => s, s => StreamCeilings.Remaining(ceilings[s], (int)Math.Min(int.MaxValue, used.GetValueOrDefault(s))));
    }

    /// <summary>10 s, 20 s, 40 s … capped at one hour.</summary>
    internal static TimeSpan Backoff(int attempts) =>
        TimeSpan.FromSeconds(Math.Min(3600, 10 * Math.Pow(2, Math.Max(0, attempts - 1))));

    /// <summary>
    /// What is stored and logged of a failed send (design 6.8): the error's type and the mail server's status code, never
    /// its text, which can quote the recipient's address.
    /// </summary>
    internal static string Describe(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error is MailKit.Net.Smtp.SmtpCommandException smtp
            ? $"{error.GetType().Name} {(int)smtp.StatusCode}"
            : error.GetType().Name;
    }

    /// <summary>
    /// A permanent refusal of the recipient's mailbox by the receiving server (design 8.19.3, 8.19.6): an SMTP 5xx answer to the
    /// recipient that is about the address or the mailbox. A temporary (4xx) answer, a refused sender or account (a limit, a
    /// quota, the login: <see cref="SmtpRefusals.Classify"/>) or a lost connection is never one.
    /// </summary>
    internal static bool PermanentRefusal(Exception error) => SmtpRefusals.Classify(error) == SendFailure.Mailbox;

    /// <summary>The delivery row an MP email stands for, read from its payload; null for any other email.</summary>
    private static (Guid RunId, string MpSlug, string Recipient, Guid OfficeUserId)? DeliveryOf(ClaimedRow row)
    {
        if (!MpMail.MpMailKinds.All.Contains(row.Kind))
        {
            return null;
        }

        using var payload = System.Text.Json.JsonDocument.Parse(row.Payload);
        if (!payload.RootElement.TryGetProperty("delivery", out var d) || d.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            return null;
        }

        // An office member's copy names the member (design 8.19.3); every other row has none.
        var office = d.TryGetProperty("officeUserId", out var o) && o.ValueKind == System.Text.Json.JsonValueKind.String ? o.GetGuid() : Guid.Empty;
        return (d.GetProperty("runId").GetGuid(), d.GetProperty("mpSlug").GetString()!, d.GetProperty("recipient").GetString()!, office);
    }

    /// <summary>
    /// The delivery an MP email stands for, marked with what became of it. A summary's delivery replaced by the introduction
    /// letter (<c>introduced</c>, design 8.19.5) keeps that status when the letter is sent, and becomes <c>failed</c> or
    /// <c>bounced</c> when it is not, so an MP whose letter never went is not counted as introduced.
    /// </summary>
    private static async Task MarkDeliveryAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, ClaimedRow row, string status, CancellationToken cancellationToken)
    {
        if (DeliveryOf(row) is not { } delivery)
        {
            return;
        }

        await using var command = new NpgsqlCommand(
            """
            UPDATE notify.digest_delivery SET status = CASE WHEN status = @introduced AND @status = @sent THEN status ELSE @status END
            WHERE run_id = @run AND mp_slug = @mp AND recipient = @recipient AND office_user_id = @office AND status IN (@queued, @introduced)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("status", status);
        command.Parameters.AddWithValue("sent", Digests.DeliveryStatuses.Sent);
        command.Parameters.AddWithValue("queued", Digests.DeliveryStatuses.Queued);
        command.Parameters.AddWithValue("introduced", Digests.DeliveryStatuses.Introduced);
        command.Parameters.AddWithValue("run", delivery.RunId);
        command.Parameters.AddWithValue("mp", delivery.MpSlug);
        command.Parameters.AddWithValue("recipient", delivery.Recipient);
        command.Parameters.AddWithValue("office", delivery.OfficeUserId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// A sent row's finish: the row gone, the delivery sent, the send counted on its stream. The row may already be gone (forgotten
    /// with an account while it was being sent); the email went all the same, so it is still marked and counted.
    /// </summary>
    private async Task SentAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, ClaimedRow row, DateTimeOffset lease, string stream, CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, transaction, "DELETE FROM notify.outbox WHERE id = @id AND claimed_until = @lease", row.Id, c => c.Parameters.AddWithValue("lease", lease), cancellationToken);
        await MarkDeliveryAsync(connection, transaction, row, Digests.DeliveryStatuses.Sent, cancellationToken);

        // Design 8.19.6: a send that went ends the stream's run of mailbox refusals.
        await using (var reset = new NpgsqlCommand(
            "UPDATE notify.mailbox_refusal_run SET refusals = 0, updated_at = @now WHERE stream = @stream AND refusals > 0", connection, transaction))
        {
            reset.Parameters.AddWithValue("stream", stream);
            reset.Parameters.AddWithValue("now", clock.GetUtcNow());
            await reset.ExecuteNonQueryAsync(cancellationToken);
        }
        await ExecuteAsync(
            connection,
            transaction,
            "INSERT INTO notify.stream_send (id, stream, sent_at) VALUES (@id, @stream, @now)",
            Ids.New(clock),
            command =>
            {
                command.Parameters.AddWithValue("stream", stream);
                command.Parameters.AddWithValue("now", clock.GetUtcNow());
            },
            cancellationToken);
    }

    /// <summary>
    /// One more mailbox refusal in the stream's run (design 8.19.6), counted in the finish's own transaction, so the run holds across
    /// batches, concurrent calls and restarts; returns the run's length with this one.
    /// </summary>
    private async Task<int> CountRefusalAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string stream, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO notify.mailbox_refusal_run (stream, refusals, updated_at) VALUES (@stream, 1, @now)
            ON CONFLICT (stream) DO UPDATE SET refusals = notify.mailbox_refusal_run.refusals + 1, updated_at = @now
            RETURNING refusals
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("stream", stream);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>The refused address on the suppression list (its keyed hash, reason <c>bounced</c>), the delivery bounced, the row gone.</summary>
    private async Task SuppressAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, ClaimedRow row, CancellationToken cancellationToken)
    {
        string to;
        using (var payload = System.Text.Json.JsonDocument.Parse(row.Payload))
        {
            to = payload.RootElement.GetProperty("to").GetString() ?? "";
        }

        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO notify.suppression (id, address_hash, reason, created_at)
            VALUES (@id, @hash, 'bounced', @now)
            ON CONFLICT (address_hash) DO NOTHING
            """,
            connection,
            transaction))
        {
            insert.Parameters.AddWithValue("id", Lt2.SharedKernel.Ids.New(clock));
            insert.Parameters.AddWithValue("hash", keys.AddressHash(to));
            insert.Parameters.AddWithValue("now", clock.GetUtcNow());
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await MarkDeliveryAsync(connection, transaction, row, Digests.DeliveryStatuses.Bounced, cancellationToken);
        await ExecuteAsync(connection, transaction, "DELETE FROM notify.outbox WHERE id = @id", row.Id, null, cancellationToken);
    }

    /// <summary>A failed attempt's finish: counted, the error kept, due again after the backoff or given up; the claim cleared.</summary>
    private async Task FailedAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, ClaimedRow row, DateTimeOffset lease, int attempts, bool giveUp, string error, CancellationToken cancellationToken)
    {
        var changed = await ExecuteAsync(
            connection,
            transaction,
            """
            UPDATE notify.outbox
            SET attempts = @attempts, last_attempt_at = @now, last_error = @error, waiting_since = coalesce(waiting_since, greatest(due_at, created_at)),
                due_at = @due, failed_at = CASE WHEN @giveUp THEN @now ELSE NULL END, claimed_until = NULL
            WHERE id = @id AND claimed_until = @lease
            """,
            row.Id,
            command =>
            {
                var now = clock.GetUtcNow();
                command.Parameters.AddWithValue("attempts", attempts);
                command.Parameters.AddWithValue("now", now);
                command.Parameters.AddWithValue("error", error);
                command.Parameters.AddWithValue("due", now + Backoff(attempts));
                command.Parameters.AddWithValue("giveUp", giveUp);
                command.Parameters.AddWithValue("lease", lease);
            },
            cancellationToken);
        if (changed > 0 && giveUp)
        {
            await MarkDeliveryAsync(connection, transaction, row, Digests.DeliveryStatuses.Failed, cancellationToken);
        }
    }

    /// <summary>A row given back untried: due again at once to any worker, nothing counted.</summary>
    private static Task<int> ReleaseAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, ClaimedRow row, DateTimeOffset lease, CancellationToken cancellationToken) =>
        ExecuteAsync(
            connection,
            transaction,
            "UPDATE notify.outbox SET claimed_until = NULL WHERE id = @id AND claimed_until = @lease",
            row.Id,
            c => c.Parameters.AddWithValue("lease", lease),
            cancellationToken);

    /// <summary>
    /// Runs one row's finish in its own short transaction. If it fails, the row keeps its claim and comes due again when the lease
    /// runs out; the other rows of the batch are not touched. Only the error's type and SQL state are logged.
    /// </summary>
    private async Task FinishAsync(ClaimedRow row, Func<NpgsqlConnection, NpgsqlTransaction, Task> finish, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await finish(connection, transaction);
            await transaction.CommitAsync(cancellationToken);
        }
#pragma warning disable CA1031 // One row's bookkeeping must not stop the others; the row comes back when its lease runs out.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            logger.LogError(
                "Outbox message {MessageId} of kind {Kind} could not be finished ({Error} {SqlState}); it is due again when its claim runs out",
                row.Id, row.Kind, ex.GetType().Name, (ex as PostgresException)?.SqlState);
        }
    }

    private enum Outcome
    {
        Sent,
        Failed,

        /// <summary>The address refused for good (design 8.19.6): the message is gone, an MP's address suppressed.</summary>
        MailboxRefused,
        SenderRefused,

        /// <summary>A mailbox refusal at the end of a run too long to be dead mailboxes (design 8.19.6): nobody suppressed, the stream pauses.</summary>
        RefusalRun,
        Unreachable,
    }

    /// <summary>Sends one claimed row outside any transaction, then finishes it in its own.</summary>
    private async Task<Outcome> SendAsync(IEmailConnection mail, ClaimedRow row, DateTimeOffset lease, string? stream, CancellationToken cancellationToken)
    {
        Exception? failure;
        try
        {
            if (!_renderers.TryGetValue(row.Kind, out var renderer))
            {
                throw new InvalidOperationException($"No template for outbox kind '{row.Kind}'.");
            }

            EmailMessage message;
            using (var payload = System.Text.Json.JsonDocument.Parse(row.Payload))
            {
                message = renderer.Render(payload.RootElement) with { Stream = EmailStreams.Of(row.Kind) };
            }

            await mail.SendAsync(message, cancellationToken);
            failure = null;
        }
#pragma warning disable CA1031 // One failing message must not stop the others; the error is recorded on the row.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            failure = ex;
        }

        if (failure is null)
        {
            // A rendered message always has a stream (EmailStreams.Of above threw otherwise).
            await FinishAsync(row, (c, t) => SentAsync(c, t, row, lease, stream!, cancellationToken), cancellationToken);
            logger.LogInformation("Outbox message {MessageId} of kind {Kind} sent", row.Id, row.Kind);
            return Outcome.Sent;
        }

        var attempts = row.Attempts + 1;
        var giveUp = attempts >= options.Value.MaxAttempts;
        var error = Describe(failure);
        var kind = SmtpRefusals.Classify(failure);
        if (kind == SendFailure.Sender && stream is not null)
        {
            // Design 8.19.6: the mail server refused our sender or account (a limit, a quota, the login), which says nothing
            // about the recipient. The message goes back due and untried, the stream pauses, and no address is logged.
            logger.LogWarning(
                "Email stream {Stream} paused for {Minutes} minutes: the mail server refused the sender or the account ({Error}); message {MessageId} waits",
                stream, (int)SmtpRefusals.StreamPause.TotalMinutes, error, row.Id);
            await FinishAsync(row, (c, t) => ReleaseAsync(c, t, row, lease, cancellationToken), cancellationToken);
            return Outcome.SenderRefused;
        }

        if (kind == SendFailure.Unreachable && stream is not null)
        {
            // Design 8.19.6: the mail server could not be reached or talked to, which says nothing about this message. It goes
            // back due and untried, its attempts unchanged, and the stream pauses for a few minutes, so an outage loses nothing.
            logger.LogWarning(
                "Email stream {Stream} paused for {Minutes} minutes: the mail server could not be reached ({Error}); message {MessageId} waits",
                stream, (int)SmtpRefusals.UnreachablePause.TotalMinutes, error, row.Id);
            await FinishAsync(row, (c, t) => ReleaseAsync(c, t, row, lease, cancellationToken), cancellationToken);
            return Outcome.Unreachable;
        }

        if (kind == SendFailure.Mailbox && stream is not null)
        {
            // Design 6.8, 8.19.3, 8.19.6: the receiving server refused this address for good. While the stream's run of such refusals
            // is short the message ends here, with no retries and not as one that gave up; an MP's address also goes on the
            // suppression list (as a keyed hash only) and the delivery is marked bounced. At the fifth in a row with no send between,
            // the cause is more likely ours: the message is retried with backoff as a failed attempt, nobody is suppressed, and the
            // MPs' stream pauses.
            var toMps = MpMail.MpMailKinds.All.Contains(row.Kind);
            var run = 0;
            await FinishAsync(
                row,
                async (c, t) =>
                {
                    run = await CountRefusalAsync(c, t, stream, cancellationToken);
                    if (SmtpRefusals.IsDeadMailbox(run))
                    {
                        await (toMps
                            ? SuppressAsync(c, t, row, cancellationToken)
                            : ExecuteAsync(c, t, "DELETE FROM notify.outbox WHERE id = @id AND claimed_until = @lease", row.Id, p => p.Parameters.AddWithValue("lease", lease), cancellationToken));
                    }
                    else
                    {
                        await FailedAsync(c, t, row, lease, attempts, giveUp, error, cancellationToken);
                    }
                },
                cancellationToken);
            if (run == 0 || SmtpRefusals.IsDeadMailbox(run))
            {
                logger.LogWarning("Outbox message {MessageId} of kind {Kind} refused for good ({Error}); it is not tried again", row.Id, row.Kind, error);
                return Outcome.MailboxRefused;
            }

            LogFailed(row, attempts, giveUp, error);
            if (!toMps)
            {
                return Outcome.Failed;
            }

            logger.LogWarning(
                "Email stream {Stream} paused for {Minutes} minutes: {Refusals} mailbox refusals in a row ({Error}); message {MessageId} suppresses nobody",
                stream, (int)SmtpRefusals.StreamPause.TotalMinutes, run, error, row.Id);
            return Outcome.RefusalRun;
        }

        LogFailed(row, attempts, giveUp, error);
        await FinishAsync(row, (c, t) => FailedAsync(c, t, row, lease, attempts, giveUp, error, cancellationToken), cancellationToken);
        return Outcome.Failed;
    }

    /// <summary>One line per failed attempt; the last one is an error, so an email that gave up shows in the log even when it is the only one.</summary>
    private void LogFailed(ClaimedRow row, int attempts, bool giveUp, string error)
    {
        if (giveUp)
        {
            logger.LogError(
                "Outbox message {MessageId} of kind {Kind} gave up after {Attempts} attempts: {Error}; jobs outbox-retry makes it due again",
                row.Id, row.Kind, attempts, error);
            return;
        }

        logger.LogWarning("Outbox message {MessageId} of kind {Kind} failed (attempt {Attempt}): {Error}", row.Id, row.Kind, attempts, error);
    }

    private static async Task<int> ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        Guid id,
        Action<NpgsqlCommand>? configure,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        configure?.Invoke(command);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>A row a claim took: what the send and the finish need.</summary>
    internal sealed record ClaimedRow(Guid Id, string Kind, string Payload, int Attempts);

    /// <summary>
    /// A claimed batch, in the order to send it; its lease, until when a row of it may still be started, and whether the codes
    /// stream was left out of it (at its ceiling or paused).
    /// </summary>
    internal sealed record Claim(IReadOnlyList<ClaimedRow> Rows, DateTimeOffset Lease, DateTimeOffset StartBefore, bool CodesHeld);

    /// <summary>A claimed batch while its senders share it: each row is given out once, in order.</summary>
    private sealed class Batch(Claim claimed)
    {
        private int _next = -1;
        private int _handled;
        private volatile bool _stopped;

        public Claim Claimed { get; } = claimed;

        /// <summary>How many rows a sender started to send.</summary>
        public int Handled => _handled;

        /// <summary>No sender takes another row; what is left goes back untried.</summary>
        public bool Stopped => _stopped;

        public ClaimedRow? Next() => Interlocked.Increment(ref _next) is var i && i < Claimed.Rows.Count ? Claimed.Rows[i] : null;

        public void Count() => Interlocked.Increment(ref _handled);

        public void Stop() => _stopped = true;
    }
}
