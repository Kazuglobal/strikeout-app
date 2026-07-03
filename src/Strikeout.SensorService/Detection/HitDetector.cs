using Strikeout.SensorService.Model;
using Strikeout.Shared.Config;

namespace Strikeout.SensorService.Detection;

/// <summary>
/// Runs the full single-scan hit pipeline: background subtraction (<see cref="BackgroundModel"/>),
/// clustering and geometric rejection (<see cref="Clustering"/>), confidence scoring against the
/// canonical acceptance threshold (<see cref="SensorDetectionConfig.ConfidenceMin"/>), and a
/// temporal-persistence gate that rejects objects lingering in the scan plane across several
/// consecutive frames (arms/bodies resting in the light curtain) rather than crossing it
/// transiently, the way a genuine fast ball does (docs/03_sensor_design.md 3.3.6/3.4;
/// docs/10_canonical_decisions.md 10.7).
///
/// This class deliberately stops at wall-plane-ish millimeter coordinates -- the sensor-local
/// Cartesian projection of each accepted cluster's centroid (polar -> Cartesian, docs/03_sensor_design.md
/// 3.2.2). The calibrated homography to true wall millimeters, the pixel projection, grid/cell
/// assignment and OSC emission are owned by a downstream component (see <see cref="Model.Detection"/>).
/// </summary>
public sealed class HitDetector
{
    /// <summary>Physical ball diameter used to estimate the expected beam count at range, in millimeters (docs/03_sensor_design.md 3.1.1, phi 5cm).</summary>
    private const double BallDiameterMm = 50.0;

    /// <summary>dr beyond which a cluster's foreground strength is treated as fully confident (docs/10_canonical_decisions.md 10.7: valid hits return "hundreds of mm to meters" closer than background).</summary>
    private const double DrConfidenceSaturationMm = 300.0;

    private const double SizeScoreWeight = 0.40;
    private const double DrScoreWeight = 0.35;
    private const double QScoreWeight = 0.25;

    /// <summary>Consecutive frames a cluster must occupy nearly the same spot before it is treated as a lingering (arm/body) object rather than a transient ball crossing.</summary>
    private const int PersistenceRejectFrameCount = 3;

    /// <summary>Bucket size used to match "the same spot" across frames for the persistence gate.</summary>
    private const double PersistenceAngleBucketDeg = 2.0;

    /// <summary>Bucket size used to match "the same spot" across frames for the persistence gate.</summary>
    private const double PersistenceDistanceBucketMm = 150.0;

    private readonly SensorDetectionConfig _config;
    private readonly BackgroundModel _backgroundModel;
    private Dictionary<(long AngleBucket, long DistanceBucket), int> _clusterStreaks = new();

    public HitDetector(SensorDetectionConfig config, BackgroundModel backgroundModel)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(backgroundModel);

        _config = config;
        _backgroundModel = backgroundModel;
    }

    /// <summary>
    /// Runs one scan through the detection pipeline and returns the accepted hit candidates.
    /// The background model is only read here, never learned/updated -- learning is driven
    /// separately (e.g. during idle/attract periods, docs/03_sensor_design.md 3.3.2/3.8.3).
    /// </summary>
    public IReadOnlyList<Model.Detection> Process(ScanFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame.Points);

        if (!_backgroundModel.IsLearned)
        {
            return Array.Empty<Model.Detection>();
        }

        var foregroundMask = _backgroundModel.GetForegroundMask(frame);
        var clusters = Clustering.BuildClusters(frame, foregroundMask, _config);

        var nextStreaks = new Dictionary<(long, long), int>();
        var detections = new List<Model.Detection>();

        foreach (var cluster in clusters)
        {
            if (IsLingering(cluster, nextStreaks))
            {
                continue;
            }

            var confidence = ComputeConfidence(cluster);
            if (confidence < _config.ConfidenceMin)
            {
                continue;
            }

            var angleRad = cluster.CentroidAngleDeg * Math.PI / 180.0;
            detections.Add(new Model.Detection(
                WallXMm: cluster.CentroidDistanceMm * Math.Cos(angleRad),
                WallYMm: cluster.CentroidDistanceMm * Math.Sin(angleRad),
                ClusterSize: cluster.PointCount,
                Confidence: (float)confidence,
                TimestampMs: frame.TimestampMs));
        }

        _clusterStreaks = nextStreaks;
        return detections;
    }

    /// <summary>
    /// Tracks how many consecutive frames a cluster has occupied nearly the same angle/distance
    /// bucket. A streak that reaches <see cref="PersistenceRejectFrameCount"/> marks the object as
    /// lingering (arm/body) rather than a transient ball crossing. Only signatures seen in the
    /// current frame are carried into <paramref name="nextStreaks"/>, so an object that leaves the
    /// scan plane for even one frame resets its streak.
    /// </summary>
    private bool IsLingering(Cluster cluster, Dictionary<(long, long), int> nextStreaks)
    {
        var key = (
            AngleBucket: (long)Math.Round(cluster.CentroidAngleDeg / PersistenceAngleBucketDeg),
            DistanceBucket: (long)Math.Round(cluster.CentroidDistanceMm / PersistenceDistanceBucketMm));

        var streak = _clusterStreaks.TryGetValue(key, out var previousStreak) ? previousStreak + 1 : 1;
        nextStreaks[key] = streak;
        return streak >= PersistenceRejectFrameCount;
    }

    /// <summary>
    /// Composite confidence in [0,1] from point-count-vs-expected-size, foreground (dr) strength,
    /// and mean return intensity (docs/03_sensor_design.md 3.3.6: "point count, width ball-likeness,
    /// dr strength, q strength"). Cell-center distance, the fourth factor named in the docs, requires
    /// the downstream grid assignment and is intentionally out of this class's scope.
    /// </summary>
    private double ComputeConfidence(Cluster cluster)
    {
        var angleStepRad = Clustering.AngleStepDeg * Math.PI / 180.0;
        var expectedBeamCount = Math.Max(1.0, BallDiameterMm / (cluster.CentroidDistanceMm * angleStepRad));
        var sizeScore = Clamp01(Math.Min(cluster.PointCount, expectedBeamCount) / expectedBeamCount);

        var meanBackgroundMm = MeanBackgroundDistanceMm(cluster);
        var dr = meanBackgroundMm - cluster.CentroidDistanceMm;
        var drScore = Clamp01(dr / DrConfidenceSaturationMm);

        var meanIntensity = cluster.Points.Average(point => (double)point.Intensity);
        var qScore = Clamp01(meanIntensity / byte.MaxValue);

        return Clamp01(SizeScoreWeight * sizeScore + DrScoreWeight * drScore + QScoreWeight * qScore);
    }

    private double MeanBackgroundDistanceMm(Cluster cluster)
    {
        double sum = 0;
        var count = 0;
        foreach (var point in cluster.Points)
        {
            if (_backgroundModel.GetBackgroundDistanceMm(point.AngleDeg) is { } backgroundMm)
            {
                sum += backgroundMm;
                count++;
            }
        }

        // No baseline available -- should not happen for points that already passed the
        // foreground mask, since that requires a learned background. Fall back to zero dr.
        return count > 0 ? sum / count : cluster.CentroidDistanceMm;
    }

    private static double Clamp01(double value) => Math.Clamp(value, 0.0, 1.0);
}
