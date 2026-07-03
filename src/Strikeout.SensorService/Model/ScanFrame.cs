namespace Strikeout.SensorService.Model;

/// <summary>
/// One complete LiDAR scan: all points captured, tagged with the capture time.
/// </summary>
/// <param name="TimestampMs">Capture time as OS-uptime milliseconds (Environment.TickCount64), the
/// same clock shared with Unity per docs/10_canonical_decisions.md (10.1).</param>
/// <param name="Points">Raw points returned by this scan.</param>
public readonly record struct ScanFrame(long TimestampMs, IReadOnlyList<ScanPoint> Points);
