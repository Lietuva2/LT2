using Lt2.SharedKernel;

namespace Lt2.Notifications.Outbox;

/// <summary>A row of <c>notify.outbox</c>. Sent rows are deleted, so the table holds only pending and failed messages.</summary>
internal sealed class OutboxRow
{
    public Guid Id { get; set; }

    public string Kind { get; set; } = "";

    /// <summary>JSON payload (<c>jsonb</c>).</summary>
    public string Payload { get; set; } = "{}";

    /// <summary>
    /// The address the email goes to, trimmed and in lower case, from the payload's <c>to</c> when written; null for a message
    /// that names none. What the outbox forgets an address by (design 6.8).
    /// </summary>
    public string? Recipient { get; set; }

    /// <summary>The members' profiles the message is about (<see cref="OutboxMessage.AboutMembers"/>, design 8.25.1).</summary>
    public List<string> AboutMembers { get; set; } = [];

    /// <summary>What a later message replaces this one by (<see cref="OutboxMessage.ReplaceKey"/>, design 6.8); null for most.</summary>
    public string? ReplaceKey { get; set; }

    /// <summary>Until when it may be sent (<see cref="OutboxMessage.UsefulUntil"/>, design 6.8); null for a message that can wait.</summary>
    public DateTimeOffset? UsefulUntil { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset DueAt { get; set; }

    /// <summary>
    /// Since when it has waited to go, set at its first failed attempt: each retry moves <see cref="DueAt"/> on, and the alert on
    /// codes counts from here (design 9.4). Null before.
    /// </summary>
    public DateTimeOffset? WaitingSince { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset? LastAttemptAt { get; set; }

    public string? LastError { get; set; }

    /// <summary>Set when the message gave up after the last retry; it then waits for a person.</summary>
    public DateTimeOffset? FailedAt { get; set; }

    /// <summary>
    /// Until when a dispatcher has claimed the row to send it (design 6.8); null when nobody has. A claimed row is not due to anyone
    /// else until then, and a row whose sender stopped before finishing it comes due again when the claim runs out.
    /// </summary>
    public DateTimeOffset? ClaimedUntil { get; set; }
}

internal sealed class OutboxOptions
{
    public const string Section = "Outbox";

    public int BatchSize { get; set; } = 20;

    /// <summary>
    /// How many emails of a batch go at once, each over a connection of its own: a mail server answers in tenths of a second, so
    /// one after another only a few a second would go. Few, since a provider limits an account's connections: an account never has
    /// more open than this, also when several streams use it.
    /// </summary>
    public int Senders { get; set; } = 4;

    public int MaxAttempts { get; set; } = 8;

    /// <summary>Whether every email of this deployment lands in a catcher (<c>Email:Caught</c>, design 8.19.1), whatever the section says.</summary>
    public bool MailCaught { get; set; }
}
