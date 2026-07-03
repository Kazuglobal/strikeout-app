namespace Strikeout.SensorService.Lidar;

/// <summary>
/// One deterministic ball-crossing scenario for <see cref="SimulatedLidarSource"/>: a
/// spherical ball travels in a straight line, at a constant velocity, across the sensor's
/// wall-parallel scan plane. Positions use the same sensor-local Cartesian convention as
/// <see cref="Strikeout.Shared.Geometry.PolarPoint.ToCartesianMm"/> (angle 0 deg = +X axis,
/// angle increases counter-clockwise toward +Y), so a scenario can be authored directly in
/// polar terms (<see cref="DirectionDeg"/>) or reasoned about in Cartesian terms.
/// </summary>
/// <param name="Name">Human-readable label (surfaced in test failure output and recordings).</param>
/// <param name="StartXMm">Ball center X position at scenario time 0, in millimeters.</param>
/// <param name="StartYMm">Ball center Y position at scenario time 0, in millimeters.</param>
/// <param name="SpeedMmPerSec">Ball travel speed along <see cref="DirectionDeg"/>, in mm/s.</param>
/// <param name="DirectionDeg">Direction of travel in degrees, same convention as beam angle.</param>
/// <param name="DurationMs">How long this crossing lasts; determines the number of frames
/// generated for this scenario (duration / <see cref="SimulatedLidarSource.ScanPeriodMs"/>).</param>
/// <param name="BallDiameterMm">Ball diameter in millimeters (canonical default 50mm).</param>
public sealed record PitchScenario(
    string Name,
    double StartXMm,
    double StartYMm,
    double SpeedMmPerSec,
    double DirectionDeg,
    double DurationMs,
    double BallDiameterMm = SimulatedLidarSource.DefaultBallDiameterMm)
{
    /// <summary>Ball center position at <paramref name="elapsedMs"/> since this scenario started.</summary>
    public (double X, double Y) PositionAt(double elapsedMs)
    {
        var elapsedSec = elapsedMs / 1000.0;
        var directionRad = DirectionDeg * Math.PI / 180.0;
        var x = StartXMm + SpeedMmPerSec * elapsedSec * Math.Cos(directionRad);
        var y = StartYMm + SpeedMmPerSec * elapsedSec * Math.Sin(directionRad);
        return (x, y);
    }
}
