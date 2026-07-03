namespace Strikeout.Shared.Config;

/// <summary>
/// Canonical detection parameters (docs/10_canonical_decisions.md, 10.4).
/// </summary>
public sealed class SensorDetectionConfig
{
    /// <summary>Scan-plane standoff in front of the wall, in millimeters (canonical ~50mm, range 50-80mm).</summary>
    public double ScanOffsetMm { get; init; } = 50.0;

    /// <summary>Minimum cluster point count for near range (r &lt;= RangeSplitMm).</summary>
    public int MinPointsNear { get; init; } = 2;

    /// <summary>Minimum cluster point count for far range (r &gt; RangeSplitMm).</summary>
    public int MinPointsFar { get; init; } = 1;

    /// <summary>Range threshold in millimeters separating near/far minimum-point rules.</summary>
    public double RangeSplitMm { get; init; } = 4000.0;

    /// <summary>Minimum accepted hit confidence, in [0.0, 1.0].</summary>
    public double ConfidenceMin { get; init; } = 0.30;

    /// <summary>Per-cell hit debounce window in milliseconds.</summary>
    public int CellDebounceMs { get; init; } = 150;

    /// <summary>Heartbeat emission interval in milliseconds (1 Hz canonical).</summary>
    public int HeartbeatIntervalMs { get; init; } = 1000;

    /// <summary>Time since last successful scan after which the sensor is considered lost.</summary>
    public int HeartbeatLostMs { get; init; } = 1500;

    /// <summary>When true, use a simulated scan source instead of the real LiDAR (dev/no-hardware mode).</summary>
    public bool UseSimulatedSource { get; init; }
}
