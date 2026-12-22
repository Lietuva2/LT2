using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.Client;
using Lt2.Parliament.Import.Parsing;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lt2.Parliament.Import.BillTexts;

/// <summary>
/// Design 8.13.3, "The check job": the texts a description is checked against, for the worker. A bill's after Svarstymas is the
/// document its e-seimas address names (<c>parliament.bill.e_seimas_url</c>, the revision the open data last linked), with the
/// registration number and day of its portal page, which must be the bill's; a problem is noted for <c>/seimo-duomenys</c>
/// (source <c>bill-text</c>). A published act's is <c>tekstas_lt</c> of its row in the data portal's register, the row the
/// import read it from (design 7.2). Nothing is kept.
/// </summary>
internal sealed partial class NewestBillTextReader(
    IHttpClientFactory http,
    IOptions<ESeimasOptions> eSeimas,
    IOptions<LegalActsOptions> legalActs,
    IDbContextFactory<ParliamentDb> contexts,
    TimeProvider clock,
    ILogger<NewestBillTextReader> logger) : INewestBillTexts
{
    private const string TextColumn = "tekstas_lt";

    public bool CanReadConsidered => eSeimas.Value.BaseAddress is not null;

    public bool CanReadActs => legalActs.Value.BaseAddress is not null;

    [GeneratedRegex("^[0-9A-Za-z.]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ActIdPattern();

    public async Task<NewestBillText?> ReadConsideredAsync(string billNumber, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(billNumber);
        if (eSeimas.Value.BaseAddress is not { } baseAddress)
        {
            return null;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var address = await db.Bills.Where(b => b.Number == billNumber).Select(b => b.ESeimasUrl).FirstOrDefaultAsync(cancellationToken);
        if (BillTextPages.BillDocumentId(address) is not { } id)
        {
            logger.LogInformation("Newest text of {Bill}: no e-seimas address to read it from", billNumber);
            return null;
        }

        using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
        var (page, problem) = await BodyAsync(client, new Uri(baseAddress, $"portal/legalAct/lt/TAP/{id}"), cancellationToken);
        var code = ReadingProblems.FetchFailed;
        var (number, day) = BillTextPages.Registration(page);
        if (problem is null && (number is null || BillNumbers.Whole(number)?.Number != billNumber))
        {
            (code, problem) = (ReadingProblems.NoBillNumber, number ?? "");
        }

        var text = "";
        if (problem is null)
        {
            (text, problem) = await BodyAsync(client, new Uri(baseAddress, $"rs/legalact/TAP/{id}/"), cancellationToken);
        }

        if (problem is not null)
        {
            var portal = BillTextReader.PortalAddress(id);
            logger.LogWarning("Newest text of {Bill}: {Address} {Problem} {Detail}", billNumber, portal, code, problem);
            await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.BillText, [new ReadingProblemNote(portal, null, code, problem.Length == 0 ? null : problem)], cancellationToken);
            return null;
        }

        return BillTextPages.PlainText(text) is { Length: > 0 } plain ? new NewestBillText(plain, number!, day) : null;
    }

    public async Task<NewestBillText?> ReadActAsync(string actId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actId);
        var settings = legalActs.Value;
        if (settings.BaseAddress is not { } baseAddress || !ActIdPattern().IsMatch(actId))
        {
            return null;
        }

        var query = new LegalActsQuery($"{LegalActParser.Id}={actId}", LegalActParser.Id, $"{LegalActParser.Id},{LegalActParser.Number},{LegalActParser.PublishedOn},{TextColumn}", 1);
        try
        {
            using var client = http.CreateClient(LegalActsClient.HttpClientName);
            using var response = await client.PostAsJsonAsync(new Uri(baseAddress, settings.QueryPath.TrimStart('/')), query, cancellationToken);
            response.EnsureSuccessStatusCode();
            var read = Act(await response.Content.ReadAsByteArrayAsync(cancellationToken), actId);
            if (read is null)
            {
                logger.LogWarning("Text of act {Act}: the register's answer holds none", actId);
            }

            return read;
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            logger.LogWarning("Text of act {Act} not read: {Reason}", actId, AgendaDocumentReader.Reason(ex));
            return null;
        }
    }

    /// <summary>
    /// The act's text in the register's answer (<c>{"data": [{"dokumento_id", "atv_dok_nr", "paskelbta_tar", "tekstas_lt"}]}</c>),
    /// its empty lines left out; null when the answer is not that, is of another act, or has no text.
    /// </summary>
    internal static NewestBillText? Act(byte[] body, string actId)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(LegalActParser.Data, out var rows) || rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() != 1
                || rows[0] is not { ValueKind: JsonValueKind.Object } row
                || Text(row, LegalActParser.Id) != actId
                || Text(row, LegalActParser.Number)?.Trim() is not { Length: > 0 } number
                || Text(row, TextColumn) is not { } text)
            {
                return null;
            }

            var lines = new StringBuilder();
            foreach (var raw in text.Split('\n'))
            {
                var line = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (line.Length > 0)
                {
                    lines.Append(line).Append('\n');
                }
            }

            DateOnly? day = DateOnly.TryParseExact(Text(row, LegalActParser.PublishedOn), "yyyy-MM-dd", out var published) ? published : null;
            return lines.Length == 0 ? null : new NewestBillText(lines.ToString().TrimEnd(), number, day);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static async Task<(string Body, string? Problem)> BodyAsync(HttpClient client, Uri address, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync(address, cancellationToken);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadAsStringAsync(cancellationToken), null);
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            return ("", AgendaDocumentReader.Reason(ex));
        }
    }
}
