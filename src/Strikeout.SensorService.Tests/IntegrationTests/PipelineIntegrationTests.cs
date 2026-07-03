using Strikeout.SensorService.Lidar;
using Strikeout.SensorService.Pipeline;
using Strikeout.Shared;
using Strikeout.Shared.Config;
using Xunit;

namespace Strikeout.SensorService.Tests.IntegrationTests;

/// <summary>
/// End-to-end pipeline tests: <see cref="SimulatedLidarSource"/> scan frames are fed directly
/// into <see cref="PipelineRunner"/> (background learning, detection, wall/pixel projection,
/// grid-cell mapping, per-cell debounce) and asserted against the resulting
/// <see cref="HitEvent"/> stream, with no real network socket involved
/// (docs/10_canonical_decisions.md, 10.1/10.4).
/// </summary>
public class PipelineIntegrationTests
{
    // Canonical defaults throughout: identity homography, full 1920x1200 active rect, 3x3 grid
    // with an 80px margin (docs/10_canonical_decisions.md, 10.2), confidence_min=0.30 and
    // cellCooldownMs=150 (10.4).
    private static SensorDetectionConfig DefaultDetectionConfig() => new();

    private static CalibrationConfig DefaultCalibrationConfig() => new();

    /// <summary>
    /// Background learning requires <c>BackgroundModel.DefaultRequiredLearnScans</c> (100) scans
    /// before detection begins (docs/03_sensor_design.md, 3.9.2 bg_learn_scans); 120 idle frames
    /// comfortably clears that before any scenario starts.
    /// </summary>
    private const int IdleFramesBeforeFirstPitch = 120;

    [Fact]
    public void SinglePitchScenario_ProducesOneHitEventInExpectedCenterCell()
    {
        // Ball crosses the scan plane at (x=960mm, y=600mm) -- the geometric center of the
        // identity-homography 1920x1200 active rect -- which falls in the middle (index 4) cell
        // of the default 3x3 grid (columns/rows split at ~666.7/1253.3 and ~426.7/773.3 after
        // the 80px margin).
        var scenario = new PitchScenario(
            Name: "center",
            StartXMm: 960,
            StartYMm: 600,
            SpeedMmPerSec: 0,
            DirectionDeg: 0,
            DurationMs: 100);

        var source = new SimulatedLidarSource(
            new[] { scenario },
            idleFramesBeforeFirstPitch: IdleFramesBeforeFirstPitch,
            idleFramesBetweenPitches: 4);

        var detectionConfig = DefaultDetectionConfig();
        var pipeline = new PipelineRunner(detectionConfig, DefaultCalibrationConfig());
        var hits = new List<HitEvent>();
        pipeline.OnHitEvent += hits.Add;

        foreach (var frame in source.GenerateFrames())
        {
            pipeline.ProcessScan(frame);
        }

        var hit = Assert.Single(hits);
        Assert.Equal(4, hit.Cell);
        Assert.InRange(hit.U, 800, 1120);
        Assert.InRange(hit.V, 450, 750);
        Assert.True(hit.Confidence >= (float)detectionConfig.ConfidenceMin, $"confidence {hit.Confidence} should clear the {detectionConfig.ConfidenceMin} acceptance threshold");
        Assert.True(hit.ClusterSize >= detectionConfig.MinPointsNear);
    }

    [Fact]
    public void RepeatedCrossingsWithinDebounceWindow_OnlyFirstHitIsEmitted()
    {
        // Two identical crossings back-to-back on the same spot, separated only by a single
        // idle frame (~25ms), all well inside the canonical 150ms cell debounce window
        // (docs/10_canonical_decisions.md, 10.4) -- only the very first accepted detection
        // across the whole sequence should survive as a HitEvent.
        var scenario = new PitchScenario(
            Name: "repeat",
            StartXMm: 960,
            StartYMm: 600,
            SpeedMmPerSec: 0,
            DirectionDeg: 0,
            DurationMs: 50);

        var source = new SimulatedLidarSource(
            new[] { scenario, scenario },
            idleFramesBeforeFirstPitch: IdleFramesBeforeFirstPitch,
            idleFramesBetweenPitches: 1);

        var pipeline = new PipelineRunner(DefaultDetectionConfig(), DefaultCalibrationConfig());
        var hits = new List<HitEvent>();
        pipeline.OnHitEvent += hits.Add;

        foreach (var frame in source.GenerateFrames())
        {
            pipeline.ProcessScan(frame);
        }

        Assert.Single(hits);
    }

    [Fact]
    public void NoPitchScenario_ProducesNoHitEvents()
    {
        var source = new SimulatedLidarSource(
            Array.Empty<PitchScenario>(),
            idleFramesBeforeFirstPitch: IdleFramesBeforeFirstPitch);

        var pipeline = new PipelineRunner(DefaultDetectionConfig(), DefaultCalibrationConfig());
        var hits = new List<HitEvent>();
        pipeline.OnHitEvent += hits.Add;

        foreach (var frame in source.GenerateFrames())
        {
            pipeline.ProcessScan(frame);
        }

        Assert.Empty(hits);
    }

    [Fact]
    public void SequenceNumbers_AreMonotonicallyIncreasingAcrossHits()
    {
        // Two pitches far enough apart (in position and in time) that both clear the cell
        // debounce window independently, so both are expected to surface as separate hits with
        // strictly increasing seq numbers (docs/10_canonical_decisions.md, 10.1: "seq" used by
        // the receiver for gap/dedup detection).
        var first = new PitchScenario(Name: "first", StartXMm: 300, StartYMm: 300, SpeedMmPerSec: 0, DirectionDeg: 0, DurationMs: 50);
        var second = new PitchScenario(Name: "second", StartXMm: 1600, StartYMm: 1000, SpeedMmPerSec: 0, DirectionDeg: 0, DurationMs: 50);

        var source = new SimulatedLidarSource(
            new[] { first, second },
            idleFramesBeforeFirstPitch: IdleFramesBeforeFirstPitch,
            idleFramesBetweenPitches: 20); // 500ms gap, clears the 150ms debounce window

        var pipeline = new PipelineRunner(DefaultDetectionConfig(), DefaultCalibrationConfig());
        var hits = new List<HitEvent>();
        pipeline.OnHitEvent += hits.Add;

        foreach (var frame in source.GenerateFrames())
        {
            pipeline.ProcessScan(frame);
        }

        Assert.Equal(2, hits.Count);
        Assert.Equal(1, hits[0].Seq);
        Assert.Equal(2, hits[1].Seq);
    }
}
