namespace Strikeout.SensorService.Lidar;

/// <summary>
/// Parameters for the SCIP2.0 "MD" (continuous distance measurement) command and for
/// mapping the returned per-step distance sequence back to beam angles. Defaults describe
/// a Hokuyo UST-10LX-class sensor (1081 steps, 0.25 deg/step, step 540 = 0 deg boresight)
/// scanning its full valid range; on real hardware the usable start/end step range is
/// typically narrower and must be confirmed on site (see file header of
/// <see cref="Scip2LidarSource"/>).
/// </summary>
/// <param name="StartStep">First measurement step, inclusive (SCIP2.0 "MD" argument 1, 4 digits).</param>
/// <param name="EndStep">Last measurement step, inclusive (SCIP2.0 "MD" argument 2, 4 digits).</param>
/// <param name="ClusterCount">Number of adjacent steps to merge into one returned value
/// (SCIP2.0 "MD" argument 3, 2 digits; 0 or 1 both mean "no clustering").</param>
/// <param name="ScanInterval">Number of scans to skip between returned scans (SCIP2.0 "MD"
/// argument 4, 1 digit; 0 = every scan).</param>
/// <param name="NumberOfScans">Number of scans to return before stopping (SCIP2.0 "MD"
/// argument 5, 2 digits; 0 = continuous, until an explicit stop command).</param>
/// <param name="FrontStep">The step index corresponding to 0 deg (sensor boresight).</param>
/// <param name="StepAngleDeg">Angular spacing between consecutive steps, in degrees.</param>
public sealed record Scip2ScanOptions(
    int StartStep = 44,
    int EndStep = 1035,
    int ClusterCount = 0,
    int ScanInterval = 0,
    int NumberOfScans = 0,
    int FrontStep = 540,
    double StepAngleDeg = 0.25)
{
    public static Scip2ScanOptions Default { get; } = new();

    /// <summary>Builds the literal "MD" command string (without trailing newline).</summary>
    public string BuildMdCommand() =>
        $"MD{StartStep:D4}{EndStep:D4}{ClusterCount:D2}{ScanInterval:D1}{NumberOfScans:D2}";
}
