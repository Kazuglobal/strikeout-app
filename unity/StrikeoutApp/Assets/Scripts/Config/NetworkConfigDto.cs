// Unity側の独立実装。SensorService側 Strikeout.Shared.Config.NetworkConfig/NetworkEndpoint と同一の
// JSON構造（フィールド名を一致）: network.json (docs/06_operations_nonfunctional.md 所有,
// docs/10_canonical_decisions.md 10.1 が値を確定): SensorToUnity=127.0.0.1:9100 (/hit,/heartbeat),
// UnityToSensor=127.0.0.1:9101 (/calib/*,/mode,/ping), Lidar=192.168.0.10:10940(TCP, SCIP2.0).
using System;

namespace Strikeout.Config
{
    /// <summary>A single UDP/TCP endpoint (host + port). Public fields for JsonUtility/ConfigLoaderDto compatibility.</summary>
    [Serializable]
    public sealed class NetworkEndpointDto
    {
        public string Host = "127.0.0.1";
        public int Port;
    }

    /// <summary>
    /// Network topology for the two-process architecture, mirroring the authoritative
    /// <c>network.json</c> and Strikeout.Shared.Config.NetworkConfig field-for-field.
    /// </summary>
    [Serializable]
    public sealed class NetworkConfigDto
    {
        public NetworkEndpointDto SensorToUnity = new NetworkEndpointDto { Host = "127.0.0.1", Port = 9100 };
        public NetworkEndpointDto UnityToSensor = new NetworkEndpointDto { Host = "127.0.0.1", Port = 9101 };
        public NetworkEndpointDto Lidar = new NetworkEndpointDto { Host = "192.168.0.10", Port = 10940 };
    }
}
