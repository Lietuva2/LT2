using System.Data.Common;
using System.Text.Json;
using Lt2.SharedKernel;
using Npgsql;
using NpgsqlTypes;

namespace Lt2.Notifications.Outbox;

/// <summary>Inserts and forgets outbox rows on the caller's connection and transaction, so they commit with the change.</summary>
internal sealed class OutboxWriter(TimeProvider clock) : IOutbox
{
    /// <summary>
    /// Held to its commit by the delivery that writes the members' notices (<c>NoticeDelivery</c>) and by whoever takes such notices
    /// out of the outbox or moves them. A delivery reads who gets what well before it writes the emails: without the lock, a consent
    /// withdrawn between the two would find nothing to take out, and the email would be written after it.
    /// </summary>
    internal const string DeliveryLockSql = "SELECT pg_advisory_xact_lock(hashtextextended('lt2.follows.delivery', 0))";

    /// <summary>
    /// The emails that go after the account's address when it changes (design 6.2): what the member follows or supports, alone and
    /// gathered, and what a staff member is told of the site's own work. What tells the address itself something (codes, security notices) stays.
    /// </summary>
    internal static readonly string[] KindsFollowingTheAddress =
    [
        MessageKinds.FollowPlannedEmail, MessageKinds.FollowCommitteeEmail, MessageKinds.FollowVotedEmail, MessageKinds.FollowClosedEmail,
        MessageKinds.FollowStatementEmail, MessageKinds.FollowResponsesEmail, MessageKinds.FollowMemberEmail, MessageKinds.CommentNoticeEmail,
        MessageKinds.FollowProposalsEmail, MessageKinds.FollowTagBillEmail, MessageKinds.ProposalNewsEmail, MessageKinds.GatheredNoticesEmail, .. OutboxDispatcher.StaffKinds,
    ];

    /// <summary>The <c>last_error</c> of a code's row emptied because a newer code took its place (<see cref="WithdrawAsync"/>).</summary>
    internal const string Replaced = "Replaced";

