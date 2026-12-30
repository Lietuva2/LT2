namespace Lt2.SharedKernel;

/// <summary>
/// What an official document is to the AI (design 8.11.4, 8.13): the bill's own text, its explanatory note (aiškinamasis
/// raštas), its comparison version (lyginamasis variantas: the law's text with what the bill takes out and puts in marked), or
/// official text a moderator pasted, whose document and address the assistant does not know.
/// </summary>
public static class BillDocumentKinds
{
    public const string ExplanatoryNote = "explanatory-note";
    public const string BillText = "bill-text";
    public const string Comparison = "comparison";
    public const string Pasted = "pasted";
}

/// <summary>The address of a bill's text on e-seimas: each version of a bill is a document with an address of its own.</summary>
public static class BillTextAddresses
{
    private const string Prefix = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/";

    /// <summary>Whether the address is a bill's text, of any version.</summary>
    public static bool IsBillText(string? address) => address?.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) is true;
}

/// <summary>
/// One official document a description may be made from (design 8.13): its kind (<see cref="BillDocumentKinds"/>), its
/// plain text and the address it was read from (null for pasted text). Official text only: nothing users wrote, no
/// personal data.
/// </summary>
public sealed record BillDocument(string Kind, string Text, string? Address);

/// <summary>
/// The one way to read a bill's official documents for its AI description (design 8.13): the bill's text and its
/// explanatory note, each with its address, so the assistant can say which one the description rests on and that
/// address is shown beside it. The Parliament module reads them from e-seimas when <c>ESeimas:BaseAddress</c> is set
/// (design 8.13, "Reading the official texts"); otherwise the Appeals module's "unavailable" source stands and the job
/// makes nothing.
/// </summary>
public interface IBillTextSource
{
    /// <summary>Whether a reader exists at all; false means the job has nothing to read and makes nothing.</summary>
    bool CanRead { get; }

    /// <summary>
    /// The bill's official documents that could be read now, the explanatory note first; empty or null when none could (the
    /// job tries the bill again after seven days, or the next day while the bill has no address). A bill without an address is
    /// looked up by its number first.
    /// </summary>
    Task<IReadOnlyList<BillDocument>?> ReadAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>
    /// The bill's comparison version, with what it takes out and puts in marked; null when it has none or it could not be read now.
    /// Read only when the assistant found the documents of <see cref="ReadAsync"/> not enough.
    /// </summary>
    Task<BillDocument?> ReadComparisonAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>Whether the address of the bill's text is known; asked after a read that gave nothing.</summary>
    Task<bool> HasAddressAsync(string billNumber, CancellationToken cancellationToken);
}

/// <summary>
/// The Seimas's newest text on a bill, whole, for checking its description (design 8.13.3): the text itself, the number it is
/// known by ("XVP-2135(2)", "XV-1313") and its day (registered, or published in the Teisės aktų registras).
/// </summary>
public sealed record NewestBillText(string Text, string Number, DateOnly? Day);

/// <summary>
/// The one way to read what a bill's description is checked against (design 8.13.3): before publication the bill's text on
/// e-seimas, after publication the adopted act's from the register. Worker only: the Parliament module reads them when
/// <c>ESeimas:BaseAddress</c> and <c>LegalActs:BaseAddress</c> are set; elsewhere the Appeals module's "unavailable" source
/// stands.
/// </summary>
public interface INewestBillTexts
{
    /// <summary>Whether the bills' current texts (a newer version, or after Svarstymas) can be read here.</summary>
    bool CanReadConsidered { get; }

    /// <summary>Whether the published acts' texts can be read here.</summary>
    bool CanReadActs { get; }

    /// <summary>The bill's text as the Seimas last linked it; null when it could not be read now.</summary>
    Task<NewestBillText?> ReadConsideredAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>The text of a published act by its id in the register (<see cref="BillCheckpoints.ActId"/>); null when it could not be read now.</summary>
    Task<NewestBillText?> ReadActAsync(string actId, CancellationToken cancellationToken);
}
