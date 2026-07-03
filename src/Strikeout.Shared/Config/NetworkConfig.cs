namespace Strikeout.Shared.Config;

/// <summary>
/// A single UDP/TCP endpoint (host + port).
/// </summary>
public sealed class NetworkEndpoint
{
    public string Host { get; init; } = "127.0.0.1";
    public int Port { get; init; }
}

/// <summary>
/// Network topology for the two-process architecture, mirroring the authoritative
/// <c>network.json</c> (docs/10_canonical_decisions.md, 10.1):
/// SensorService -> Unity on 127.0.0.1:9100/UDP (/hit, /heartbeat),
/// Unity -> SensorService on 127.0.0.1:9101/UDP (/calib/*, /mode, /ping),
/// SensorService &lt;-&gt; LiDAR on TCP/10940 (SCIP2.0; IP is a site-survey placeholder).
/// </summary>
public sealed class NetworkConfig
{
    public NetworkEndpoint SensorToUnity { get; init; } = new() { Host = "127.0.0.1", Port = 9100 };

    public NetworkEndpoint UnityToSensor { get; init; } = new() { Host = "127.0.0.1", Port = 9101 };

    public NetworkEndpoint Lidar { get; init; } = new() { Host = "192.168.0.10", Port = 10940 };
}
