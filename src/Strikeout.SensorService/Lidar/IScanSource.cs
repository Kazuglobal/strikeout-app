using Strikeout.SensorService.Model;
using Strikeout.Shared;

namespace Strikeout.SensorService.Lidar;

/// <summary>
/// Abstraction over anything that can produce a live stream of <see cref="ScanFrame"/>s: the
/// real SCIP2.0 TCP client (<see cref="Scip2LidarSource"/>), the deterministic simulator
/// (<see cref="SimulatedLidarSource"/>), or a recorded-log replay
/// (<c>Strikeout.SensorService.Recording.ScanReplaySource</c>; docs/07_test_schedule_risks.md, 7.1.5).
/// The detection pipeline depends only on this interface so sources are freely swappable,
/// including at runtime via <c>SensorDetectionConfig.UseSimulatedSource</c>.
/// </summary>
public interface IScanSource : IAsyncDisposable
{
    /// <summary>Raised once per completed scan, in scan order.</summary>
    event Action<ScanFrame>? OnScan;

    /// <summary>Raised whenever the source's connection/streaming state changes.</summary>
    event Action<SensorState>? OnStateChanged;

    /// <summary>
    /// Starts producing scans. The returned task completes when the source stops
    /// (cooperative cancellation via <paramref name="ct"/>, end of a finite replay, or an
    /// unrecoverable error) rather than merely when streaming begins.
    /// </summary>
    Task StartAsync(CancellationToken ct);
}
