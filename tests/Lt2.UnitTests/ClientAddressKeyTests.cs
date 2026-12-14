using System.Net;
using Lt2.SharedKernel.Http;

namespace Lt2.UnitTests;

/// <summary>The key a per-address rate limit counts under (design 6.4): an IPv6 client's /64, an IPv4 address as it is.</summary>
public sealed class ClientAddressKeyTests
{
    [Theory]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:3::1", "2001:db8:1:3::/64")]
    [InlineData("192.0.2.10", "192.0.2.10")]
    [InlineData("::ffff:192.0.2.10", "192.0.2.10")]
    [InlineData("::1", "::/64")]
    public void An_IPv6_client_counts_by_its_64_prefix_and_an_IPv4_one_by_its_address(string address, string key) =>
        ClientAddressKey.Of(IPAddress.Parse(address)).ShouldBe(key);

    [Fact]
    public void Two_addresses_of_one_IPv6_subscriber_share_a_key_and_a_neighbouring_prefix_does_not() =>
        (ClientAddressKey.Of(IPAddress.Parse("2001:db8:1:2::1")) == ClientAddressKey.Of(IPAddress.Parse("2001:db8:1:2:ffff::9"))
            && ClientAddressKey.Of(IPAddress.Parse("2001:db8:1:2::1")) != ClientAddressKey.Of(IPAddress.Parse("2001:db8:1:3::1"))).ShouldBeTrue();

    [Fact]
    public void An_IPv4_mapped_address_counts_with_the_same_IPv4_address() =>
        ClientAddressKey.Of(IPAddress.Parse("::ffff:192.0.2.10")).ShouldBe(ClientAddressKey.Of(IPAddress.Parse("192.0.2.10")));

    [Fact]
    public void No_address_has_one_key() =>
        ClientAddressKey.Of(null).ShouldBe(IPAddress.None.ToString());
}
