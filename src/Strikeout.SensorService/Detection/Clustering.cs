using Strikeout.SensorService.Model;
using Strikeout.Shared.Config;

namespace Strikeout.SensorService.Detection;

/// <summary>
/// Groups foreground (candidate ball) points from one scan into spatially-contiguous
/// clusters, then rejects clusters that cannot plausibly be a single ~50mm ball.
///
/// Geometry note (docs/10_canonical_decisions.md 10.7; docs/03_sensor_design.md 3.3.3-3.3.6):
/// because the scan plane is parallel to the wall, a valid ball return can be arbitrarily far
/// in front of its background -- dr has no meaningful upper bound. Large/arm-shaped objects are
/// therefore rejected by their spatial footprint (angular span / estimated physical width and
/// point count) and by staying within the sensor's useful field of view (the ROI corresponding
/// to the projection rectangle) -- never by a fixed dr ceiling ("Delta r_max"), which the
/// canonical decisions explicitly retire for this parallel light-curtain geometry.
/// </summary>
public static class Clustering
{
    /// <summary>Angular resolution between adjacent scan steps, in degrees (UST-10LX representative Delta-theta, docs/03_sensor_design.md 3.2.2).</summary>
    public const double AngleStepDeg = 0.25;

    /// <summary>Maximum step gap bridged within a single cluster, i.e. one missed/occluded beam (docs/03_sensor_design.md 3.3.4 maxStepGap).</summary>
    public const int MaxStepGap = 2;

    /// <summary>Maximum distance jump between angularly-adjacent points for them to remain in the same cluster (docs/03_sensor_design.md 3.3.4 maxRadialGap).</summary>
    public const double MaxRadialGapMm = 50.0;

    /// <summary>Lower bound of the useful scan angle range corresponding to the projection ROI (docs/03_sensor_design.md 3.9.2 representative scan_range/theta_start).</summary>
    public const double RoiMinAngleDeg = -90.0;

    /// <summary>Upper bound of the useful scan angle range corresponding to the projection ROI (docs/03_sensor_design.md 3.9.2 representative scan_range/theta_start).</summary>
    public const double RoiMaxAngleDeg = 90.0;

    /// <summary>Below this estimated physical width a cluster is treated as sensor/dust noise (docs/03_sensor_design.md 3.9.2 ball.w_min_mm).</summary>
    public const double MinClusterWidthMm = 15.0;

    /// <summary>Above this estimated physical width a cluster is treated as an arm/body rather than a ball (docs/03_sensor_design.md 3.9.2 ball.w_arm_mm).</summary>
    public const double MaxClusterWidthMm = 150.0;

    /// <summary>Hard sanity cap on member points, guarding against pathological/degenerate scans regardless of estimated width.</summary>
    public const int MaxClusterPointCount = 200;

    /// <summary>
    /// Builds clusters from the points of <paramref name="frame"/> that <paramref name="foregroundMask"/>
    /// (same length and order as <paramref name="frame"/>'s points) marks as foreground, then discards
    /// clusters outside the ROI or whose size/point-count is implausible for a single ~50mm ball.
    /// </summary>
    public static IReadOnlyList<Cluster> BuildClusters(ScanFrame frame, IReadOnlyList<bool> foregroundMask, SensorDetectionConfig config)
    {
        ArgumentNullException.ThrowIfNull(frame.Points);
        ArgumentNullException.ThrowIfNull(foregroundMask);
        ArgumentNullException.ThrowIfNull(config);
        if (frame.Points.Count != foregroundMask.Count)
        {
            throw new ArgumentException("Foreground mask length must match the number of points in the frame.", nameof(foregroundMask));
        }

        var roiForegroundPoints = SelectRoiForegroundPoints(frame, foregroundMask);

        var clusters = new List<Cluster>();
        foreach (var group in GroupAdjacent(roiForegroundPoints))
        {
            var cluster = Summarize(group);
            if (IsPlausibleBall(cluster, config))
            {
                clusters.Add(cluster);
            }
        }

        return clusters;
    }

