using Strikeout.SensorService.Detection;
using Strikeout.SensorService.Model;
using Strikeout.Shared.Config;
using Xunit;

namespace Strikeout.SensorService.Tests.DetectionTests;

public class ClusteringTests
{
    private static readonly SensorDetectionConfig DefaultConfig = new();

    private static ScanFrame Frame(params ScanPoint[] points) => new(0, points);

    private static bool[] AllTrue(int count) => Enumerable.Repeat(true, count).ToArray();

    [Fact]
    public void BuildClusters_SingleContiguousGroup_ReturnsOneCluster()
    {
        var points = new[]
        {
            new ScanPoint(0.00, 1000, 100),
            new ScanPoint(0.25, 1000, 100),
            new ScanPoint(0.50, 1000, 100),
            new ScanPoint(0.75, 1000, 100),
            new ScanPoint(1.00, 1000, 100),
            new ScanPoint(1.25, 1000, 100),
            new ScanPoint(1.50, 1000, 100),
            new ScanPoint(1.75, 1000, 100),
            new ScanPoint(2.00, 1000, 100),
            new ScanPoint(2.25, 1000, 100),
            new ScanPoint(2.50, 1000, 100),
        };

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        var cluster = Assert.Single(clusters);
        Assert.Equal(11, cluster.PointCount);
    }

    [Fact]
    public void BuildClusters_BridgesGapOfExactlyMaxStepGap_MergesIntoOneCluster()
    {
        // Steps 0, 1, 3 -- step 2 missing. Gap between step 1 and step 3 is 2 (== MaxStepGap).
        var points = new[]
        {
            new ScanPoint(0.00, 1000, 100),
            new ScanPoint(0.25, 1000, 100),
            new ScanPoint(0.75, 1000, 100),
        };

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        var cluster = Assert.Single(clusters);
        Assert.Equal(3, cluster.PointCount);
    }

    [Fact]
    public void BuildClusters_GapExceedingMaxStepGap_SplitsIntoSeparateClusters()
    {
        // Steps 0 and 5 -- a gap of 5 steps (> MaxStepGap). Far range, so single points are valid hits.
        var points = new[]
        {
            new ScanPoint(0.00, 5000, 100),
            new ScanPoint(1.25, 5000, 100),
        };

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        Assert.Equal(2, clusters.Count);
        Assert.All(clusters, c => Assert.Equal(1, c.PointCount));
    }

    [Fact]
    public void BuildClusters_RadialGapExceedingThreshold_SplitsEvenWhenAngularlyAdjacent()
    {
        var points = new[]
        {
            new ScanPoint(0.00, 5000, 100),
            new ScanPoint(0.25, 5200, 100), // 200mm radial jump despite being angularly adjacent
        };

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        Assert.Equal(2, clusters.Count);
    }

    [Fact]
    public void BuildClusters_PointOutsideRoi_IsExcluded()
    {
        var points = new[]
        {
            new ScanPoint(100.0, 5000, 100), // outside the [-90, 90] ROI
        };

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        Assert.Empty(clusters);
    }

    [Fact]
    public void BuildClusters_IgnoresPointsNotMarkedForeground()
    {
        var points = new[]
        {
            new ScanPoint(0.00, 5000, 100),
            new ScanPoint(0.25, 5000, 100),
        };

        var clusters = Clustering.BuildClusters(Frame(points), new[] { true, false }, DefaultConfig);

        var cluster = Assert.Single(clusters);
        Assert.Equal(1, cluster.PointCount);
    }

    [Fact]
    public void BuildClusters_TooFewPointsForNearRange_IsRejected()
    {
        var points = new[]
        {
            new ScanPoint(0.00, 1000, 100), // near range (<= RangeSplitMm), needs MinPointsNear = 2
        };

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        Assert.Empty(clusters);
    }

    [Fact]
    public void BuildClusters_SinglePointAtFarRange_IsAccepted()
    {
        var points = new[]
        {
            new ScanPoint(0.00, 5000, 100), // far range (> RangeSplitMm), MinPointsFar = 1
        };

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        var cluster = Assert.Single(clusters);
        Assert.Equal(1, cluster.PointCount);
    }

    [Fact]
    public void BuildClusters_ClusterNarrowerThanMinWidth_IsRejectedAsNoise()
    {
        // Very close range: even 2 contiguous points span far less than MinClusterWidthMm.
        var points = new[]
        {
            new ScanPoint(0.00, 100, 100),
            new ScanPoint(0.25, 100, 100),
        };

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        Assert.Empty(clusters);
    }

    [Fact]
    public void BuildClusters_ClusterWiderThanMaxWidth_IsRejectedAsArmLike()
    {
        var points = new ScanPoint[41];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new ScanPoint(i * Clustering.AngleStepDeg, 2000, 100); // spans 10 degrees at 2m
        }

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        Assert.Empty(clusters);
    }

    [Fact]
    public void BuildClusters_PointCountAboveHardCap_IsRejected()
    {
        var points = new ScanPoint[Clustering.MaxClusterPointCount + 1];
        for (var i = 0; i < points.Length; i++)
        {
            // Tight angular packing (no radial/step gaps) so it would otherwise stay one cluster.
            points[i] = new ScanPoint(i * Clustering.AngleStepDeg, 5000, 100);
        }

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        Assert.Empty(clusters);
    }

    [Fact]
    public void BuildClusters_EmptyForegroundMask_ReturnsEmpty()
    {
        var clusters = Clustering.BuildClusters(Frame(), Array.Empty<bool>(), DefaultConfig);

        Assert.Empty(clusters);
    }

    [Fact]
    public void BuildClusters_MismatchedMaskLength_Throws()
    {
        var points = new[] { new ScanPoint(0.0, 1000, 100) };

        Assert.Throws<ArgumentException>(() => Clustering.BuildClusters(Frame(points), Array.Empty<bool>(), DefaultConfig));
    }

    [Fact]
    public void BuildClusters_TwoSeparateObjects_ReturnsTwoClusters()
    {
        var points = new[]
        {
            new ScanPoint(0.00, 1000, 100),
            new ScanPoint(0.25, 1000, 100),
            new ScanPoint(0.50, 1000, 100),
            new ScanPoint(0.75, 1000, 100),
            new ScanPoint(30.00, 4500, 100), // far away in angle: a separate object
        };

        var clusters = Clustering.BuildClusters(Frame(points), AllTrue(points.Length), DefaultConfig);

        Assert.Equal(2, clusters.Count);
    }
}
