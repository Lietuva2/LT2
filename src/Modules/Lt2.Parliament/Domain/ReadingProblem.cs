namespace Lt2.Parliament.Domain;

/// <summary>
/// <c>parliament.reading_problem</c> (design 5.1, 7.2): a read of an e-seimas document that failed or was held, for
/// <c>/seimo-duomenys</c>. The same problem with the same document again on the same Vilnius day only moves
/// <see cref="LastAt"/> and counts <see cref="Times"/>. Deleted 90 days after its last time.
/// </summary>
internal sealed class ReadingProblem
{
    public Guid Id { get; set; }

    /// <summary>What was read, one of <see cref="ReadingSources"/>.</summary>
    public string Source { get; set; } = "";

    /// <summary>The document's or the search's address on e-seimas.</summary>
    public string Address { get; set; } = "";

    /// <summary>The sitting day the document is for, when known.</summary>
    public DateOnly? Day { get; set; }

    /// <summary>One of <see cref="ReadingProblems"/>.</summary>
    public string Code { get; set; } = "";

    /// <summary>The problem's detail, made by the server (an HTTP status, a day, counts); never a fault's own text.</summary>
    public string? Detail { get; set; }

    public DateTimeOffset FirstAt { get; set; }

    public DateTimeOffset LastAt { get; set; }

    public int Times { get; set; }
}
