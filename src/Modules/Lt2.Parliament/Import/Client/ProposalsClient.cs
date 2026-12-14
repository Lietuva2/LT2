using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Lt2.Parliament.Import.Client;

/// <summary>
/// Configuration section <c>Proposals</c> (design 7.2): where the proposals to draft acts are read from, the data portal's
/// API (<c>https://get.data.gov.lt/</c>), not the Seimas's open-data service. Empty <see cref="BaseAddress"/> means they are
/// not read; the host must also be on <c>Outbound:AllowedHosts</c>.
/// </summary>
internal sealed class ProposalsOptions
{
    public const string Section = "Proposals";

    /// <summary>Base address, ending in a slash. Production: <c>https://get.data.gov.lt/</c>.</summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>The dataset's model, relative to <see cref="BaseAddress"/>.</summary>
    public string ModelPath { get; set; } = "datasets/gov/lrsk/pasiulyti_ta/Pasiulymas";

    /// <summary>How many rows one answer may hold; the term's proposals are about 2 000 a year (seen 2026-12-14).</summary>
    public int Limit { get; set; } = 20_000;

    public double TimeoutSeconds { get; set; } = 120;
}

/// <summary>
/// The proposals to draft acts registered since a day (design 7.2), as one answer. Returns the raw body for the import to
/// store; fails with <see cref="SeimasUnavailableException"/> when the portal cannot be reached or gives no JSON.
/// </summary>
internal interface IProposalsClient
{
    Task<SeimasResponse> GetAsync(DateOnly from, CancellationToken cancellationToken);
}

internal sealed class ProposalsClient(IHttpClientFactory httpClients, IOptions<ProposalsOptions> options, TimeProvider clock) : IProposalsClient
{
    public const string HttpClientName = "data-gov-proposals";

    /// <summary>The key the answer is stored and tracked under (<c>raw_document.request</c>), one per term start.</summary>
    public static SeimasRequest Request(DateOnly from) =>
        new(ProposalsRequest.Service, ProposalsRequest.FromParameter, from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// <summary>
    /// The query in Spinta's syntax: the rows registered from <paramref name="from"/> on, only the fields read, all at once.
    /// </summary>
    public static string Query(string modelPath, DateOnly from, int limit) =>
        $"{modelPath.Trim('/')}/:format/json?reg_data>=\"{from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}\""
        + "&select(_id,reg_data,reg_nr,pavadinimas,nuoroda,parengusi_inst,seimo_narys)"
        + $"&limit({limit.ToString(CultureInfo.InvariantCulture)})";

    public async Task<SeimasResponse> GetAsync(DateOnly from, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var request = Request(from);
        var baseAddress = settings.BaseAddress ?? throw new InvalidOperationException("Proposals:BaseAddress is not set.");
        var url = new Uri(baseAddress, Query(settings.ModelPath, from, settings.Limit));
        var http = httpClients.CreateClient(HttpClientName);
        byte[] body;
        bool synthetic;
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken);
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

        if (!IsJson(body))
        {
            // The portal's firewall answers a blocked request with an HTML page and 200.
            throw new SeimasUnavailableException(request, "the response is not JSON");
        }

        return new SeimasResponse(request, url, body, synthetic, clock.GetUtcNow());
    }

    internal static bool IsJson(byte[] body)
    {
        if (body.Length == 0)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

/// <summary>The stored key of the proposals answer (<see cref="ProposalsClient.Request"/>): not an open-data service path.</summary>
internal static class ProposalsRequest
{
    public const string Service = "data.gov.lt/pasiulyti_ta";

    public const string FromParameter = "nuo";
}
