// /hit・/heartbeatスキーマは docs/10_canonical_decisions.md (10.1) の契約と一致させること。
// Unity側の独立実装（Strikeout.Shared は別ランタイムのため参照不可）。
//
// `/hit` OSC引数（順序・型・単位固定）:
//   1 seq:int32(i) 2 t_capture_ms:int64(h) 3 u:int32(i,0-1919) 4 v:int32(i,0-1199)
//   5 x_wall_mm:int32(i) 6 y_wall_mm:int32(i) 7 cell:int32(i,0-8/0-24/-1)
//   8 cluster_size:int32(i) 9 confidence:float32(f,0.0-1.0)
// playerId は持たない（匿名・協力前提、10.3）。
using System;

namespace Strikeout.Networking
{
    /// <summary>
    /// Decoded payload of the canonical <c>/hit</c> OSC message. Field order/units mirror
    /// Strikeout.Shared.HitEvent on the SensorService side field-for-field (Seq, TCaptureMs, U, V,
    /// XWallMm, YWallMm, Cell, ClusterSize, Confidence). Public fields (not properties) so this is
    /// also directly compatible with UnityEngine.JsonUtility if ever needed.
    /// </summary>
    [Serializable]
    public sealed class HitEventDto
    {
        /// <summary>Monotonically increasing hit sequence number (gap/dedup detection).</summary>
        public int Seq;

        /// <summary>Capture time as OS-uptime milliseconds (Windows GetTickCount64 equivalent).
        /// Not Unix epoch, not wall clock, not Time.realtimeSinceStartup (10.1).</summary>
        public long TCaptureMs;

        /// <summary>Projected pixel X, 0-1919.</summary>
        public int U;

        /// <summary>Projected pixel Y, 0-1199.</summary>
        public int V;

        /// <summary>Wall-plane X in millimeters (logging / accuracy analysis).</summary>
        public int XWallMm;

        /// <summary>Wall-plane Y in millimeters (logging / accuracy analysis).</summary>
        public int YWallMm;

        /// <summary>Hit cell id: 0-8 (3x3), 0-24 (5x5), or -1 if outside the active grid.</summary>
        public int Cell;

        /// <summary>Number of scan points composing the hit cluster.</summary>
        public int ClusterSize;

        /// <summary>Hit confidence in [0.0, 1.0]; acceptance threshold is 0.30 (10.4).</summary>
        public float Confidence;
    }
}
