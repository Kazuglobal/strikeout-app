// /hit・/heartbeatスキーマは docs/10_canonical_decisions.md (10.1) の契約と一致させること。
// Unity側の独立実装（Strikeout.Shared は別ランタイムのため参照不可）。
//
// `/heartbeat` OSC引数（1Hz固定）: 1 seq:int32(i) 2 t_ms:int64(h) 3 sensor_state:int32(i)
// state: 0=Disconnected,1=Connecting,2=Streaming,3=Error。
using System;

namespace Strikeout.Networking
{
    /// <summary>
    /// Sensor connection state reported via <see cref="HeartbeatEventDto.State"/>. Numeric values are
    /// part of the OSC wire contract (docs/10_canonical_decisions.md 10.1) and must not be reordered;
    /// mirrors Strikeout.Shared.SensorState field-for-field.
    /// </summary>
    public enum SensorState
    {
        Disconnected = 0,
        Connecting = 1,
        Streaming = 2,
        Error = 3
    }

    /// <summary>
    /// Decoded payload of the canonical <c>/heartbeat</c> OSC message (1 Hz). Mirrors
    /// Strikeout.Shared.HeartbeatEvent field-for-field (Seq, TMs, State). Public fields (not
    /// properties) for UnityEngine.JsonUtility compatibility.
    /// </summary>
    [Serializable]
    public sealed class HeartbeatEventDto
    {
        /// <summary>Monotonically increasing heartbeat sequence number.</summary>
        public int Seq;

        /// <summary>Heartbeat time as OS-uptime milliseconds (same clock as HitEventDto.TCaptureMs).</summary>
        public long TMs;

        /// <summary>Current sensor connection state.</summary>
        public SensorState State;
    }
}
