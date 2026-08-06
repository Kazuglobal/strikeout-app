using System;
using Strikeout.Config;
using Strikeout.Core;
using Strikeout.Networking;
using UnityEngine;

namespace Strikeout.Modes
{
    /// <summary>
    /// Mode 1: Basic mode (1 player) — RFP 5 game modes ①, docs/05_game_design.md 5.5.1,
    /// docs/10_canonical_decisions.md 10.4 (regulation pitch count = 10, canonical).
    ///
    /// Goal: strike all 9 targets of a 3x3 <see cref="TargetGrid"/> within the regulation pitch
    /// count (<see cref="ModesConfigDto.BallCount"/>, default 10). The round ends when either the
    /// grid is fully extinguished or the pitch count is exhausted (docs/05_game_design.md 5.5.1:
    /// "残球0 もしくは 9的全消灯 で終了").
    ///
    /// Pitch accounting follows docs/05_game_design.md 5.5.1's per-outcome rule: a HIT or a
    /// HIT_DEAD (re-hit of an already-extinguished target, outside its debounce window) each
    /// consume a real-world pitch; a MISS_OUT (cell == -1, outside the active grid) or a
    /// DEBOUNCED re-hit (sensor noise within the cell debounce window) do not. This simplified
    /// 3-state target model (see Core/Target.cs) has no separate "MISS_WALL" outcome distinct
    /// from MISS_OUT — the sensor service already resolves every in-grid impact to a concrete
    /// cell id, so "hit the wall but not a target" cannot occur once cell is in range.
    ///
    /// Same-throw grouping: docs/05_game_design.md 5.5.1's end-case note allows a single physical
    /// throw to surface as more than one simultaneous HitEvent (e.g. a graze/bounce touching two
    /// cells in the same scan). Per this task's contract, such simultaneous consuming outcomes may
    /// be folded into a single consumed pitch while still crediting each cell hit individually;
    /// this is implemented via a short capture-time proximity window (see
    /// <see cref="SamePitchWindowMs"/>) rather than by inspecting HitEvent.ClusterSize, since
    /// cluster_size describes scan-point density of a single cluster, not cross-event grouping.
    ///
    /// DEPENDENCY ASSUMPTION (mirrors Strikeout.Modes.TimeAttackMode): Strikeout.Networking.HitEventDto
    /// exposes at least TCaptureMs (long, OS-uptime ms), U and V (int, projected pixels 0-1919 /
    /// 0-1199) alongside Cell, matching the canonical /hit OSC payload (docs/10_canonical_decisions.md
    /// 10.1). Strikeout.Config.ModesConfigDto is assumed to expose BallCount (int, default 10),
    /// mirroring Strikeout.Shared.Config.ModesConfig on the SensorService side. If the concrete DTO
    /// shapes differ, only the field accesses below need to change.
    /// </summary>
    public sealed class BasicMode : IGameMode
    {
        /// <summary>Cell-level re-hit debounce (docs/10_canonical_decisions.md 10.4: 150ms), distinct
        /// from same-throw grouping below.</summary>
        private const int CellDebounceMs = 150;

        /// <summary>
        /// Capture-time proximity window used to fold simultaneous multi-cell consuming outcomes
        /// (HIT / HIT_DEAD) from the same physical throw into a single consumed pitch. Chosen well
        /// above one scan cycle (~25ms, docs/12_sensor_prototype_plan.md) and the 150ms cell
        /// debounce, but far below the multi-second cadence of real human pitches.
        /// </summary>
        private const long SamePitchWindowMs = 200;

        /// <summary>Flat points awarded per scoring hit before the combo multiplier
        /// (docs/05_game_design.md 5.5.1: scorePerHit = 100).</summary>
        private const int ScorePerHit = 100;

        /// <summary>Maximum center-accuracy bonus added to a scoring hit
        /// (docs/05_game_design.md 5.5.1: centerBonus = round(50 * centerAccuracy)).</summary>
        private const float MaxCenterBonus = 50f;

        /// <summary>All-clear bonus awarded once every target is extinguished
        /// (docs/05_game_design.md 5.5.1: allClearBonus = 1000).</summary>
        private const int AllClearBonus = 1000;

        /// <summary>Points awarded per pitch left unused when the grid is fully cleared
        /// (docs/05_game_design.md 5.5.1: ballBonus = remainingBalls * 200).</summary>
        private const int RemainingBallBonusEach = 200;

        private readonly TargetGrid _grid;
        private readonly ScoreManager _scoreManager;
        private readonly ModesConfigDto _config;

        private long _lastConsumedTCaptureMs = long.MinValue;
        private bool _completionBonusAwarded;

