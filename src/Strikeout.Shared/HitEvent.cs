namespace Strikeout.Shared;

/// <summary>
/// Immutable payload for the canonical <c>/hit</c> OSC message.
/// Field order and units are fixed by docs/10_canonical_decisions.md (10.1):
/// seq, t_capture_ms, u, v, x_wall_mm, y_wall_mm, cell, cluster_size, confidence.
/// No <c>playerId</c> field exists by design (anonymous, cooperative play; 10.3).
/// </summary>
/// <param name="Seq">Monotonically increasing hit sequence number (gap/dedup detection).</param>
/// <param name="TCaptureMs">Capture time as OS-uptime milliseconds (Windows GetTickCount64 equivalent). Not Unix epoch, not wall clock.</param>
/// <param name="U">Projected pixel X, 0-1919.</param>
/// <param name="V">Projected pixel Y, 0-1199.</param>
/// <param name="XWallMm">Wall-plane X in millimeters (logging / accuracy analysis).</param>
/// <param name="YWallMm">Wall-plane Y in millimeters (logging / accuracy analysis).</param>
/// <param name="Cell">Hit cell id: 0-8 (3x3), 0-24 (5x5), or -1 if outside the active grid.</param>
/// <param name="ClusterSize">Number of scan points composing the hit cluster.</param>
/// <param name="Confidence">Hit confidence in [0.0, 1.0]; acceptance threshold is 0.30.</param>
public readonly record struct HitEvent(
    int Seq,
    long TCaptureMs,
    int U,
    int V,
    int XWallMm,
    int YWallMm,
    int Cell,
    int ClusterSize,
    float Confidence);

/// <summary>
/// Immutable payload for the canonical <c>/heartbeat</c> OSC message (1 Hz).
/// Field order is fixed by docs/10_canonical_decisions.md (10.1): seq, t_ms, sensor_state.
/// </summary>
/// <param name="Seq">Monotonically increasing heartbeat sequence number.</param>
/// <param name="TMs">Heartbeat time as OS-uptime milliseconds (same clock as HitEvent.TCaptureMs).</param>
/// <param name="State">Current sensor connection state.</param>
public readonly record struct HeartbeatEvent(
    int Seq,
    long TMs,
    SensorState State);

/// <summary>
/// Sensor connection state reported via <see cref="HeartbeatEvent.State"/>.
/// Numeric values are part of the OSC wire contract and must not be reordered.
/// </summary>
public enum SensorState
{
    Disconnected = 0,
    Connecting = 1,
    Streaming = 2,
    Error = 3
}
