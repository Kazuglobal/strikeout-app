namespace Strikeout.Shared.Geometry;

/// <summary>
/// A single LiDAR scan return in the sensor's own polar frame.
/// </summary>
/// <param name="AngleDeg">Beam angle in degrees, sensor-local convention.</param>
/// <param name="DistanceMm">Measured distance in millimeters.</param>
public readonly record struct PolarPoint(double AngleDeg, double DistanceMm)
{
    /// <summary>Converts this polar reading to sensor-local Cartesian coordinates in millimeters.</summary>
    public (double X, double Y) ToCartesianMm()
    {
        var angleRad = AngleDeg * Math.PI / 180.0;
        var x = DistanceMm * Math.Cos(angleRad);
        var y = DistanceMm * Math.Sin(angleRad);
        return (x, y);
    }
}
