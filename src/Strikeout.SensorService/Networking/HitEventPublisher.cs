using System.Net;
using System.Net.Sockets;
using Strikeout.Shared;
using Strikeout.Shared.Config;
using Strikeout.Shared.Osc;

namespace Strikeout.SensorService.Networking;

/// <summary>
/// Sends <see cref="HitEvent"/>s as encoded <c>/hit</c> OSC/UDP packets to Unity, per the
/// contract fixed by docs/10_canonical_decisions.md (10.1): SensorService -&gt; Unity on
/// <c>network.json</c>'s <c>SensorToUnity</c> endpoint (default 127.0.0.1:9100).
/// </summary>
public sealed class HitEventPublisher : IDisposable
{
    private readonly UdpClient _client = new();
    private readonly IPEndPoint _destination;

    public HitEventPublisher(NetworkEndpoint destination)
    {
        _destination = OscEndpointResolver.Resolve(destination);
    }

    /// <summary>
    /// Encodes and sends one <c>/hit</c> OSC message. Fire-and-forget: UDP delivery is not
    /// guaranteed, matching the "unordered, receiver reorders by seq" contract (10.1). A
    /// transient socket failure is logged rather than propagated, so one bad send never takes
    /// down the detection pipeline that produced it.
    /// </summary>
    public void Send(HitEvent hit)
    {
        var bytes = OscEncoder.Encode(hit.ToOscMessage());
        try
        {
            _client.Send(bytes, bytes.Length, _destination);
        }
        catch (SocketException ex)
        {
            Console.Error.WriteLine($"[HitEventPublisher] Failed to send /hit seq={hit.Seq}: {ex.Message}");
        }
    }

    public void Dispose() => _client.Dispose();
}
