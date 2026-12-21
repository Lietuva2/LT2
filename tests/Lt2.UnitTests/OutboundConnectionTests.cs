using System.Net;
using System.Net.Sockets;
using Lt2.SharedKernel.Http;

namespace Lt2.UnitTests;

/// <summary>
/// Design 6.4: with <c>Outbound:IPv4Only</c> every outbound connection goes over IPv4, for a source that admits the server
/// by its IPv4 address alone (lrs.lt behind Cloudflare).
/// </summary>
public sealed class OutboundConnectionTests
{
    [Fact]
    public async Task An_IPv4_only_connection_reaches_the_host_over_IPv4()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accepted = listener.AcceptSocketAsync(TestContext.Current.CancellationToken);

        await using var stream = await OutboundAllowlist.ConnectAsync(
            new DnsEndPoint("localhost", port), AddressFamily.InterNetwork, TestContext.Current.CancellationToken);
        using var server = await accepted;

        ((IPEndPoint)server.RemoteEndPoint!).AddressFamily.ShouldBe(AddressFamily.InterNetwork);
    }

    [Fact]
    public async Task A_host_with_no_address_of_the_family_fails_as_an_unknown_host()
    {
        var failure = await Should.ThrowAsync<SocketException>(async () => await OutboundAllowlist.ConnectAsync(
            new DnsEndPoint("127.0.0.1", 443), AddressFamily.InterNetworkV6, TestContext.Current.CancellationToken));

        failure.SocketErrorCode.ShouldBe(SocketError.HostNotFound);
    }

    [Fact]
    public void The_primary_handler_picks_the_family_only_when_one_is_named()
    {
        using var any = OutboundAllowlist.PrimaryHandler(AddressFamily.Unspecified);
        using var ipv4 = OutboundAllowlist.PrimaryHandler(AddressFamily.InterNetwork);

        any.ConnectCallback.ShouldBeNull();
        ipv4.ConnectCallback.ShouldNotBeNull();
        any.AllowAutoRedirect.ShouldBeFalse();
        ipv4.AllowAutoRedirect.ShouldBeFalse();
    }
}
