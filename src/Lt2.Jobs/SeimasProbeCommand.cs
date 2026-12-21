using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Lt2.Jobs;

/// <summary>
/// <c>dotnet Lt2.Worker.dll seimas-probe</c>: whether this server reaches the Seimas's open data and e-seimas, asked by
/// hand from the worker's container (design 7.2). Both sit behind Cloudflare, which answers a server it has not admitted with a
/// challenge page (HTTP 403, <c>cf-mitigated: challenge</c>); the Seimas admits a server by its address. The command asks
/// each of <see cref="Targets"/> once over IPv4 and once over IPv6 and prints one line per try. It reads nothing from the
/// database, writes nothing and sends no personal data; the hosts are fixed, so the allowlist of design 6.4 holds them.
/// </summary>
public static class SeimasProbeCommand
{
    public const string Name = "seimas-probe";

    /// <summary>
    /// The open data the import reads, and one bill's e-seimas document as the open data links it (a document stays at its
    /// address), one address each.
    /// </summary>
    public static readonly IReadOnlyList<Uri> Targets =
    [
        new("https://apps.lrs.lt/sip/p2b.ad_seimo_kadencijos"),
        new("https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/105522302f2b11f1aa25f92450b16e7d"),
    ];

    /// <summary>The hosts of <see cref="Targets"/>: the probe's allowlist.</summary>
    public static IReadOnlySet<string> Hosts { get; } = Targets.Select(t => t.IdnHost).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The families tried, in this order.</summary>
    public static readonly IReadOnlyList<AddressFamily> Families = [AddressFamily.InterNetwork, AddressFamily.InterNetworkV6];

    /// <summary>The factory's client for one family.</summary>
    public static string ClientName(AddressFamily family) =>
        family == AddressFamily.InterNetwork ? "seimas-probe-ipv4" : "seimas-probe-ipv6";

    /// <summary>Whether the arguments ask for this command: its name alone.</summary>
    public static bool Matches(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Count == 1 && string.Equals(args[0], Name, StringComparison.Ordinal);
    }

    /// <summary>
    /// Asks each target over each family through the invoker <paramref name="clientFor"/> gives for that family, and writes
    /// a line per try. Returns 0 when every target answered over IPv4 without a challenge, otherwise 1.
    /// </summary>
    public static async Task<int> RunAsync(
        Func<AddressFamily, HttpMessageInvoker> clientFor, TextWriter output, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clientFor);
        ArgumentNullException.ThrowIfNull(output);
        var allIPv4 = true;
        foreach (var family in Families)
        {
            using var client = clientFor(family);
            foreach (var target in Targets)
            {
                var (verdict, passed) = await TryAsync(client, target, timeout, cancellationToken);
                allIPv4 &= passed || family != AddressFamily.InterNetwork;
                await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{target.IdnHost,-16} {(family == AddressFamily.InterNetwork ? "IPv4" : "IPv6"),-5} {verdict}"));
            }
        }

        return allIPv4 ? 0 : 1;
    }

    /// <summary>What one answer means: let through, a Cloudflare challenge, another status, or no answer.</summary>
    public static (string Verdict, bool Passed) Describe(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var code = (int)response.StatusCode;
        if (response.Headers.TryGetValues("cf-mitigated", out var mitigated) && mitigated.Contains("challenge", StringComparer.OrdinalIgnoreCase))
        {
            return (string.Create(CultureInfo.InvariantCulture, $"{code} blocked: Cloudflare challenge"), false);
        }

        return response.IsSuccessStatusCode
            ? (string.Create(CultureInfo.InvariantCulture, $"{code} OK"), true)
            : (string.Create(CultureInfo.InvariantCulture, $"{code} {response.ReasonPhrase}"), false);
    }

    private static async Task<(string Verdict, bool Passed)> TryAsync(
        HttpMessageInvoker client, Uri target, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, target);
        request.Headers.UserAgent.ParseAdd("Lietuva2.0-import/1.0");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        var clock = Stopwatch.StartNew();
        try
        {
            using var response = await client.SendAsync(request, limit.Token);
            var (verdict, passed) = Describe(response);
            return (string.Create(CultureInfo.InvariantCulture, $"{verdict} ({clock.Elapsed.TotalSeconds:0.0} s)"), passed);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (string.Create(CultureInfo.InvariantCulture, $"no answer in {timeout.TotalSeconds:0} s"), false);
        }
        catch (HttpRequestException e)
        {
            var reason = e.InnerException is SocketException s ? s.SocketErrorCode.ToString() : e.HttpRequestError.ToString();
            return ($"no connection: {reason}", false);
        }
    }
}