    private static List<ScanPoint> SelectRoiForegroundPoints(ScanFrame frame, IReadOnlyList<bool> foregroundMask)
    {
        var selected = new List<ScanPoint>();
        for (var i = 0; i < frame.Points.Count; i++)
        {
            if (!foregroundMask[i])
            {
                continue;
            }

            var point = frame.Points[i];
            if (point.AngleDeg < RoiMinAngleDeg || point.AngleDeg > RoiMaxAngleDeg)
            {
                continue;
            }

            selected.Add(point);
        }

        selected.Sort((a, b) => a.AngleDeg.CompareTo(b.AngleDeg));
        return selected;
    }

    /// <summary>
    /// Splits scan-ordered foreground points into contiguous groups (1-D connected components):
    /// a new group starts whenever the step gap or the radial gap to the previous point exceeds
    /// its threshold (docs/03_sensor_design.md 3.3.4).
    /// </summary>
    private static List<List<ScanPoint>> GroupAdjacent(List<ScanPoint> sortedForegroundPoints)
    {
        var groups = new List<List<ScanPoint>>();
        List<ScanPoint>? current = null;
        ScanPoint? previous = null;

        foreach (var point in sortedForegroundPoints)
        {
            if (previous is { } prev)
            {
                var stepGap = StepIndex(point.AngleDeg) - StepIndex(prev.AngleDeg);
                var radialGap = Math.Abs(point.DistanceMm - prev.DistanceMm);
                if (stepGap > MaxStepGap || radialGap > MaxRadialGapMm)
                {
                    groups.Add(current!);
                    current = null;
                }
            }

            current ??= new List<ScanPoint>();
            current.Add(point);
            previous = point;
        }

        if (current is { Count: > 0 })
        {
            groups.Add(current);
        }

        return groups;
    }

    private static Cluster Summarize(List<ScanPoint> points)
    {
        double sumAngle = 0;
        double sumDistance = 0;
        var minAngle = double.MaxValue;
        var maxAngle = double.MinValue;

        foreach (var point in points)
        {
            sumAngle += point.AngleDeg;
            sumDistance += point.DistanceMm;
            minAngle = Math.Min(minAngle, point.AngleDeg);
            maxAngle = Math.Max(maxAngle, point.AngleDeg);
        }

        var count = points.Count;
        return new Cluster(
            Points: points,
            CentroidAngleDeg: sumAngle / count,
            CentroidDistanceMm: sumDistance / count,
            AngularSpanDeg: maxAngle - minAngle,
            PointCount: count);
    }

    private static bool IsPlausibleBall(Cluster cluster, SensorDetectionConfig config)
    {
        if (cluster.PointCount > MaxClusterPointCount)
        {
            return false;
        }

        var minPoints = cluster.CentroidDistanceMm <= config.RangeSplitMm ? config.MinPointsNear : config.MinPointsFar;
        if (cluster.PointCount < minPoints)
        {
            return false;
        }

        var widthMm = EstimatedWidthMm(cluster);
        return widthMm >= MinClusterWidthMm && widthMm <= MaxClusterWidthMm;
    }

    /// <summary>
    /// Estimated physical width of a cluster. The canonical formula is width_mm ~= count * r * Delta-theta
    /// (docs/03_sensor_design.md 3.3.5); this also folds in the point's angular span so that a sparse
    /// cluster bridged across a missed step (docs/03_sensor_design.md 3.3.4 maxStepGap) -- which would
    /// otherwise understate its true extent -- is not mistaken for a smaller, ball-sized object.
    /// </summary>
    private static double EstimatedWidthMm(Cluster cluster)
    {
        var spanSteps = cluster.AngularSpanDeg / AngleStepDeg + 1.0;
        var effectiveSteps = Math.Max(cluster.PointCount, spanSteps);
        return effectiveSteps * cluster.CentroidDistanceMm * (AngleStepDeg * Math.PI / 180.0);
    }

    private static int StepIndex(double angleDeg) => (int)Math.Round(angleDeg / AngleStepDeg, MidpointRounding.AwayFromZero);
}
