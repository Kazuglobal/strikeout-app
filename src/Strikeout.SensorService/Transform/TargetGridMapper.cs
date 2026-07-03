using Strikeout.Shared.Config;

namespace Strikeout.SensorService.Transform;

/// <summary>
/// Maps a projected pixel coordinate (u,v) to a target grid cell index, per
/// docs/10_canonical_decisions.md (10.1 cell field, 10.2 grid layout). The active display
/// rectangle is subdivided into <c>Rows x Cols</c> equal cells after excluding the grid's
/// margin, using simple rectangular containment (no round hit-radius here; that is a
/// presentation concern left to the Unity-side visuals).
/// </summary>
public sealed class TargetGridMapper
{
    private readonly CalibrationConfig _calibration;

    public TargetGridMapper(CalibrationConfig calibration)
    {
        _calibration = calibration ?? throw new ArgumentNullException(nameof(calibration));
    }

    /// <summary>
    /// Returns the 0-based, row-major cell index containing (u,v), or -1 if the point falls
    /// outside the active display rectangle or within its margin.
    /// </summary>
    public int MapToCell(double u, double v, bool use5x5)
    {
        var rect = _calibration.ActiveDisplayRect;
        var grid = use5x5 ? _calibration.Grid5x5 : _calibration.Grid3x3;

        if (grid.Rows <= 0 || grid.Cols <= 0)
        {
            return -1;
        }

        var left = rect.X + grid.MarginPx;
        var top = rect.Y + grid.MarginPx;
        var right = rect.X + rect.Width - grid.MarginPx;
        var bottom = rect.Y + rect.Height - grid.MarginPx;

        if (right <= left || bottom <= top)
        {
            return -1;
        }

        if (u < left || u >= right || v < top || v >= bottom)
        {
            return -1;
        }

        var cellWidth = (right - left) / (double)grid.Cols;
        var cellHeight = (bottom - top) / (double)grid.Rows;

        var col = (int)((u - left) / cellWidth);
        var row = (int)((v - top) / cellHeight);

        col = Math.Clamp(col, 0, grid.Cols - 1);
        row = Math.Clamp(row, 0, grid.Rows - 1);

        return (row * grid.Cols) + col;
    }
}
