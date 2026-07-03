using System.Text.Json.Serialization;
using Strikeout.SensorService.Model;

namespace Strikeout.SensorService.Recording;

// On-disk line schema for the ".lidarrec" NDJSON recording format described in
// docs/07_test_schedule_risks.md (7.1.5): one "header" line followed by one "frame" line per
// scan. Unlike the doc's illustrative fixed-step "ranges" array (which assumes every point
// can be reconstructed from a uniform angular step), each recorded point here carries its own
// angle explicitly, matching ScanPoint. This keeps the format exact for any IScanSource
// (simulated, replayed-from-replay, or a future variable-density sensor) at the cost of a
// slightly larger file, and round-trips ScanFrame losslessly.

/// <summary>First line of a recording: identifies the source and recording time.</summary>
internal sealed record RecordedHeader(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("sensor")] string Sensor,
    [property: JsonPropertyName("recorded_at")] DateTimeOffset RecordedAt)
{
    public RecordedHeader(string sensor, DateTimeOffset recordedAt) : this("header", sensor, recordedAt)
    {
    }
}

/// <summary>One recorded scan point: angle/distance/intensity, mirroring <see cref="ScanPoint"/>.</summary>
internal sealed record RecordedPoint(
    [property: JsonPropertyName("angle_deg")] double AngleDeg,
    [property: JsonPropertyName("distance_mm")] double DistanceMm,
    [property: JsonPropertyName("intensity")] byte Intensity)
{
    public static RecordedPoint FromScanPoint(ScanPoint point) => new(point.AngleDeg, point.DistanceMm, point.Intensity);

    public ScanPoint ToScanPoint() => new(AngleDeg, DistanceMm, Intensity);
}

/// <summary>One recorded scan: sequence number, OS-uptime capture time, and its points.</summary>
internal sealed record RecordedFrame(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("seq")] int Seq,
    [property: JsonPropertyName("t_ms")] long TMs,
    [property: JsonPropertyName("points")] List<RecordedPoint> Points)
{
    public static RecordedFrame FromScanFrame(int seq, ScanFrame frame) =>
        new("frame", seq, frame.TimestampMs, frame.Points.Select(RecordedPoint.FromScanPoint).ToList());

    public ScanFrame ToScanFrame() => new(TMs, Points.Select(p => p.ToScanPoint()).ToList());
}
