using System.Net;

namespace Lt2.SeimasStandIn;

/// <summary>
/// The stand-in in-process, for tests: answers what the container would answer, without a socket. <see cref="FailWhen"/>
/// simulates an outage (the request fails as a dropped connection), so a test can break the service mid-import.
/// </summary>
internal sealed class StandInHandler(StandInResponses responses) : HttpMessageHandler
{
    private int _count;

    /// <summary>Requests answered or refused so far.</summary>
    public int RequestCount => _count;

    /// <summary>Every path and query asked for, in order.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>Return true to drop the connection for this request.</summary>
    public Func<HttpRequestMessage, bool>? FailWhen { get; set; }

    public StandInResponses Responses => responses;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Interlocked.Increment(ref _count);
        var uri = request.RequestUri ?? throw new InvalidOperationException("No request address.");
        lock (Requests)
        {
            Requests.Add(uri.PathAndQuery);
        }

        if (FailWhen?.Invoke(request) == true)
        {
            throw new HttpRequestException("Stand-in: connection dropped (simulated outage).");
        }

        var answer = Answer(uri, responses);
        var message = new HttpResponseMessage((HttpStatusCode)answer.Status) { Content = new ByteArrayContent(answer.Body), RequestMessage = request };
        message.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(uri.AbsolutePath == "/darbotvarke" ? "text/html" : uri.AbsolutePath.StartsWith(ProposalsPath, StringComparison.Ordinal) || uri.AbsolutePath == LegalActsPath ? "application/json" : "text/xml") { CharSet = "utf-8" };
        message.Headers.Add(StandInResponses.SyntheticHeader, "1");
        return Task.FromResult(message);
    }

    /// <summary>
    /// The day the agenda page is rendered for; tests set it. The container uses today in UTC: its chiseled image has no
    /// time-zone data, and the sittings it writes are at least two days ahead anyway.
    /// </summary>
    public static Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>data.gov.lt's proposals to draft acts (design 7.2): every query of the model gets the one invented answer.</summary>
    public const string ProposalsPath = "/datasets/gov/lrsk/pasiulyti_ta/Pasiulymas";

    /// <summary>The data portal's table query of the Register of Legal Acts (design 7.2): every query gets the one invented answer.</summary>
    public const string LegalActsPath = "/v1/data/organizations/188605295/tables/teisesaktai_dokumentas/query";

    /// <summary>Shared by the in-process handler and the HTTP host: paths under <c>/sip/</c> (open data) and <c>/darbotvarke</c> (the invented agenda page).</summary>
    public static StandInResponse Answer(Uri uri, StandInResponses responses)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(responses);
        if (uri.AbsolutePath == "/darbotvarke")
        {
            return responses.AgendaTemplate is { } template
                ? new StandInResponse(200, System.Text.Encoding.UTF8.GetBytes(StandInResponses.RenderAgenda(template, Today())))
                : new StandInResponse(404, "Not found."u8.ToArray());
        }

        if (uri.AbsolutePath.StartsWith(ProposalsPath, StringComparison.Ordinal))
        {
            return responses.Proposals is { } proposals ? new StandInResponse(200, proposals) : new StandInResponse(404, "Not found."u8.ToArray());
        }

        if (uri.AbsolutePath == LegalActsPath)
        {
            return responses.LegalActs is { } acts ? new StandInResponse(200, acts) : new StandInResponse(404, "Not found."u8.ToArray());
        }

        const string prefix = "/sip/";
        var path = uri.AbsolutePath;
        if (!path.StartsWith(prefix, StringComparison.Ordinal) || path.Length == prefix.Length)
        {
            return new StandInResponse(404, "Not found."u8.ToArray());
        }

        var service = Uri.UnescapeDataString(path[prefix.Length..]);
        var query = uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Select(p => new KeyValuePair<string, string>(Uri.UnescapeDataString(p[0]), p.Length > 1 ? Uri.UnescapeDataString(p[1]) : ""));
        return responses.Respond(service, query);
    }
}