        public BasicMode(TargetGrid grid, ScoreManager scoreManager, ModesConfigDto config = null)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));
            _scoreManager = scoreManager ?? throw new ArgumentNullException(nameof(scoreManager));
            _config = config ?? new ModesConfigDto();
        }

        public string Key => "basic";

        /// <summary>Regulation pitch count for this run (task contract: ModesConfigDto.BallCount, default 10).</summary>
        public int BallCount => _config.BallCount;

        /// <summary>Pitches consumed so far this run (mirrors <see cref="ScoreManager.BallsThrown"/>).</summary>
        public int PitchesThrown => _scoreManager.BallsThrown;

        /// <summary>Pitches left before the regulation count is exhausted; never negative.</summary>
        public int RemainingBalls => Mathf.Max(0, BallCount - PitchesThrown);

        /// <summary>Targets struck so far this run (mirrors <see cref="ScoreManager.Hits"/>).</summary>
        public int TargetsHit => _scoreManager.Hits;

        /// <summary>Round ends once every target is extinguished or the pitch count is exhausted
        /// (docs/05_game_design.md 5.5.1).</summary>
        public bool IsComplete => _grid.AllExtinguished || PitchesThrown >= BallCount;

        /// <summary>Raised once a scoring hit is applied: (cellId, points awarded including combo multiplier).</summary>
        public event Action<int, int> HitScored;

        /// <summary>Raised once, the moment every target in the grid becomes extinguished (all-clear).</summary>
        public event Action AllTargetsCleared;

        public void OnEnter()
        {
            _grid.ResetAll();
            _scoreManager.BeginMode(Key);
            _lastConsumedTCaptureMs = long.MinValue;
            _completionBonusAwarded = false;
        }

        public void OnHit(HitEventDto hit, int cell)
        {
            if (IsComplete)
            {
                // Round already decided (e.g. the 9th target cleared this scan): discard any
                // trailing same-scan events (docs/05_game_design.md 5.5.1 end-case).
                return;
            }

            if (!_grid.TryGetTarget(cell, out var target))
            {
                // MISS_OUT: cell == -1 (outside the active grid) or an id from a different layout.
                // Non-consuming, no score, combo untouched (docs/05_game_design.md 5.5.1: "MISS_OUT・
                // DEBOUNCEDは非消費").
                return;
            }

            var resolution = target.RegisterHit(hit.TCaptureMs, CellDebounceMs);

            switch (resolution)
            {
                case HitResolution.Debounced:
                    // Sensor noise re-triggering an already-extinguished cell inside the debounce
                    // window: fully ignored, no pitch consumed.
                    return;

                case HitResolution.HitDead:
                    ConsumePitch(hit.TCaptureMs);
                    _scoreManager.RegisterComboBreak();
                    return;

                case HitResolution.Hit:
                    ConsumePitch(hit.TCaptureMs);
                    var basePoints = ScorePerHit + CenterBonus(hit, target);
                    var awarded = _scoreManager.RegisterHit(basePoints);
                    HitScored?.Invoke(cell, awarded);

                    if (_grid.AllExtinguished)
                    {
                        AwardCompletionBonus();
                    }

                    return;

                default:
                    throw new ArgumentOutOfRangeException(nameof(resolution), resolution, "Unhandled HitResolution.");
            }
        }

        public void OnTick(float deltaTime)
        {
            // Basic mode has no time-based mechanic (docs/05_game_design.md 5.5.1); all state
            // transitions are driven purely by OnHit outcomes.
        }

        public void OnExit()
        {
            _lastConsumedTCaptureMs = long.MinValue;
        }

        /// <summary>
        /// Groups consuming outcomes (HIT / HIT_DEAD) that land within <see cref="SamePitchWindowMs"/>
        /// of each other into a single consumed pitch, while callers still credit each cell hit
        /// individually. Registers a brand-new pitch with <see cref="ScoreManager"/> only when the
        /// gap exceeds the window.
        /// </summary>
        private void ConsumePitch(long tCaptureMs)
        {
            var isNewPitch = _lastConsumedTCaptureMs == long.MinValue ||
                Math.Abs(tCaptureMs - _lastConsumedTCaptureMs) > SamePitchWindowMs;

            if (isNewPitch)
            {
                _scoreManager.RegisterThrow();
            }

            _lastConsumedTCaptureMs = tCaptureMs;
        }

        /// <summary>
        /// Center-accuracy bonus for a scoring hit (docs/05_game_design.md 5.5.1: centerBonus =
        /// round(50 * centerAccuracy)). centerAccuracy is 1.0 at the target's center and falls off
        /// linearly to 0.0 at the edge of its projected-pixel cell (half of the smaller cell
        /// dimension is used as the effective radius).
        /// </summary>
        private static int CenterBonus(HitEventDto hit, Target target)
        {
            var maxRadius = Mathf.Min(target.CellRect.width, target.CellRect.height) * 0.5f;
            if (maxRadius <= 0f)
            {
                return 0;
            }

            var hitPoint = new Vector2(hit.U, hit.V);
            var distance = Vector2.Distance(hitPoint, target.Center);
            var centerAccuracy = Mathf.Clamp01(1f - (distance / maxRadius));
            return Mathf.RoundToInt(MaxCenterBonus * centerAccuracy);
        }

        private void AwardCompletionBonus()
        {
            if (_completionBonusAwarded)
            {
                return;
            }

            _completionBonusAwarded = true;
            _scoreManager.AddBonus(AllClearBonus + (RemainingBalls * RemainingBallBonusEach));
            AllTargetsCleared?.Invoke();
        }
    }
}
