using System.Net;
using System.Net.Sockets;
using Lt2.Jobs;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 6.3: <c>seimas-probe</c> asks the open data and an e-seimas document over IPv4 and IPv6 and says whether it let the server through or
/// answered with Cloudflare's challenge. A fake handler stands in for lrs.lt; nothing here calls the real sites.
/// </summary>
public sealed class SeimasProbeCommandTests
{
    [Fact]
    public async Task Each_site_is_asked_over_both_families_and_a_challenge_is_named()
    {
        var asked = new List<(AddressFamily, Uri)>();
        var output = new StringWriter();

        var code = await SeimasProbeCommand.RunAsync(
            family => new HttpMessageInvoker(new Answering(request =>
            {
                asked.Add((family, request.RequestUri!));
                var response = new HttpResponseMessage(
                    request.RequestUri!.Host == "apps.lrs.lt" ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
                if (response.StatusCode == HttpStatusCode.Forbidden)
                {
                    response.Headers.Add("cf-mitigated", "challenge");
                }

                return response;
            })),
            output,
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken);

        code.ShouldBe(1, "e-seimas challenged the server over IPv4");
        asked.Count.ShouldBe(4);
        asked.Select(a => a.Item1).Distinct().ShouldBe([AddressFamily.InterNetwork, AddressFamily.InterNetworkV6]);
        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        lines.Length.ShouldBe(4);
        lines[0].ShouldStartWith("apps.lrs.lt");
        lines[0].ShouldContain("IPv4  200 OK");
        lines[1].ShouldStartWith("e-seimas.lrs.lt");
        lines[1].ShouldContain("403 blocked: Cloudflare challenge");
    }

    [Fact]
    public async Task Every_site_letting_the_server_through_over_IPv4_exits_with_zero()
    {
        var code = await SeimasProbeCommand.RunAsync(
            family => new HttpMessageInvoker(new Answering(_ => family == AddressFamily.InterNetwork
                ? new HttpResponseMessage(HttpStatusCode.OK)
                : throw new HttpRequestException("unreachable", new SocketException((int)SocketError.NetworkUnreachable)))),
            new StringWriter(),
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken);

        code.ShouldBe(0);
    }

    [Fact]
    public void The_probe_asks_the_open_data_and_an_e_seimas_document()
    {
        SeimasProbeCommand.Hosts.Order().ShouldBe(["apps.lrs.lt", "e-seimas.lrs.lt"]);
    }

    private sealed class Answering(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}
