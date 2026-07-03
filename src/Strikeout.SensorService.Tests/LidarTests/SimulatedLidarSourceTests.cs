using Strikeout.SensorService.Lidar;
using Strikeout.Shared;
using Xunit;

namespace Strikeout.SensorService.Tests.LidarTests;

public class SimulatedLidarSourceTests
{
    [Fact]
    public void GenerateFrames_IdlePlusOneScenario_ReturnsExpectedFrameCount()
    {
        var scenario = new PitchScenario("center", StartXMm: 1000, StartYMm: 0, SpeedMmPerSec: 0, DirectionDeg: 0, DurationMs: 100);
        var source = new SimulatedLidarSource(
            new[] { scenario },
            idleFramesBeforeFirstPitch: 2,
            idleFramesBetweenPitches: 3);

        var frames = source.GenerateFrames();

        // 2 idle + ceil(100/25)=4 crossing + 3 idle = 9
        Assert.Equal(9, frames.Count);
    }

    [Fact]
    public void GenerateFrames_NoScenarios_AllPointsAtBackgroundDistance()
    {
        var source = new SimulatedLidarSource(
            Array.Empty<PitchScenario>(),
            idleFramesBeforeFirstPitch: 3,
            idleFramesBetweenPitches: 0,
            backgroundDistanceMm: 2000);

        var frames = source.GenerateFrames();

        Assert.Equal(3, frames.Count);
        Assert.All(frames, frame => Assert.All(frame.Points, p => Assert.Equal(2000, p.DistanceMm)));
    }

    [Fact]
    public void GenerateFrames_BallDirectlyOnBoresight_ReturnsNearSurfaceDistanceAtAngleZero()
    {
        // Ball centered 1000mm out along the angle=0 beam, radius 25mm (50mm diameter):
        // the ray passes straight through the center, so the near-surface return is
        // exactly 1000 - 25 = 975mm.
        var scenario = new PitchScenario("boresight", StartXMm: 1000, StartYMm: 0, SpeedMmPerSec: 0, DirectionDeg: 0, DurationMs: 25);
        var source = new SimulatedLidarSource(
            new[] { scenario },
            angleMinDeg: -10,
            angleMaxDeg: 10,
            angleStepDeg: 1,
            backgroundDistanceMm: 2000,
            idleFramesBeforeFirstPitch: 0,
            idleFramesBetweenPitches: 0);

        var frames = source.GenerateFrames();

        Assert.Single(frames);
        var frame = frames[0];
        var atZero = frame.Points.Single(p => p.AngleDeg == 0);
        var farFromBall = frame.Points.Single(p => p.AngleDeg == 10);

        Assert.Equal(975.0, atZero.DistanceMm, precision: 6);
        Assert.Equal(2000.0, farFromBall.DistanceMm, precision: 6);
        Assert.True(atZero.Intensity > farFromBall.Intensity);
    }

    [Fact]
    public void GenerateFrames_BallCrossingTrajectory_MinimumDistanceAngleIncreasesMonotonically()
    {
        // Ball travels straight "up" (direction 90deg) at fixed X=1500mm, from Y=-300mm to
        // Y=+400mm over 8 frames: atan2(Y, 1500) is strictly increasing in Y, so the angle of
        // the ball-return (minimum-distance) point should strictly increase frame over frame.
        var scenario = new PitchScenario("vertical-cross", StartXMm: 1500, StartYMm: -300, SpeedMmPerSec: 4000, DirectionDeg: 90, DurationMs: 200);
        var source = new SimulatedLidarSource(
            new[] { scenario },
            backgroundDistanceMm: 2000,
            idleFramesBeforeFirstPitch: 0,
            idleFramesBetweenPitches: 0);

        var frames = source.GenerateFrames();

        Assert.Equal(8, frames.Count);

        var minDistanceAngles = frames
            .Select(frame => frame.Points.OrderBy(p => p.DistanceMm).First().AngleDeg)
            .ToList();

        for (var i = 1; i < minDistanceAngles.Count; i++)
        {
            Assert.True(
                minDistanceAngles[i] > minDistanceAngles[i - 1],
                $"Expected strictly increasing ball angle, got {string.Join(", ", minDistanceAngles)}");
        }
    }

    [Fact]
    public async Task StartAsync_RaisesConnectingThenStreamingThenDisconnected()
    {
        var source = new SimulatedLidarSource(
            Array.Empty<PitchScenario>(),
            idleFramesBeforeFirstPitch: 1,
            idleFramesBetweenPitches: 0);

        var states = new List<SensorState>();
        source.OnStateChanged += states.Add;

        var scanCount = 0;
        source.OnScan += _ => scanCount++;

        await source.StartAsync(CancellationToken.None);

        Assert.Equal(new[] { SensorState.Connecting, SensorState.Streaming, SensorState.Disconnected }, states);
        Assert.Equal(1, scanCount);
    }
}
