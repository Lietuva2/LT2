namespace Lt2.Parliament.Import.Agenda;

/// <summary>
/// <c>parliament.agenda_snapshot</c>: an agenda document's text as fetched, kept raw, then parsed (design 5.1, 8.4). A fetch whose body,
/// stand-in mark and outcome are those of the latest text kept for the address stores nothing new and only moves that
/// row's <see cref="LastFetchedAt"/>; a row not fetched again for <see cref="Retention"/> is deleted.
/// </summary>
internal sealed class AgendaSnapshot
{
    /// <summary>
    /// How long a kept text lasts after its last fetch (owner, 2026-11-29): nothing reads an older one; the parsed rows live in
    /// <c>planned_item</c>, and no re-import or parser change reads the texts again.
    /// </summary>
    internal static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    public Guid Id { get; set; }

    public string Url { get; set; } = "";

    public string Sha256 { get; set; } = "";

    public byte[] Body { get; set; } = [];

    public bool Synthetic { get; set; }

    /// <summary>When this body was first fetched.</summary>
    public DateTimeOffset FetchedAt { get; set; }

    /// <summary>When this body was last fetched: the last read of the document while it stays the same.</summary>
    public DateTimeOffset LastFetchedAt { get; set; }

    /// <summary>Why the document could not be read; null when it was.</summary>
    public string? Failure { get; set; }

    public int Rows { get; set; }
}
