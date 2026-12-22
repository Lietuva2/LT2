using System.Globalization;
using System.Text.Json;
using Lt2.Parliament.Domain;

namespace Lt2.Parliament.Import.Parsing;

/// <summary>One act as read from the Register of Legal Acts (design 7.2), a row the import keeps.</summary>
internal sealed record ParsedLegalAct(
    string Id, string Number, string Kind, string Title, DateOnly AdoptedOn, DateOnly? PublishedOn, string? TarCode, DateOnly? InForceOn,
    string? InForceNote, DateOnly? RepealedOn, string Url);

/// <summary>
/// Reads the data portal's answer for the Seimas's acts in the Register of Legal Acts (its table query, JSON):
/// <c>{"data": [{"dokumento_id", "atv_dok_nr", "rusis", "pavadinimas", "priimtas", …}], "total": n}</c>. Keeps the rows with
/// an id, a number, a title, an adoption day and an https e-tar.lt link; an answer that is not that shape, that gives no
/// <c>total</c> as a number, or that holds fewer rows than it, is a <see cref="SeimasFormatException"/>. The fields read are listed in
/// <c>tests/Lt2.Parliament.ImportTests/Seimas/ASSUMPTIONS.md</c>, "Legal acts".
/// </summary>
internal static class LegalActParser
{
    public const string Data = "data";
    public const string Total = "total";
    public const string Id = "dokumento_id";
    public const string Number = "atv_dok_nr";
    public const string Kind = "rusis";
    public const string Title = "pavadinimas";
    public const string AdoptedOn = "priimtas";
    public const string PublishedOn = "paskelbta_tar";
    public const string TarCode = "tar_kodas";
    public const string InForceOn = "isigalioja";
    public const string InForceNote = "isigal_sal";
    public const string RepealedOn = "negalioja";
    public const string Link = "nuoroda";

    public static IReadOnlyList<ParsedLegalAct> Parse(byte[] body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new SeimasFormatException($"The legal acts answer is not JSON: {ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(Data, out var rows) || rows.ValueKind != JsonValueKind.Array)
            {
                throw new SeimasFormatException($"The legal acts answer has no \"{Data}\" array.");
            }

            // The query asks for every row at once; fewer rows than the total means some were left out, which would delete them,
            // and without a total nothing says the answer is whole.
            if (!root.TryGetProperty(Total, out var total) || total.ValueKind != JsonValueKind.Number || !total.TryGetInt64(out var count))
            {
                throw new SeimasFormatException($"The legal acts answer has no number \"{Total}\".");
            }

            if (count > rows.GetArrayLength())
            {
                throw new SeimasFormatException("The legal acts answer holds fewer rows than its total: raise the query's limit.");
            }

            var parsed = new List<ParsedLegalAct>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object)
                {
                    throw new SeimasFormatException("A legal acts row is not an object.");
                }

                var id = Text(row, Id)?.Trim();
                var number = Text(row, Number)?.Trim();
                var kind = Text(row, Kind)?.Trim();
                var title = Text(row, Title)?.Trim();
                if (string.IsNullOrEmpty(id) || id.Length > LegalActRules.IdMaxLength || !seen.Add(id)
                    || string.IsNullOrEmpty(number) || number.Length > LegalActRules.NumberMaxLength
                    || string.IsNullOrEmpty(title) || title.Length > LegalActRules.TitleMaxLength
                    || Day(row, AdoptedOn) is not { } adopted
                    || ETarLink(Text(row, Link)) is not { } url)
                {
                    continue;
                }

                var tarCode = Text(row, TarCode)?.Trim();
                var note = Text(row, InForceNote)?.Trim();
                parsed.Add(new ParsedLegalAct(
                    id,
                    number,
                    Cut(kind, LegalActRules.KindMaxLength) ?? "",
                    title,
                    adopted,
                    Day(row, PublishedOn),
                    tarCode is { Length: > 0 and <= LegalActRules.TarCodeMaxLength } ? tarCode : null,
                    Day(row, InForceOn),
                    Cut(note, LegalActRules.NoteMaxLength),
                    Day(row, RepealedOn),
                    url));
            }

            return parsed;
        }
    }

    private static string? Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static DateOnly? Day(JsonElement row, string name) =>
        DateOnly.TryParseExact(Text(row, name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static string? Cut(string? text, int max) =>
        string.IsNullOrEmpty(text) ? null : text.Length > max ? text[..(max - 1)] + "…" : text;

    /// <summary>Only an https address on e-tar.lt is linked.</summary>
    private static string? ETarLink(string? text) =>
        text is { Length: <= LegalActRules.UrlMaxLength } && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && (uri.IdnHost == "e-tar.lt" || uri.IdnHost == "www.e-tar.lt")
            ? text
            : null;
}
