using Strikeout.SensorService.Detection;
using Strikeout.SensorService.Model;
using Strikeout.Shared.Config;
using Xunit;

namespace Strikeout.SensorService.Tests.DetectionTests;

public class HitDetectorTests
{
    private static readonly SensorDetectionConfig DefaultConfig = new();

    // 11 points symmetric around angle 0 (so the cluster centroid angle is exactly 0), all at the
    // same distance, spanning near enough steps to comfortably clear both MinPointsNear and
    // MinClusterWidthMm at r=1000mm.
    private static ScanPoint[] SymmetricNearCluster(double distanceMm, byte intensity)
    {
        var points = new ScanPoint[11];
        for (var i = 0; i < points.Length; i++)
        {
            var angleDeg = (i - 5) * Clustering.AngleStepDeg; // -1.25 .. 1.25 in steps of 0.25
            points[i] = new ScanPoint(angleDeg, distanceMm, intensity);
        }

        return points;
    }

    [Fact]
    public void Process_BeforeBackgroundLearned_ReturnsEmpty()
    {
        var backgroundModel = new BackgroundModel(requiredLearnScans: 5);
        var detector = new HitDetector(DefaultConfig, backgroundModel);

        var frame = new ScanFrame(0, SymmetricNearCluster(1000, 200));

        var detections = detector.Process(frame);

        Assert.Empty(detections);
    }

    [Fact]
    public void Process_StrongNearClusterAfterLearning_ProducesOneDetection()
    {
        var backgroundModel = new BackgroundModel(requiredLearnScans: 1);
        backgroundModel.Learn(new ScanFrame(0, SymmetricNearCluster(1200, 0)));
        var detector = new HitDetector(DefaultConfig, backgroundModel);

        var frame = new ScanFrame(500, SymmetricNearCluster(1000, 200));

        var detections = detector.Process(frame);

        var detection = Assert.Single(detections);
        Assert.Equal(11, detection.ClusterSize);
        Assert.Equal(500, detection.TimestampMs);
        Assert.InRange(detection.Confidence, 0.70f, 0.90f);
        Assert.Equal(1000.0, detection.WallXMm, 3);
        Assert.Equal(0.0, detection.WallYMm, 3);
    }

    [Fact]
    public void Process_WeakFarCluster_IsRejectedBelowConfidenceThreshold()
    {
        var backgroundModel = new BackgroundModel(requiredLearnScans: 1);
        backgroundModel.Learn(new ScanFrame(0, new[] { new ScanPoint(0.0, 4570, 0) }));
        var detector = new HitDetector(DefaultConfig, backgroundModel);

        // Far range single point: dr just above the foreground margin, and low return intensity.
        var frame = new ScanFrame(25, new[] { new ScanPoint(0.0, 4500, 20) });

        var detections = detector.Process(frame);

        Assert.Empty(detections);
    }

    [Fact]
    public void Process_KnownAngleAndDistance_MapsToExpectedWallCoordinates()
    {
        var backgroundModel = new BackgroundModel(requiredLearnScans: 1);
        backgroundModel.Learn(new ScanFrame(0, new[] { new ScanPoint(10.0, 5000, 0) }));
        var detector = new HitDetector(DefaultConfig, backgroundModel);

        var frame = new ScanFrame(25, new[] { new ScanPoint(10.0, 4200, 255) });

        var detection = Assert.Single(detector.Process(frame));

        var expectedAngleRad = 10.0 * Math.PI / 180.0;
        Assert.Equal(4200.0 * Math.Cos(expectedAngleRad), detection.WallXMm, 3);
        Assert.Equal(4200.0 * Math.Sin(expectedAngleRad), detection.WallYMm, 3);
    }

    [Fact]
    public void Process_TwoSimultaneousClusters_ProducesTwoDetections()
    {
        var backgroundModel = new BackgroundModel(requiredLearnScans: 1);
        var farPoint = new ScanPoint(45.0, 5500, 0);
        backgroundModel.Learn(new ScanFrame(0, SymmetricNearCluster(1200, 0).Append(farPoint).ToArray()));
        var detector = new HitDetector(DefaultConfig, backgroundModel);

        var nearHit = SymmetricNearCluster(1000, 200);
        var farHit = new ScanPoint(45.0, 4500, 200);
        var frame = new ScanFrame(500, nearHit.Append(farHit).ToArray());

        var detections = detector.Process(frame);

        Assert.Equal(2, detections.Count);
    }

    [Fact]
    public void Process_ClusterLingeringAcrossFrames_IsEventuallyRejectedAsNotTransient()
    {
        var backgroundModel = new BackgroundModel(requiredLearnScans: 1);
        backgroundModel.Learn(new ScanFrame(0, SymmetricNearCluster(1200, 0)));
        var detector = new HitDetector(DefaultConfig, backgroundModel);

        var results = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            var frame = new ScanFrame(i * 25, SymmetricNearCluster(1000, 200));
            results.Add(detector.Process(frame).Count);
        }

        // Frames 1-2: a still-transient-looking streak, accepted. From frame 3 onward the
        // object has lingered in the same spot long enough to be treated as an arm/body.
        Assert.Equal(new[] { 1, 1, 0, 0 }, results);
    }

    [Fact]
    public void Process_ObjectThatLeavesAndReturns_ResetsThePersistenceStreak()
    {
        var backgroundModel = new BackgroundModel(requiredLearnScans: 1);
        backgroundModel.Learn(new ScanFrame(0, SymmetricNearCluster(1200, 0)));
        var detector = new HitDetector(DefaultConfig, backgroundModel);

        var present = new ScanFrame(0, SymmetricNearCluster(1000, 200));
        var absent = new ScanFrame(0, Array.Empty<ScanPoint>());

        Assert.Single(detector.Process(present));
        Assert.Single(detector.Process(present));
        Assert.Empty(detector.Process(absent)); // streak reset while the object is gone
        Assert.Single(detector.Process(present));
        Assert.Single(detector.Process(present));
    }

    [Fact]
    public void Constructor_NullConfig_Throws()
    {
        var backgroundModel = new BackgroundModel();

        Assert.Throws<ArgumentNullException>(() => new HitDetector(null!, backgroundModel));
    }

    [Fact]
    public void Constructor_NullBackgroundModel_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new HitDetector(DefaultConfig, null!));
    }
}
