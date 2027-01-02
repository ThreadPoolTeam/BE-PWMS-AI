using System.Net;
using System.Net.Sockets;

namespace Authentication.Application;

internal static class ClientAddress
{
    /// <summary>One IPv6 customer owns a whole /64, so failures are counted per network instead of per address.</summary>
    public static string Group(string? ip)
    {
        if (!IPAddress.TryParse(ip, out var address)) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();
        var bytes = address.GetAddressBytes();
        bytes.AsSpan(8).Clear();
        return new IPAddress(bytes) + "/64";
    }
}
