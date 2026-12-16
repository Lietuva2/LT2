using System.Globalization;
using System.Net.Http.Json;
using Lt2.Parliament.Domain;
using Microsoft.Extensions.Options;

namespace Lt2.Parliament.Import.Client;

/// <summary>
/// Configuration section <c>LegalActs</c> (design 7.2): where the acts the Seimas adopted are read from, the Lithuanian Data
/// Portal's public API (<c>https://api.dataportal.gov.lt/</c>, its copy of the Register of Legal Acts, data.gov.lt dataset
/// 2613), not the Seimas's open-data service. Empty <see cref="BaseAddress"/> means they are not read; its host joins the
/// outbound allowlist by itself.
/// </summary>
internal sealed class LegalActsOptions
{
    public const string Section = "LegalActs";

    /// <summary>Base address, ending in a slash. Production: <c>https://api.dataportal.gov.lt/</c>.</summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>The table's query endpoint, relative to <see cref="BaseAddress"/>: the Seimas Chancellery's (188605295) TAR table.</summary>
    public string QueryPath { get; set; } = "v1/data/organizations/188605295/tables/teisesaktai_dokumentas/query";

    /// <summary>How many rows one answer may hold (the API allows 100 000); the Seimas adopts about 700 acts a year (seen 2026-12-16).</summary>
    public int Limit { get; set; } = 20_000;

    public double TimeoutSeconds { get; set; } = 120;
}

/// <summary>
/// The acts the Seimas adopted since a day (design 7.2), as one answer. Returns the raw body for the import to store; fails
/// with <see cref="SeimasUnavailableException"/> when the portal cannot be reached or gives no JSON.
/// </summary>
internal interface ILegalActsClient
{
    Task<SeimasResponse> GetAsync(DateOnly from, CancellationToken cancellationToken);
}

internal sealed class LegalActsClient(IHttpClientFactory httpClients, IOptions<LegalActsOptions> options, TimeProvider clock) : ILegalActsClient
{
    public const string HttpClientName = "dataportal-legal-acts";

    /// <summary>The columns read; the act's full text (<c>tekstas_lt</c>) is not.</summary>
    public const string Columns =
        "dokumento_id,atv_dok_nr,rusis,pavadinimas,priimtas,paskelbta_tar,tar_kodas,isigalioja,isigal_sal,negalioja,nuoroda";

    /// <summary>The key the answer is stored and tracked under (<c>raw_document.request</c>), one per term start.</summary>
    public static SeimasRequest Request(DateOnly from) =>
        new(LegalActsRequest.Service, LegalActsRequest.FromParameter, from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// <summary>
    /// The query in the portal's syntax: the Seimas's acts adopted from <paramref name="from"/> on, only the columns read, in a
    /// stable order, all at once.
    /// </summary>
    public static LegalActsQuery Query(DateOnly from, int limit) => new(
        $"priemusi_inst={LegalActRules.Seimas}&priimtas._ge={from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
        "priimtas,dokumento_id",
        Columns,
        limit);

    public async Task<SeimasResponse> GetAsync(DateOnly from, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var request = Request(from);
        var baseAddress = settings.BaseAddress ?? throw new InvalidOperationException("LegalActs:BaseAddress is not set.");
        var url = new Uri(baseAddress, settings.QueryPath.TrimStart('/'));
        var http = httpClients.CreateClient(HttpClientName);
        byte[] body;
        bool synthetic;
        try
        {
            using var response = await http.PostAsJsonAsync(url, Query(from, settings.Limit), cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new SeimasUnavailableException(request, $"HTTP {(int)response.StatusCode}");
            }

            body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            synthetic = SyntheticMarker.IsOn(response, body);
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken))
        {
            throw new SeimasUnavailableException(request, ex.GetType().Name, ex);
        }

        if (!ProposalsClient.IsJson(body))
        {
            throw new SeimasUnavailableException(request, "the response is not JSON");
        }

        return new SeimasResponse(request, url, body, synthetic, clock.GetUtcNow());
    }
}

/// <summary>The body of the portal's table query (its <c>DataApiTableQueryBody</c>).</summary>
internal sealed record LegalActsQuery(
    [property: System.Text.Json.Serialization.JsonPropertyName("filter")] string Filter,
    [property: System.Text.Json.Serialization.JsonPropertyName("sort")] string Sort,
    [property: System.Text.Json.Serialization.JsonPropertyName("select")] string Select,
    [property: System.Text.Json.Serialization.JsonPropertyName("limit")] int Limit);

/// <summary>The stored key of the acts' answer (<see cref="LegalActsClient.Request"/>): not an open-data service path.</summary>
internal static class LegalActsRequest
{
    public const string Service = "data.gov.lt/teises_aktai";

    public const string FromParameter = "nuo";
}
