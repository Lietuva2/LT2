using System.Net;
using System.Net.Sockets;

namespace Lt2.SharedKernel.Http;

/// <summary>
/// The key a per-address rate limit counts under (design 6.4, "per address"). One IPv6 subscriber holds a whole /64, so an IPv6
/// client is keyed by its /64 prefix; an IPv4-mapped IPv6 address (<c>::ffff:a.b.c.d</c>) is the IPv4 address it carries.
/// </summary>
public static class ClientAddressKey
{
    public static string Of(IPAddress? address)
    {
        if (address is null)
        {
            return IPAddress.None.ToString();
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes).ToString() + "/64";
    }
}
