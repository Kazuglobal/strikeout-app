using Strikeout.SensorService.Model;
using Strikeout.Shared.Config;
using Strikeout.Shared.Geometry;

namespace Strikeout.SensorService.Transform;

/// <summary>
/// Converts a clustered LiDAR detection (sensor-local polar centroid) into wall-plane
/// millimeter coordinates and projector pixel coordinates.
/// Pipeline: sensor-local polar (angle, distance) -&gt; sensor-local Cartesian (mm) -&gt;
/// rotate/translate by the sensor mounting offset into the wall-plane frame (mm) -&gt;
/// homography projection to pixel space (docs/10_canonical_decisions.md, 10.1/10.2).
/// The wall-plane coordinate origin (0,0) corresponds to the top-left corner of the
/// projector's active display rectangle, matching the pixel convention (x right+, y down+).
/// </summary>
public sealed class CoordinateTransform
{
    private readonly Homography _homography;
    private readonly double _originXMm;
    private readonly double _originYMm;
    private readonly double _rotationRad;

    /// <param name="calibration">Calibration config supplying the wall-mm -&gt; pixel homography.</param>
    /// <param name="originXMm">Sensor mounting origin X offset within the wall-plane mm frame.</param>
    /// <param name="originYMm">Sensor mounting origin Y offset within the wall-plane mm frame.</param>
    /// <param name="rotationDeg">Rotation (about the scan-plane normal) applied to sensor-local
    /// Cartesian coordinates to align them with the wall-plane axes, in degrees.</param>
    public CoordinateTransform(CalibrationConfig calibration, double originXMm = 0.0, double originYMm = 0.0, double rotationDeg = 0.0)
        : this(
            Homography.FromRowMajor((calibration ?? throw new ArgumentNullException(nameof(calibration))).Homography),
            originXMm,
            originYMm,
            rotationDeg)
    {
    }

    /// <param name="homography">Wall-mm -&gt; pixel homography (e.g. for direct unit testing).</param>
    /// <param name="originXMm">Sensor mounting origin X offset within the wall-plane mm frame.</param>
    /// <param name="originYMm">Sensor mounting origin Y offset within the wall-plane mm frame.</param>
    /// <param name="rotationDeg">Rotation (about the scan-plane normal) applied to sensor-local
    /// Cartesian coordinates to align them with the wall-plane axes, in degrees.</param>
    public CoordinateTransform(Homography homography, double originXMm = 0.0, double originYMm = 0.0, double rotationDeg = 0.0)
    {
        _homography = homography ?? throw new ArgumentNullException(nameof(homography));
        _originXMm = originXMm;
        _originYMm = originYMm;
        _rotationRad = rotationDeg * Math.PI / 180.0;
    }

    /// <summary>
    /// Transforms a cluster's polar centroid into wall-plane mm coordinates and the
    /// corresponding projector pixel coordinates.
    /// </summary>
    public (double xWallMm, double yWallMm, double u, double v) Transform(Cluster cluster)
    {
        var (localXMm, localYMm) = new PolarPoint(cluster.CentroidAngleDeg, cluster.CentroidDistanceMm).ToCartesianMm();

        var cos = Math.Cos(_rotationRad);
        var sin = Math.Sin(_rotationRad);
        var rotatedXMm = (localXMm * cos) - (localYMm * sin);
        var rotatedYMm = (localXMm * sin) + (localYMm * cos);

        var xWallMm = _originXMm + rotatedXMm;
        var yWallMm = _originYMm + rotatedYMm;

        var (u, v) = _homography.ApplyToPixel(xWallMm, yWallMm);

        return (xWallMm, yWallMm, u, v);
    }
}
