using Strikeout.SensorService.Lidar;
using Strikeout.SensorService.Model;
using Strikeout.SensorService.Recording;
using Xunit;

namespace Strikeout.SensorService.Tests.RecordingTests;

public class ScanRecorderReplayTests
{
    [Fact]
    public void RecordThenReplay_RoundTrips_AllFramesExactly()
    {
        var originalFrames = BuildSampleFrames();
        var path = TempPath();

        try
        {
            using (var recorder = new ScanRecorder(path, sensorName: "unit-test"))
            {
                foreach (var frame in originalFrames)
                {
                    recorder.Append(frame);
                }
            }

            var replay = new ScanReplaySource(path);
            var replayedFrames = replay.ReadAllFrames().ToList();

            Assert.Equal(originalFrames.Count, replayedFrames.Count);
            for (var i = 0; i < originalFrames.Count; i++)
            {
                Assert.Equal(originalFrames[i].TimestampMs, replayedFrames[i].TimestampMs);
                Assert.Equal(originalFrames[i].Points, replayedFrames[i].Points);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReadAllFrames_SkipsHeaderLine()
    {
        var path = TempPath();

        try
        {
            using (var recorder = new ScanRecorder(path))
            {
                recorder.Append(new ScanFrame(1000, new[] { new ScanPoint(0, 1500, 10) }));
            }

            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length); // one header line + one frame line
            Assert.Contains("\"type\":\"header\"", lines[0].Replace(" ", string.Empty));

            var replayed = new ScanReplaySource(path).ReadAllFrames().ToList();
            Assert.Single(replayed);
            Assert.Equal(1000, replayed[0].TimestampMs);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AttachTo_RecordsEveryScanEmittedByASource()
    {
        var source = new SimulatedLidarSource(
            Array.Empty<PitchScenario>(),
            angleMinDeg: -1,
            angleMaxDeg: 1,
            angleStepDeg: 1,
            idleFramesBeforeFirstPitch: 3,
            idleFramesBetweenPitches: 0);

        var path = TempPath();

        try
        {
            using (var recorder = new ScanRecorder(path))
            using (recorder.AttachTo(source))
            {
                await source.StartAsync(CancellationToken.None);
            }

            var replayed = new ScanReplaySource(path).ReadAllFrames().ToList();
            Assert.Equal(3, replayed.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task StartAsync_BatchMode_EmitsAllFramesAndRestampsToCurrentTime()
    {
        var originalFrames = BuildSampleFrames();
        var path = TempPath();

        try
        {
            using (var recorder = new ScanRecorder(path))
            {
                foreach (var frame in originalFrames)
                {
                    recorder.Append(frame);
                }
            }

            var replay = new ScanReplaySource(path, ReplayMode.Batch);
            var emitted = new List<ScanFrame>();
            replay.OnScan += emitted.Add;

            var before = Environment.TickCount64;
            await replay.StartAsync(CancellationToken.None);
            var after = Environment.TickCount64;

            Assert.Equal(originalFrames.Count, emitted.Count);
            Assert.All(emitted, f => Assert.InRange(f.TimestampMs, before, after));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static List<ScanFrame> BuildSampleFrames()
    {
        var source = new SimulatedLidarSource(
            new[] { new PitchScenario("sample", StartXMm: 1000, StartYMm: 0, SpeedMmPerSec: 8000, DirectionDeg: 0, DurationMs: 50) },
            angleMinDeg: -5,
            angleMaxDeg: 5,
            angleStepDeg: 1,
            idleFramesBeforeFirstPitch: 2,
            idleFramesBetweenPitches: 2);

        return source.GenerateFrames().ToList();
    }

    private static string TempPath() => Path.Combine(Path.GetTempPath(), $"strikeout-scanrec-{Guid.NewGuid():N}.lidarrec");
}
