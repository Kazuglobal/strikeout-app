using System.Net;
using Strikeout.Shared.Config;

namespace Strikeout.SensorService.Networking;

/// <summary>
/// Resolves a <see cref="NetworkEndpoint"/> config entry (host string + port) into a concrete
/// <see cref="IPEndPoint"/> usable for UDP send/bind, per the loopback topology fixed by
/// docs/10_canonical_decisions.md (10.1) and <c>network.json</c>.
/// </summary>
internal static class OscEndpointResolver
{
    public static IPEndPoint Resolve(NetworkEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        var address = IPAddress.TryParse(endpoint.Host, out var parsed)
            ? parsed
            : ResolveHostName(endpoint.Host);

        return new IPEndPoint(address, endpoint.Port);
    }

    private static IPAddress ResolveHostName(string host)
    {
        var addresses = Dns.GetHostAddresses(host);
        return addresses.Length > 0
            ? addresses[0]
            : throw new InvalidOperationException($"Could not resolve host '{host}' to an IP address.");
    }
}
