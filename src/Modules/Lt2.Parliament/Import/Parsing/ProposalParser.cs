using System.Globalization;
using System.Text.Json;
using Lt2.Parliament.Domain;

namespace Lt2.Parliament.Import.Parsing;

/// <summary>
/// One proposal as read from data.gov.lt (design 7.2): a row the import keeps, its bill by number, revision dropped.
/// </summary>
/// <param name="Id">The dataset's row id (<c>_id</c>).</param>
/// <param name="Revision">The project's number and revision as written (<c>reg_nr</c>).</param>
/// <param name="Institution">The sender outside the Seimas, when no MP is named (<see cref="ProposalRules.Institution"/>).</param>
internal sealed record ParsedProposal(
    Guid Id, string BillNumber, string Revision, DateOnly RegisteredOn, string Url, bool Withdrawn, IReadOnlyList<string> Authors, string? Institution);

/// <summary>
/// Reads the data portal's answer for the proposals to draft acts (<c>datasets/gov/lrsk/pasiulyti_ta/Pasiulymas</c>, Spinta's
/// JSON): <c>{"_data": [{"_id", "reg_data", "reg_nr", "pavadinimas", "nuoroda", "parengusi_inst", "seimo_narys", …}]}</c>.
/// Keeps the rows that are proposals (<see cref="ProposalRules.IsProposal"/>) to a Seimas bill, with a date and an https
/// e-seimas link; an answer that is not that shape is a <see cref="SeimasFormatException"/>. The fields read are listed in
/// <c>tests/Lt2.Parliament.ImportTests/Seimas/ASSUMPTIONS.md</c>, "Proposals".
/// </summary>
internal static class ProposalParser
{
    public const string Data = "_data";
    public const string Page = "_page";
    public const string Id = "_id";
    public const string RegisteredOn = "reg_data";
    public const string Number = "reg_nr";
    public const string Title = "pavadinimas";
    public const string Link = "nuoroda";
    public const string Institution = "parengusi_inst";
    public const string Mps = "seimo_narys";

    public static IReadOnlyList<ParsedProposal> Parse(byte[] body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new SeimasFormatException($"The proposals answer is not JSON: {ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(Data, out var rows) || rows.ValueKind != JsonValueKind.Array)
            {
                throw new SeimasFormatException($"The proposals answer has no \"{Data}\" array.");
            }

            // The query asks for every row at once; a next page means rows were left out, which would delete their proposals.
            if (root.TryGetProperty(Page, out var page) && page.ValueKind == JsonValueKind.Object
                && page.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.String)
            {
                throw new SeimasFormatException("The proposals answer has a next page: raise the query's limit.");
            }

            var parsed = new List<ParsedProposal>();
            var seen = new HashSet<Guid>();
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object)
                {
                    throw new SeimasFormatException("A proposals row is not an object.");
                }

                if (!Guid.TryParse(Text(row, Id), out var id))
                {
                    throw new SeimasFormatException($"A proposals row has no \"{Id}\".");
                }

                var title = Text(row, Title);
                var revision = Text(row, Number)?.Trim();
                if (!ProposalRules.IsProposal(title) || ProposalRules.Bill(revision) is not { } bill || !seen.Add(id))
                {
                    continue;
                }

                if (!DateOnly.TryParseExact(Text(row, RegisteredOn), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                    || HttpsLink(Text(row, Link)) is not { } url
                    || revision!.Length > ProposalRules.RevisionMaxLength)
                {
                    continue;
                }

                var authors = ProposalRules.Authors(Text(row, Mps));
                parsed.Add(new ParsedProposal(
                    id, bill, revision, day, url, ProposalRules.IsWithdrawn(title!), authors, ProposalRules.Institution(Text(row, Institution), authors)));
            }

            return parsed;
        }
    }

    private static string? Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? HttpsLink(string? text) =>
        text is { Length: <= ProposalRules.UrlMaxLength } && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? text
            : null;
}