    public async Task EnqueueAsync(OutboxMessage message, DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var npgsql = OpenTransaction(transaction);
        var now = clock.GetUtcNow();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO notify.outbox (id, kind, payload, recipient, about_members, replace_key, useful_until, created_at, due_at, attempts)
            VALUES (@id, @kind, @payload, @recipient, @about, @replaceKey, @usefulUntil, @now, @due, 0)
            """,
            npgsql.Connection,
            npgsql);
        command.Parameters.AddWithValue("id", Ids.New(clock));
        command.Parameters.AddWithValue("kind", message.Kind);
        command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, message.Payload.GetRawText());
        command.Parameters.Add(new NpgsqlParameter("recipient", NpgsqlDbType.Text) { Value = (object?)RecipientOf(message) ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("about", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = message.AboutMembers.ToArray() });
        command.Parameters.Add(new NpgsqlParameter("replaceKey", NpgsqlDbType.Text) { Value = (object?)message.ReplaceKey ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("usefulUntil", NpgsqlDbType.TimestampTz) { Value = (object?)message.UsefulUntil?.ToUniversalTime() ?? DBNull.Value });
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("due", message.DueAt ?? now);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task EnqueueManyAsync(IReadOnlyList<OutboxMessage> messages, DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var npgsql = OpenTransaction(transaction);
        if (messages.Count == 0)
        {
            return;
        }

        var ids = new Guid[messages.Count];
        var kinds = new string[messages.Count];
        var payloads = new string[messages.Count];
        var recipients = new string?[messages.Count];
        var about = new string[messages.Count];
        var replaceKeys = new string?[messages.Count];
        var usefulUntil = new DateTimeOffset?[messages.Count];
        var created = new DateTimeOffset[messages.Count];
        var due = new DateTimeOffset[messages.Count];
        for (var i = 0; i < messages.Count; i++)
        {
            var message = messages[i] ?? throw new ArgumentException("A message is missing.", nameof(messages));
            var now = clock.GetUtcNow();
            ids[i] = Ids.New(clock);
            kinds[i] = message.Kind;
            payloads[i] = message.Payload.GetRawText();
            recipients[i] = RecipientOf(message);
            about[i] = JsonSerializer.Serialize(message.AboutMembers);
            replaceKeys[i] = message.ReplaceKey;
            usefulUntil[i] = message.UsefulUntil?.ToUniversalTime();
            created[i] = now;
            due[i] = (message.DueAt ?? now).ToUniversalTime();
        }

        await using var command = new NpgsqlCommand(
            """
            INSERT INTO notify.outbox (id, kind, payload, recipient, about_members, replace_key, useful_until, created_at, due_at, attempts)
            SELECT id, kind, payload, recipient, ARRAY(SELECT jsonb_array_elements_text(about)), replace_key, useful_until, created_at, due_at, 0
            FROM unnest(@ids, @kinds, @payloads, @recipients, @about, @replaceKeys, @usefulUntil, @created, @due) AS m(id, kind, payload, recipient, about, replace_key, useful_until, created_at, due_at)
            """,
            npgsql.Connection,
            npgsql);
        command.Parameters.AddWithValue("ids", ids);
        command.Parameters.AddWithValue("kinds", kinds);
        command.Parameters.Add(new NpgsqlParameter("payloads", NpgsqlDbType.Array | NpgsqlDbType.Jsonb) { Value = payloads });
        command.Parameters.Add(new NpgsqlParameter("recipients", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = recipients });
        command.Parameters.Add(new NpgsqlParameter("about", NpgsqlDbType.Array | NpgsqlDbType.Jsonb) { Value = about });
        command.Parameters.Add(new NpgsqlParameter("replaceKeys", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = replaceKeys });
        command.Parameters.Add(new NpgsqlParameter("usefulUntil", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz) { Value = usefulUntil });
        command.Parameters.Add(new NpgsqlParameter("created", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz) { Value = created });
        command.Parameters.Add(new NpgsqlParameter("due", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz) { Value = due });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> ForgetAsync(IReadOnlyCollection<string> addresses, DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        var npgsql = OpenTransaction(transaction);
        if (addresses.Count == 0)
        {
            return 0;
        }

        await HoldDeliveryAsync(npgsql, cancellationToken);

        // The row's recipient, written with it (RecipientOf); addresses are compared without case.
        await using var command = new NpgsqlCommand(
            "DELETE FROM notify.outbox WHERE recipient = ANY(@addresses)",
            npgsql.Connection,
            npgsql);
        command.Parameters.AddWithValue("addresses", addresses.Select(a => a.Trim().ToLowerInvariant()).Distinct().ToArray());
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task WithdrawAsync(string replaceKey, DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(replaceKey);
        var npgsql = OpenTransaction(transaction);

        // A code that was due and did not go is still evidence that codes do not go (design 9.4): its row stays for the alert's day,
        // as one that expired, without the address, the code or the account's key. Whoever asks again never ends the alert.
        await using (var late = new NpgsqlCommand(
            """
            UPDATE notify.outbox
            SET payload = '{}', recipient = NULL, about_members = '{}', replace_key = NULL, claimed_until = NULL,
                useful_until = least(coalesce(useful_until, @now), @now),
                last_error = CASE WHEN failed_at IS NULL THEN @replaced ELSE last_error END,
                failed_at = coalesce(failed_at, @now)
            WHERE replace_key = @replaceKey AND kind = ANY(@codes) AND (due_at <= @now OR waiting_since IS NOT NULL OR failed_at IS NOT NULL)
            """,
            npgsql.Connection,
            npgsql))
        {
            late.Parameters.AddWithValue("replaceKey", replaceKey);
            late.Parameters.AddWithValue("replaced", Replaced);
            late.Parameters.AddWithValue("codes", OutboxDispatcher.FirstKinds);
            late.Parameters.AddWithValue("now", clock.GetUtcNow());
            await late.ExecuteNonQueryAsync(cancellationToken);
        }

        // A claimed row goes too: the dispatcher reads it once more just before it starts it (OutboxDispatcher.CurrentAsync).
        await using var command = new NpgsqlCommand("DELETE FROM notify.outbox WHERE replace_key = @replaceKey", npgsql.Connection, npgsql);
        command.Parameters.AddWithValue("replaceKey", replaceKey);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task ForgetKindAsync(Guid userId, string? address, string kind, DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        var npgsql = OpenTransaction(transaction);
        await HoldDeliveryAsync(npgsql, cancellationToken);

        // A phone's notification (design 8.34) is one text, whatever it gathers: one that holds a thing of the kind goes whole.
        await using (var phones = new NpgsqlCommand(
            "DELETE FROM notify.push_message m USING notify.push_device d WHERE d.id = m.device_id AND d.user_id = @user AND m.kinds @> ARRAY[@kind]", npgsql.Connection, npgsql))
        {
            phones.Parameters.AddWithValue("user", userId);
            phones.Parameters.AddWithValue("kind", kind);
            await phones.ExecuteNonQueryAsync(cancellationToken);
        }

        if (address is null)
        {
            return;
        }

        var recipient = address.Trim().ToLowerInvariant();
        await using (var alone = new NpgsqlCommand("DELETE FROM notify.outbox WHERE recipient = @recipient AND kind = @kind", npgsql.Connection, npgsql))
        {
            alone.Parameters.AddWithValue("recipient", recipient);
            alone.Parameters.AddWithValue("kind", kind);
            await alone.ExecuteNonQueryAsync(cancellationToken);
        }

        List<(Guid Id, GatheredNoticesEmail Email)> gathered;
        await using (var read = new NpgsqlCommand("SELECT id, payload FROM notify.outbox WHERE kind = @gathered AND recipient = @recipient FOR UPDATE", npgsql.Connection, npgsql))
        {
            read.Parameters.AddWithValue("gathered", MessageKinds.GatheredNoticesEmail);
            read.Parameters.AddWithValue("recipient", recipient);
            gathered = await GatheredAsync(read, cancellationToken);
        }

        foreach (var (id, email) in gathered.Where(g => g.Email.Notices.Any(n => n.Kind == kind)))
        {
            await KeepAsync(npgsql, id, email, email.Notices.Where(n => n.Kind != kind).ToList(), cancellationToken);
        }
    }

    public async Task MoveNoticesAsync(string from, string to, DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        var npgsql = OpenTransaction(transaction);
        await HoldDeliveryAsync(npgsql, cancellationToken);

        // Each thing in a gathered email is the email it would be alone, with the address in it.
        await using var command = new NpgsqlCommand(
            """
            UPDATE notify.outbox
            SET recipient = @newRecipient,
                payload = jsonb_set(
                    CASE WHEN kind = @gathered
                        THEN jsonb_set(payload, '{notices}', (
                            SELECT coalesce(jsonb_agg(jsonb_set(n.notice, '{payload,to}', to_jsonb(@to)) ORDER BY n.place), '[]')
                            FROM jsonb_array_elements(payload->'notices') WITH ORDINALITY AS n(notice, place)))
                        ELSE payload END,
                    '{to}', to_jsonb(@to))
            WHERE recipient = @recipient AND kind = ANY(@kinds)
            """,
            npgsql.Connection,
            npgsql);
        command.Parameters.AddWithValue("recipient", from.Trim().ToLowerInvariant());
        command.Parameters.AddWithValue("newRecipient", to.Trim().ToLowerInvariant());
        command.Parameters.AddWithValue("to", NpgsqlDbType.Text, to);
        command.Parameters.AddWithValue("gathered", MessageKinds.GatheredNoticesEmail);
        command.Parameters.AddWithValue("kinds", KindsFollowingTheAddress);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task HoldDeliveryAsync(NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(DeliveryLockSql, transaction.Connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Takes every waiting message about the member's profile out of the outbox (design 8.25.1), in the caller's transaction: a
    /// message about it alone is deleted, and its things are taken out of a gathered email, which is deleted when nothing is
    /// left. Found by the rows' <c>about_members</c>, never by reading payloads. A phone's notification that names the member goes whole.
    /// </summary>
    public static async Task ForgetAboutMemberAsync(NpgsqlTransaction transaction, string profileId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var connection = transaction.Connection ?? throw new ArgumentException("The outbox needs an open PostgreSQL transaction.", nameof(transaction));
        await HoldDeliveryAsync(transaction, cancellationToken);
        await using (var alone = new NpgsqlCommand("DELETE FROM notify.outbox WHERE kind <> @gathered AND about_members @> ARRAY[@profile]", connection, transaction))
        {
            alone.Parameters.AddWithValue("gathered", MessageKinds.GatheredNoticesEmail);
            alone.Parameters.AddWithValue("profile", profileId);
            await alone.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var phones = new NpgsqlCommand("DELETE FROM notify.push_message WHERE about_members @> ARRAY[@profile]", connection, transaction))
        {
            phones.Parameters.AddWithValue("profile", profileId);
            await phones.ExecuteNonQueryAsync(cancellationToken);
        }

        List<(Guid Id, GatheredNoticesEmail Email)> gathered;
        await using (var read = new NpgsqlCommand("SELECT id, payload FROM notify.outbox WHERE kind = @gathered AND about_members @> ARRAY[@profile] FOR UPDATE", connection, transaction))
        {
            read.Parameters.AddWithValue("gathered", MessageKinds.GatheredNoticesEmail);
            read.Parameters.AddWithValue("profile", profileId);
            gathered = await GatheredAsync(read, cancellationToken);
        }

        foreach (var (id, email) in gathered)
        {
            await KeepAsync(transaction, id, email, email.Notices.Where(n => n.AboutMembers?.Contains(profileId, StringComparer.Ordinal) != true).ToList(), cancellationToken);
        }
    }

    private static async Task<List<(Guid Id, GatheredNoticesEmail Email)>> GatheredAsync(NpgsqlCommand read, CancellationToken cancellationToken)
    {
        var gathered = new List<(Guid Id, GatheredNoticesEmail Email)>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var email = JsonSerializer.Deserialize<GatheredNoticesEmail>(reader.GetString(1), JsonSerializerOptions.Web)
                ?? throw new InvalidOperationException("An empty gathered email in the outbox.");
            gathered.Add((reader.GetGuid(0), email));
        }

        return gathered;
    }

    /// <summary>A gathered email with only the given things left in it, and the profiles they are about; deleted when there is none.</summary>
    private static async Task KeepAsync(NpgsqlTransaction transaction, Guid id, GatheredNoticesEmail email, List<GatheredNotice> kept, CancellationToken cancellationToken)
    {
#pragma warning disable CA2100 // Constant SQL; the values are parameters.
        await using var write = new NpgsqlCommand(
            kept.Count == 0
                ? "DELETE FROM notify.outbox WHERE id = @id"
                : "UPDATE notify.outbox SET payload = @payload, about_members = @about WHERE id = @id",
            transaction.Connection,
            transaction);
#pragma warning restore CA2100
        write.Parameters.AddWithValue("id", id);
        if (kept.Count > 0)
        {
            write.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(email with { Notices = kept }, JsonSerializerOptions.Web));
            write.Parameters.AddWithValue("about", kept.SelectMany(n => n.AboutMembers ?? []).Distinct(StringComparer.Ordinal).ToArray());
        }

        await write.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Whom an email goes to: every email payload names its recipient as <c>to</c> (see <see cref="MessageKinds"/>); trimmed and
    /// in lower case, as <see cref="ForgetAsync"/> compares it. Null for a message without one.
    /// </summary>
    internal static string? RecipientOf(OutboxMessage message) =>
        message.Payload.ValueKind == JsonValueKind.Object && message.Payload.TryGetProperty("to", out var to) && to.ValueKind == JsonValueKind.String
            ? to.GetString()!.Trim().ToLowerInvariant()
            : null;

    private static NpgsqlTransaction OpenTransaction(DbTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        return transaction is NpgsqlTransaction { Connection: not null } npgsql
            ? npgsql
            : throw new ArgumentException("The outbox needs an open PostgreSQL transaction.", nameof(transaction));
    }
}

/// <summary>Turns one kind of outbox message into the email it sends.</summary>
internal interface IEmailRenderer
{
    string Kind { get; }

    EmailMessage Render(JsonElement payload);
}

/// <summary>The one <see cref="IEmailRenderer"/>: reads the payload as <typeparamref name="TModel"/> and hands it to its template.</summary>
internal sealed class EmailRenderer<TModel>(string kind, Func<TModel, EmailMessage> render) : IEmailRenderer
    where TModel : class
{
    public string Kind => kind;

    public EmailMessage Render(JsonElement payload) =>
        render(payload.Deserialize<TModel>(JsonSerializerOptions.Web) ?? throw new InvalidOperationException($"Empty payload of kind '{kind}'."));
}
