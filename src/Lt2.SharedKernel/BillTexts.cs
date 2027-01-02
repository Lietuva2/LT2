using System.Text.RegularExpressions;

namespace Lt2.SharedKernel;

/// <summary>
/// What an official document is to the AI (design 8.11.4, 8.13): the bill's own text, its explanatory note (aiškinamasis
/// raštas), or that of an earlier version when its own version has none, its comparison version (lyginamasis variantas: the
/// law's text with what the bill takes out and puts in marked), or official text a moderator pasted, whose
/// document and address the assistant does not know.
/// </summary>
public static class BillDocumentKinds
{
    public const string ExplanatoryNote = "explanatory-note";

    /// <summary>The explanatory note of an earlier version of the bill: the bill may no longer do all it speaks of.</summary>
    public const string EarlierExplanatoryNote = "explanatory-note-earlier";

    public const string BillText = "bill-text";
    public const string Comparison = "comparison";
    public const string Pasted = "pasted";
}

/// <summary>
/// The address of a document on e-seimas (<c>…/portal/legalAct/lt/{category}/{id}</c>): each version of a bill (category TAP) is a
/// document with an address of its own. The Seimas's data can put a slash, a query or a fragment after the id: which document an
/// address names is asked here and nowhere else, and the address itself stays as it was given.
/// </summary>
public static partial class BillTextAddresses
{
    private const string BillCategory = "tap/";

    /// <summary>Whether the address is a bill's text, of any version.</summary>
    public static bool IsBillText(string? address) => DocumentOf(address)?.StartsWith(BillCategory, StringComparison.Ordinal) is true;

    /// <summary>The id of the bill's text the address names, in the form e-seimas's documents are read by, or null.</summary>
    public static string? BillDocumentId(string? address) =>
        DocumentOf(address) is { } document && document.StartsWith(BillCategory, StringComparison.Ordinal) && ReadableId().IsMatch(document[BillCategory.Length..])
            ? document[BillCategory.Length..]
            : null;

    /// <summary>Whether two addresses are one document: the same e-seimas document, or the same address of anything else.</summary>
    public static bool Same(string? one, string? other) =>
        one is not null && other is not null && (one == other || (DocumentOf(one) is { } document && document == DocumentOf(other)));

    /// <summary>The e-seimas document an address names, "{category}/{id}" in lower case; null for any other address.</summary>
    private static string? DocumentOf(string? address) =>
        address is not null && Document().Match(address) is { Success: true } m ? m.Groups["document"].Value.ToLowerInvariant() : null;

    [GeneratedRegex(@"^https://e-seimas\.lrs\.lt/portal/legalAct/lt/(?<document>[A-Z]+/[^/?#\s]+)(?:[/?#]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Document();

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex ReadableId();
}

/// <summary>
/// One official document a description may be made from (design 8.13): its kind (<see cref="BillDocumentKinds"/>), its
/// plain text and the address it was read from (null for pasted text). Official text only: nothing users wrote, no
/// personal data.
/// </summary>
public sealed record BillDocument(string Kind, string Text, string? Address);

/// <summary>
/// One read of a bill's official documents (design 8.13): those that could be read now, the explanatory note first, and
/// <paramref name="Address"/>, the bill's version they were read for (its text's address), also when none could be read; null while
/// nobody knows the bill's address. What is made from them is that version's, whichever document it rests on.
/// </summary>
public sealed record BillReading(string? Address, IReadOnlyList<BillDocument> Documents)
{
    /// <summary>Nothing read, and no address to read from.</summary>
    public static BillReading Nothing { get; } = new(null, []);
}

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
    /// The bill's official documents that could be read now; none when none could (the
    /// job tries the bill again after seven days, or the next day while the bill has no address). A bill without an address is
    /// looked up by its number first.
    /// </summary>
    Task<BillReading> ReadAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>
    /// The bill's explanatory note alone, for the keywords its authors gave (design 8.13.5), and the other bills its page lists beside it. Null
    /// when the page could not be read now; a page without a note gives an answer without one. Not looked up by its number when it has no address.
    /// </summary>
    Task<BillNote?> ReadNoteAsync(string billNumber, CancellationToken cancellationToken) => Task.FromResult<BillNote?>(null);

    /// <summary>The bills alone that the bill's page lists beside it, its package; null when it could not be read now, or the bill has no address.</summary>
    Task<IReadOnlyList<string>?> ReadPackageAsync(string billNumber, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>?>(null);

    /// <summary>
    /// The comparison version of the bill's version at <paramref name="address"/> (<see cref="BillReading.Address"/>), so that it is never
    /// put beside another version's documents, with what it takes out and puts in marked; null when it has none or it could not be read now.
    /// Read only when the assistant found the documents of <see cref="ReadAsync"/> not enough.
    /// </summary>
    Task<BillDocument?> ReadComparisonAsync(string billNumber, string? address, CancellationToken cancellationToken);
}

/// <summary>
/// A bill's explanatory note (null when none is listed or it could not be read) and the numbers of the bills its page lists beside it, its package
/// (null while the bill has no address to read them from).
/// </summary>
public sealed record BillNote(string? Text, IReadOnlyList<string>? Related);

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
