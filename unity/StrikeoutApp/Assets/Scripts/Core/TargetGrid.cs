using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Strikeout.Config;

namespace Strikeout.Core
{
    /// <summary>
    /// Uniform 3x3 / 5x5 target layout derived from the active display rectangle and per-grid
    /// margins in <see cref="CalibrationConfigDto"/> (docs/10_canonical_decisions.md 10.2, 10.4:
    /// Grid3x3 default margin 80px, Grid5x5 default margin 40px; rectangles are subdivided evenly).
    /// Cell ids are row-major and must match the sensor-resolved `cell` field carried by HitEvent
    /// (docs/10_canonical_decisions.md 10.1; docs/05_game_design.md 5.2.4).
    ///
    /// NOTE (dependency assumption): this type depends on Strikeout.Config.CalibrationConfigDto
    /// exposing ActiveDisplayRect (X,Y,Width,Height), Grid3x3/Grid5x5 (Rows,Cols,MarginPx) — the
    /// same shape as Strikeout.Shared.Config.CalibrationConfig/DisplayRect/GridLayout on the
    /// SensorService side. If the concrete Config DTO types differ, only CreateFromLayout below
    /// needs to change.
    /// </summary>
    public sealed class TargetGrid
    {
        private readonly List<Target> _targets;

        public int Rows { get; }
        public int Cols { get; }
        public IReadOnlyList<Target> Targets => _targets;

        private TargetGrid(List<Target> targets, int rows, int cols)
        {
            _targets = targets;
            Rows = rows;
            Cols = cols;
        }

        /// <summary>Builds the 3x3 grid (modes 1-4) from the given calibration config.</summary>
        public static TargetGrid Create3x3(CalibrationConfigDto config, IReadOnlyList<string> illustrationKeys = null)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            return CreateFromLayout(config.ActiveDisplayRect, config.Grid3x3, illustrationKeys);
        }

        /// <summary>Builds the 5x5 grid (mode 5: illustration reveal) from the given calibration config.</summary>
        public static TargetGrid Create5x5(CalibrationConfigDto config, IReadOnlyList<string> illustrationKeys = null)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            return CreateFromLayout(config.ActiveDisplayRect, config.Grid5x5, illustrationKeys);
        }

        private static TargetGrid CreateFromLayout(DisplayRectDto activeRect, GridLayoutDto layout, IReadOnlyList<string> illustrationKeys)
        {
            if (activeRect == null) throw new ArgumentNullException(nameof(activeRect));
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (layout.Rows <= 0 || layout.Cols <= 0)
            {
                throw new ArgumentException("Grid layout must have at least one row and one column.", nameof(layout));
            }

            var insetX = activeRect.X + layout.MarginPx;
            var insetY = activeRect.Y + layout.MarginPx;
            var insetWidth = activeRect.Width - (2 * layout.MarginPx);
            var insetHeight = activeRect.Height - (2 * layout.MarginPx);

            if (insetWidth <= 0 || insetHeight <= 0)
            {
                throw new InvalidOperationException(
                    $"Grid margin {layout.MarginPx}px leaves no usable area within active rect {activeRect.Width}x{activeRect.Height}.");
            }

            var cellWidth = insetWidth / (float)layout.Cols;
            var cellHeight = insetHeight / (float)layout.Rows;

            var targets = new List<Target>(layout.Rows * layout.Cols);
            for (var row = 0; row < layout.Rows; row++)
            {
                // Per-edge rounding (rather than rounding a fixed cell width) avoids cumulative
                // gaps/overlaps across the row/column when the inset size isn't evenly divisible.
                var cellY = Mathf.RoundToInt(insetY + (row * cellHeight));
                var nextCellY = Mathf.RoundToInt(insetY + ((row + 1) * cellHeight));

                for (var col = 0; col < layout.Cols; col++)
                {
                    var cellId = (row * layout.Cols) + col;
                    var cellX = Mathf.RoundToInt(insetX + (col * cellWidth));
                    var nextCellX = Mathf.RoundToInt(insetX + ((col + 1) * cellWidth));

                    var cellRect = new RectInt(cellX, cellY, nextCellX - cellX, nextCellY - cellY);

                    string illustrationKey = null;
                    if (illustrationKeys != null && cellId < illustrationKeys.Count)
                    {
                        illustrationKey = illustrationKeys[cellId];
                    }

                    targets.Add(new Target(cellId, cellRect, illustrationKey));
                }
            }

            return new TargetGrid(targets, layout.Rows, layout.Cols);
        }

        /// <summary>Looks up a target by its row-major cell id. Throws for ids outside the grid;
        /// callers must handle the sensor's -1 (\"outside active grid\") sentinel before calling this.</summary>
        public Target GetTarget(int cellId)
        {
            if (cellId < 0 || cellId >= _targets.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(cellId), cellId,
                    "Cell id is outside the current grid; handle the sensor's -1 sentinel upstream as MISS_OUT.");
            }

            return _targets[cellId];
        }

        public bool TryGetTarget(int cellId, out Target target)
        {
            if (cellId < 0 || cellId >= _targets.Count)
            {
                target = null;
                return false;
            }

            target = _targets[cellId];
            return true;
        }

        /// <summary>Projected-pixel rectangle for a given cell id (docs/05_game_design.md 5.2 cell layout).</summary>
        public RectInt GetCellRect(int cellId) => GetTarget(cellId).CellRect;

        /// <summary>True once every target in the grid has been struck at least once (all-clear condition).</summary>
        public bool AllExtinguished => _targets.Count > 0 && _targets.All(t => t.State == TargetState.Hit);

        public int ActiveCount => _targets.Count(t => t.State == TargetState.Active);

        /// <summary>Restores every target to a fresh Active state (new round / re-entering a mode).</summary>
        public void ResetAll()
        {
            foreach (var target in _targets)
            {
                target.Reset();
            }
        }
    }
}
