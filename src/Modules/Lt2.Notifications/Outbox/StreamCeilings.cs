using Lt2.SharedKernel;

namespace Lt2.Notifications.Outbox;

/// <summary>
/// A stream's daily ceiling (design 8.19.3): the sender-side limit that keeps a stream under its mailbox's cap at the provider.
/// A pure rule; the dispatcher counts the sends and leaves a stream's messages waiting when it has none left.
/// </summary>
internal static class StreamCeilings
{
    /// <summary>The window the ceiling counts over.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    /// <summary>How many more emails the stream may send now: unlimited when the ceiling is 0 (or below), else what is left of it.</summary>
    public static int Remaining(int ceiling, int sentInWindow) =>
        ceiling <= 0 ? int.MaxValue : Math.Max(0, ceiling - Math.Max(0, sentInWindow));

    /// <summary>Whether the stream has sent its ceiling and must wait.</summary>
    public static bool Reached(int ceiling, int sentInWindow) => Remaining(ceiling, sentInWindow) == 0;

    /// <summary>
    /// The setting that holds a stream's ceiling; null for the alerts (design 9.4), a few emails to a few people, which must go when
    /// the rest does not.
    /// </summary>
    public static SettingKey<int>? KeyOf(string stream) => stream switch
    {
        EmailStreams.Alerts => null,
        EmailStreams.Codes => SettingKeys.EmailCeilingCodesPerDay,
        EmailStreams.Notices => SettingKeys.EmailCeilingNoticesPerDay,
        EmailStreams.Mp => SettingKeys.EmailCeilingMpPerDay,
        _ => throw new ArgumentOutOfRangeException(nameof(stream), stream, "Unknown email stream."),
    };

    /// <summary>The stream's ceiling now; 0, none, for a stream without a setting.</summary>
    public static async Task<int> OfAsync(string stream, ISettings settings, CancellationToken cancellationToken) =>
        KeyOf(stream) is { } key ? await settings.GetAsync(key, cancellationToken) : 0;
}

/// <summary>A row of <c>notify.stream_send</c>: one email sent on a stream, so the ceiling can count the last 24 hours. No address, no kind.</summary>
internal sealed class StreamSend
{
    public Guid Id { get; set; }

    public string Stream { get; set; } = "";

    public DateTimeOffset SentAt { get; set; }
}

/// <summary>
/// A row of <c>notify.mailbox_refusal_run</c> (design 8.19.6): how many mailbox refusals in a row a stream has had since its last
/// successful send, so the dispatcher sees the run across batches, calls and restarts (<see cref="Transports.SmtpRefusals.IsDeadMailbox"/>).
/// No address.
/// </summary>
internal sealed class MailboxRefusalRun
{
    public string Stream { get; set; } = "";

    public int Refusals { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
