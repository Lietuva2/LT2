using Lt2.SharedKernel;

namespace Lt2.Notifications.Push;

/// <summary>
/// <c>notify.push_device</c> (design 8.34): a browser a member turned phone notifications on in. The address and the two keys are
/// the browser's own subscription: whoever holds them can send to that browser only with the site's key as well. Private; the
/// person sees and removes their own; deleted with the account, or when the push service says the subscription ended.
/// </summary>
internal sealed class PushDevice
{
    /// <summary>The SHA-256 of <see cref="Endpoint"/>, hex: the browser works out its own, so the page can say "this device".</summary>
    public string Id { get; set; } = "";

    public Guid UserId { get; set; }

    /// <summary>The address at the push service, a secret of the browser's: never answered by the API, logged or exported.</summary>
    public string Endpoint { get; set; } = "";

    /// <summary>The browser's public key (P-256, uncompressed), under which each message is encrypted (RFC 8291).</summary>
    public byte[] P256dh { get; set; } = [];

    /// <summary>The browser's authentication secret of 16 bytes (RFC 8291).</summary>
    public byte[] Auth { get; set; } = [];

    /// <summary>One of <see cref="PushServices"/>.</summary>
    public string Service { get; set; } = "";

    public DateTimeOffset AddedAt { get; set; }

    /// <summary>
    /// The ids it had before its push service gave it other addresses, newest first, at most <see cref="PushRules.EarlierIds"/>: a
    /// list opened before that still names one of them, and "Pašalinti" there means this device.
    /// </summary>
    public string[] EarlierIds { get; set; } = [];

    /// <summary>Since when its push service has refused every notification; null while it takes them (<see cref="PushRules.RefusedFor"/>).</summary>
    public DateTimeOffset? RefusedSince { get; set; }
}

/// <summary>
/// <c>notify.push_message</c> (design 8.34): a notification waiting to go to one device, written in the follow job's transaction.
/// Deleted when it is sent, refused or past <see cref="ExpiresAt"/>, and with its device.
/// </summary>
internal sealed class PushMessage
{
    public Guid Id { get; set; }

    public string DeviceId { get; set; } = "";

    /// <summary>The message as the browser gets it (<see cref="PushNote.Json"/>), before encryption: the Seimas and the bill only.</summary>
    public string Payload { get; set; } = "";

    /// <summary>The <see cref="MessageKinds"/> of what it tells: a withdrawn consent takes back what waits of a kind (design 8.34.4).</summary>
    public List<string> Kinds { get; set; } = [];

    /// <summary>The members' profiles it names (<see cref="OutboxMessage.AboutMembers"/>): one switched off or deleted takes it back.</summary>
    public List<string> AboutMembers { get; set; } = [];

    /// <summary>The first notification on a device: the answer to the person's own press, so it goes at any hour (<see cref="PushRules.MayGoAt"/>).</summary>
    public bool Welcome { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When it may be tried next; moved on when a worker takes it, so another worker or a restart does not send it at the same time.</summary>
    public DateTimeOffset DueAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public int Attempts { get; set; }
}
