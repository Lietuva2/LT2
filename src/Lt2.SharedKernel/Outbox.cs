using System.Data.Common;
using System.Text.Json;

namespace Lt2.SharedKernel;

/// <summary>A message to be dispatched by the worker after the transaction that wrote it commits.</summary>
/// <param name="Kind">Stable message kind, for example <c>email.sign-in-code</c>.</param>
/// <param name="Payload">JSON payload; the dispatcher for the kind knows its shape.</param>
/// <param name="DueAt">Earliest dispatch time; <c>null</c> means now.</param>
public sealed record OutboxMessage(string Kind, JsonElement Payload, DateTimeOffset? DueAt = null)
{
    /// <summary>
    /// The members' public profiles (their ids) the message is about (design 8.25.1): when a profile is switched off or deleted,
    /// a message about it still waiting is not sent. The outbox stores them in the row's <c>about_members</c>; a kind whose
    /// email names a member sets them when it makes the message.
    /// </summary>
    public IReadOnlyList<string> AboutMembers { get; init; } = [];

    /// <summary>
    /// What a later message replaces this one by (<see cref="IOutbox.WithdrawAsync"/>, design 6.8): set on an emailed code, one key
    /// for all the codes of which only the newest works. Null for a message nothing replaces. Never shown or logged.
    /// </summary>
    public string? ReplaceKey { get; init; }

    /// <summary>
    /// Until when the message is of any use to the person (design 6.8): set on an emailed code, to when the code expires. A
    /// message not sent by then is given up, never sent late, and is not made due again. Null for a message that can wait.
    /// </summary>
    public DateTimeOffset? UsefulUntil { get; init; }

    public static OutboxMessage Create<T>(string kind, T payload, DateTimeOffset? dueAt = null) =>
        new(kind, JsonSerializer.SerializeToElement(payload, JsonSerializerOptions.Web), dueAt);
}

/// <summary>
/// Writes messages to the transactional outbox. Implemented by the Notifications module; any module may use it.
/// The caller passes its own open transaction so the message commits or rolls back with the change.
/// </summary>
public interface IOutbox
{
    Task EnqueueAsync(OutboxMessage message, DbTransaction transaction, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes <paramref name="messages"/> in one command, in the caller's transaction: what <see cref="EnqueueAsync"/> does for
    /// each, for a run that writes one email per recipient.
    /// </summary>
    Task EnqueueManyAsync(IReadOnlyList<OutboxMessage> messages, DbTransaction transaction, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes every message addressed to <paramref name="addresses"/> that was not sent, waiting or failed (design 6.8:
    /// the outbox forgets a deleted account and an unfinished registration), in the caller's transaction. Returns how many.
    /// </summary>
    Task<int> ForgetAsync(IReadOnlyCollection<string> addresses, DbTransaction transaction, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes back every message with this <see cref="OutboxMessage.ReplaceKey"/> that was not sent, in the caller's transaction:
    /// called where a code stops working because a new one replaces it, before the new one's message is written, so the
    /// replaced code never arrives after it (design 6.8). Of a code that was already due an empty row stays for a day, for the alert
    /// that codes do not go (design 9.4). A message being sent at that moment still goes, ahead of the new one.
    /// </summary>
    Task WithdrawAsync(string replaceKey, DbTransaction transaction, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes what one member was to be told of one kind and was not sent, in the caller's transaction (design 8.33.8: a withdrawn
    /// consent takes the news about supported proposals with it): the emails to <paramref name="address"/>, also as a part of a
    /// gathered one, and the notifications waiting for the phones of <paramref name="userId"/>.
    /// </summary>
    Task ForgetKindAsync(Guid userId, string? address, string kind, DbTransaction transaction, CancellationToken cancellationToken = default);

    /// <summary>
    /// The emails about what a member follows or supports, and to staff about the site's work, that were not sent go to
    /// <paramref name="to"/> in place of <paramref name="from"/>, in the caller's transaction: called where the account's address
    /// changes or is put back (design 6.2), so none reaches a mailbox that is no longer the member's.
    /// </summary>
    Task MoveNoticesAsync(string from, string to, DbTransaction transaction, CancellationToken cancellationToken = default);
}
