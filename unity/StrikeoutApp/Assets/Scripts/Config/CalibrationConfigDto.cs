// Unity側の独立実装。SensorService側 Strikeout.Shared.Config.CalibrationConfig/DisplayRect/
// GridLayout/CalibrationPoint と同一のJSON構造（フィールド名一致）。正準値は
// docs/10_canonical_decisions.md 10.2 (投影/グリッド), 10.4 (グリッドマージン既定値) を参照。
using System;

namespace Strikeout.Config
{
    /// <summary>
    /// The projector's active display rectangle in pixel space. Defaults to the full 1920x1200
    /// native panel (no letterbox/pillarbox); kept configurable rather than hardcoded so a future
    /// letterboxed/pillarboxed fit can be applied without a code change (10.2).
    /// </summary>
    [Serializable]
    public sealed class DisplayRectDto
    {
        public int X;
        public int Y;
        public int Width = 1920;
        public int Height = 1200;
    }

    /// <summary>Uniform grid layout parameters for a target grid subdividing the active display rect.</summary>
    [Serializable]
    public sealed class GridLayoutDto
    {
        public int Rows;
        public int Cols;
        public int MarginPx;
    }

    /// <summary>One calibration correspondence used to estimate the wall-mm &lt;-&gt; pixel homography.</summary>
    [Serializable]
    public sealed class CalibrationPointDto
    {
        public double WallXMm;
        public double WallYMm;
        public double Px;
        public double Py;
    }

    /// <summary>
    /// Persisted calibration state: the estimated homography, the raw calibration points it was
    /// derived from, and the active-display / target-grid geometry (10.2, 10.4: Grid3x3 default
    /// margin 80px, Grid5x5 default margin 40px; rectangles subdivided evenly).
    /// </summary>
    [Serializable]
    public sealed class CalibrationConfigDto
    {
        /// <summary>3x3 row-major wall-mm -> pixel homography matrix. Defaults to identity.</summary>
        public double[][] Homography =
        {
            new[] { 1.0, 0.0, 0.0 },
            new[] { 0.0, 1.0, 0.0 },
            new[] { 0.0, 0.0, 1.0 }
        };

        public CalibrationPointDto[] CalibrationPoints = Array.Empty<CalibrationPointDto>();

        public DisplayRectDto ActiveDisplayRect = new DisplayRectDto { X = 0, Y = 0, Width = 1920, Height = 1200 };

        public GridLayoutDto Grid3x3 = new GridLayoutDto { Rows = 3, Cols = 3, MarginPx = 80 };

        public GridLayoutDto Grid5x5 = new GridLayoutDto { Rows = 5, Cols = 5, MarginPx = 40 };
    }
}
