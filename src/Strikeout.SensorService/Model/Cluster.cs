namespace Strikeout.SensorService.Model;

/// <summary>
/// A group of foreground scan points believed to originate from a single object
/// (candidate ball or rejected object such as an arm), with derived summary statistics
/// used for confidence scoring and ROI/span-based rejection (docs/10_canonical_decisions.md, 10.7).
/// </summary>
/// <param name="Points">The member points, in scan order.</param>
/// <param name="CentroidAngleDeg">Point-count-weighted centroid angle in degrees.</param>
/// <param name="CentroidDistanceMm">Point-count-weighted centroid distance in millimeters.</param>
/// <param name="AngularSpanDeg">Angular width spanned by the cluster's member points.</param>
/// <param name="PointCount">Number of member points.</param>
public readonly record struct Cluster(
    IReadOnlyList<ScanPoint> Points,
    double CentroidAngleDeg,
    double CentroidDistanceMm,
    double AngularSpanDeg,
    int PointCount);
