using Strikeout.SensorService.Debounce;
using Strikeout.SensorService.Detection;
using Strikeout.SensorService.Model;
using Strikeout.SensorService.Transform;
using Strikeout.Shared;
using Strikeout.Shared.Config;

namespace Strikeout.SensorService.Pipeline;

/// <summary>
/// Wires the full per-scan hit pipeline end to end: background learning
/// (<see cref="BackgroundModel"/>) while it has not yet converged, then per-scan detection
/// (<see cref="Detection.HitDetector"/>), wall/pixel projection
/// (<see cref="Transform.CoordinateTransform"/>), grid-cell assignment
/// (<see cref="TargetGridMapper"/>) and per-cell debounce (<see cref="CellDebouncer"/>) into a
/// single <see cref="Strikeout.Shared.HitEvent"/> stream.
///
/// Deliberately transport-agnostic (raises <see cref="OnHitEvent"/> rather than sending OSC
/// itself), so <c>Program.cs</c> stays a thin entry point and this class can be driven directly
/// from a <see cref="Lidar.SimulatedLidarSource"/> in tests without any socket
/// (docs/10_canonical_decisions.md; docs/04_software_architecture.md).
/// </summary>
public sealed class PipelineRunner
{
    private readonly BackgroundModel _backgroundModel;
    private readonly HitDetector _hitDetector;
    private readonly CoordinateTransform _coordinateTransform;
    private readonly TargetGridMapper _gridMapper;
    private readonly CellDebouncer _debouncer;
    private readonly bool _use5x5Grid;
    private int _seq;

    /// <summary>Raised for every hit that survives detection, confidence, grid mapping and debounce.</summary>
    public event Action<HitEvent>? OnHitEvent;

    /// <param name="detectionConfig">Canonical detection parameters (docs/10_canonical_decisions.md, 10.4).</param>
    /// <param name="calibrationConfig">Homography and grid geometry (docs/10_canonical_decisions.md, 10.2).</param>
    /// <param name="use5x5Grid">Selects the 5x5 target grid instead of the default 3x3 (docs/05_game_design.md mode selection).</param>
    /// <param name="backgroundModel">Optional pre-built background model, e.g. for tests that need a short learning period; defaults to a fresh model using canonical learning parameters.</param>
    public PipelineRunner(
        SensorDetectionConfig detectionConfig,
        CalibrationConfig calibrationConfig,
        bool use5x5Grid = false,
        BackgroundModel? backgroundModel = null)
    {
        ArgumentNullException.ThrowIfNull(detectionConfig);
        ArgumentNullException.ThrowIfNull(calibrationConfig);

        _backgroundModel = backgroundModel ?? new BackgroundModel();
        _hitDetector = new HitDetector(detectionConfig, _backgroundModel);
        _coordinateTransform = new CoordinateTransform(calibrationConfig);
        _gridMapper = new TargetGridMapper(calibrationConfig);
        _debouncer = new CellDebouncer(detectionConfig);
        _use5x5Grid = use5x5Grid;
    }

    /// <summary>
    /// Feeds one scan through the pipeline. While the background model has not yet learned
    /// enough scans, this only accumulates learning samples and never runs detection
    /// (docs/03_sensor_design.md, 3.8.3/3.9.2: background learning happens before live play,
    /// e.g. during an idle/attract period, and is not re-driven during scoring scans).
    /// </summary>
    public void ProcessScan(ScanFrame frame)
    {
        if (!_backgroundModel.IsLearned)
        {
            _backgroundModel.Learn(frame);
            return;
        }

        foreach (var detection in _hitDetector.Process(frame))
        {
            EmitIfAccepted(detection);
        }
    }

    private void EmitIfAccepted(Model.Detection detection)
    {
        var (xWallMm, yWallMm, u, v) = ProjectToWallAndPixel(detection);
        var cell = _gridMapper.MapToCell(u, v, _use5x5Grid);

        if (!_debouncer.ShouldAccept(cell, detection.TimestampMs))
        {
            return;
        }

        var hitEvent = new HitEvent(
            Seq: ++_seq,
            TCaptureMs: detection.TimestampMs,
            U: ClampPixel(u, max: 1919),
            V: ClampPixel(v, max: 1199),
            XWallMm: (int)Math.Round(xWallMm),
            YWallMm: (int)Math.Round(yWallMm),
            Cell: cell,
            ClusterSize: detection.ClusterSize,
            Confidence: detection.Confidence);

        OnHitEvent?.Invoke(hitEvent);
    }

    /// <summary>
    /// Re-derives the sensor-local polar reading behind a <see cref="Model.Detection"/> --
    /// whose Wall*Mm fields are, per <see cref="HitDetector"/>'s own contract, the sensor-local
    /// Cartesian centroid rather than the calibrated wall-plane/pixel projection -- and runs it
    /// through <see cref="CoordinateTransform"/>, whose public API is expressed in terms of a
    /// <see cref="Cluster"/>. The angle/distance round-trip (Cartesian -&gt; polar -&gt; Cartesian) is
    /// exact, so this is equivalent to transforming the original cluster directly.
    /// </summary>
    private (double xWallMm, double yWallMm, double u, double v) ProjectToWallAndPixel(Model.Detection detection)
    {
        var distanceMm = Math.Sqrt((detection.WallXMm * detection.WallXMm) + (detection.WallYMm * detection.WallYMm));
        var angleDeg = Math.Atan2(detection.WallYMm, detection.WallXMm) * 180.0 / Math.PI;

        var pseudoCluster = new Cluster(
            Points: Array.Empty<ScanPoint>(),
            CentroidAngleDeg: angleDeg,
            CentroidDistanceMm: distanceMm,
            AngularSpanDeg: 0.0,
            PointCount: detection.ClusterSize);

        return _coordinateTransform.Transform(pseudoCluster);
    }

    private static int ClampPixel(double value, int max) => Math.Clamp((int)Math.Round(value), 0, max);
}
