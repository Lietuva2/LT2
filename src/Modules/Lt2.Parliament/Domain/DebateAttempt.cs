namespace Lt2.Parliament.Domain;

/// <summary>
/// <c>parliament.debate_attempt</c> (design 5.1, 8.29.4): the server's last try at an agenda item's debate summaries from the
/// sitting's stenogram, so an item it could not summarise waits before it is tried again. One row per item; the provider's
/// asks a Vilnius day are counted from it. No text is kept.
/// </summary>
internal sealed class DebateAttempt
{
    public long AgendaItemId { get; set; }

    public DateTimeOffset TriedAt { get; set; }

    /// <summary>One of <c>DebateAttemptOutcomes</c>.</summary>
    public string Outcome { get; set; } = "";

    /// <summary>Whether this try asked the provider (it counts against <c>Ai:SummariesPerDay</c>).</summary>
    public bool AskedProvider { get; set; }

    /// <summary>When the item may be tried again; null after a save, after a moderator removed the summaries, and after the second try to write older summaries again.</summary>
    public DateTimeOffset? NextAt { get; set; }
}
