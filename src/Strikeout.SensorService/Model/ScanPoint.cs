namespace Strikeout.SensorService.Model;

/// <summary>
/// A single raw LiDAR return within one scan, in sensor-local polar coordinates.
/// </summary>
/// <param name="AngleDeg">Beam angle in degrees.</param>
/// <param name="DistanceMm">Measured distance in millimeters.</param>
/// <param name="Intensity">Return signal intensity (SCIP2.0 ME reflectivity/quality byte).</param>
public readonly record struct ScanPoint(double AngleDeg, double DistanceMm, byte Intensity);
