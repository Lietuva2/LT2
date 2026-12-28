using Lt2.Parliament.Domain;

namespace Lt2.Parliament.Import.Agenda;

/// <summary>
/// <c>parliament.planned_item</c> (design 5.1): a bill planned for a sitting. A row is replaced when its stage changes and
/// gets <c>gone_at</c> when its day no longer lists the bill; a moderator's row (source <c>moderator</c>) takes precedence
/// over the others for the same bill until a moderator changes it again.
/// </summary>
internal sealed class PlannedItem
{
    public Guid Id { get; set; }

    public string BillNumber { get; set; } = "";

    public DateOnly PlannedDate { get; set; }

    public string? Stage { get; set; }

    /// <summary>
    /// The bill's place in its day's agenda, 1 first (design 8.11.1, "The order within a day"): an entered line's place in the
    /// day's text, the approved agenda's order (its sittings by time, each in its own order); null for
    /// a moderator's row, which takes the place of the bill's other row of that day (<see cref="Infrastructure.PlannedAgenda"/>).
    /// </summary>
    public int? Position { get; set; }

    public string? SourceUrl { get; set; }

    /// <summary>One of <see cref="PlannedSources"/>.</summary>
    public string Source { get; set; } = PlannedSources.Entry;

    public DateTimeOffset FirstSeen { get; set; }

    public DateTimeOffset LastSeen { get; set; }

    public DateTimeOffset? GoneAt { get; set; }

    /// <summary>The moderator who entered or confirmed it.</summary>
    public Guid? ConfirmedBy { get; set; }

    public string? Note { get; set; }
}
