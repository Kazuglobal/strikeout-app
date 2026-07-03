namespace Strikeout.Shared.Config;

/// <summary>
/// The projector's active display rectangle in pixel space. Defaults to the full
/// 1920x1200 native panel (no letterbox/pillarbox); kept configurable rather than
/// hardcoded so a future letterboxed/pillarboxed fit can be applied without a code change
/// (docs/10_canonical_decisions.md, 10.2).
/// </summary>
public sealed class DisplayRect
{
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1200;
}

/// <summary>
/// Uniform grid layout parameters for a target grid subdividing the active display rect.
/// </summary>
public sealed class GridLayout
{
    public int Rows { get; init; }
    public int Cols { get; init; }
    public int MarginPx { get; init; }
}

/// <summary>
/// One calibration correspondence used to estimate the wall-mm <-> pixel homography.
/// </summary>
public sealed class CalibrationPoint
{
    public double WallXMm { get; init; }
    public double WallYMm { get; init; }
    public double Px { get; init; }
    public double Py { get; init; }
}

/// <summary>
/// Persisted calibration state: the estimated homography, the raw calibration points it
/// was derived from, and the active-display / target-grid geometry
/// (docs/10_canonical_decisions.md, 10.2).
/// </summary>
public sealed class CalibrationConfig
{
    /// <summary>3x3 row-major wall-mm -> pixel homography matrix. Defaults to identity.</summary>
    public double[][] Homography { get; init; } =
    {
        new[] { 1.0, 0.0, 0.0 },
        new[] { 0.0, 1.0, 0.0 },
        new[] { 0.0, 0.0, 1.0 }
    };

    public CalibrationPoint[] CalibrationPoints { get; init; } = Array.Empty<CalibrationPoint>();

    public DisplayRect ActiveDisplayRect { get; init; } = new() { X = 0, Y = 0, Width = 1920, Height = 1200 };

    public GridLayout Grid3x3 { get; init; } = new() { Rows = 3, Cols = 3, MarginPx = 80 };

    public GridLayout Grid5x5 { get; init; } = new() { Rows = 5, Cols = 5, MarginPx = 40 };
}
