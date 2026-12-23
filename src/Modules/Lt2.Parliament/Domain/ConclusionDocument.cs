namespace Lt2.Parliament.Domain;

/// <summary>
/// <c>parliament.conclusion_document</c> (design 5.1, 8.32.3): a main committee's conclusion ("Pagrindinio komiteto išvada",
/// or its "papildoma išvada") the open data's TAIS projects linked to a bill, found by the import and read once by the
/// conclusions reader. Its text is kept raw once read.
/// </summary>
internal sealed class ConclusionDocument
{
    /// <summary>The e-seimas document id (TAK), 32 hexadecimal characters.</summary>
    public string Id { get; set; } = "";

    /// <summary>The bill it is listed for, without its revision.</summary>
    public string BillNumber { get; set; } = "";

    /// <summary>When the import first found it.</summary>
    public DateTimeOffset FoundAt { get; set; }

    /// <summary>One of <see cref="ConclusionDocumentStatuses"/>.</summary>
    public string Status { get; set; } = ConclusionDocumentStatuses.Pending;

    /// <summary>Failed fetches so far; after <see cref="ConclusionRules.MaxAttempts"/> it fails for good.</summary>
    public int Attempts { get; set; }

    public DateTimeOffset? ReadAt { get; set; }

    /// <summary>The text as e-seimas gave it, gzip; null until read.</summary>
    public byte[]? Body { get; set; }

    /// <summary>The day it is dated, when its text gave one: of two that speak of a proposal the later counts (design 8.33.2).</summary>
    public DateOnly? Day { get; set; }

    /// <summary>The <c>ConclusionOpinionParser.Version</c> its lines on MPs' proposals were read with; 0 until they are.</summary>
    public int OpinionsVersion { get; set; }

    /// <summary>Why it failed (<see cref="ReadingProblems"/>); null otherwise.</summary>
    public string? Problem { get; set; }
}
