// NOTE: the /hit and /heartbeat OSC schemas (address, argument order/types, OS-uptime-ms clock)
// must match the canonical contract in docs/10_canonical_decisions.md 10.1. This file does not
// speak OSC directly; it only consumes the already-decoded HitEventDto handed to it by
// ModeManager, but the payload's shape (and the fact that it carries no playerId, 10.3) still
// derives from that same contract.

using System;
using System.Linq;
using UnityEngine;
using Strikeout.Config;
using Strikeout.Core;
using Strikeout.Networking;

namespace Strikeout.Modes
{
    /// <summary>
    /// Mode 5: Illustration reveal mode, cooperative / multi-player (RFP 4-(5);
    /// docs/05_game_design.md 5.5.5, 5.2.3).
    ///
    /// A 5x5 (25-cell) target grid covers a single hidden background illustration; each cell is
    /// a "shutter" for the corresponding illustration tile. Every accepted hit extinguishes the
    /// struck cell's target, progressively revealing the tile behind it. Hits carry no player
    /// identity (docs/10_canonical_decisions.md 10.3: anonymous, cooperative play) -- progress is
    /// purely cell-based team state, exactly like the debounce model shared by every other mode.
    ///
    /// Round lifecycle:
    /// - <see cref="OnEnter"/> draws one illustration key at random from
    ///   <see cref="ModesConfigDto.RevealBackgroundKeys"/> (avoiding an immediate repeat of the
    ///   previous round's key, per docs/05_game_design.md 5.5.5's "no-repeat" illustration
    ///   cycling) and builds a fresh 25-target grid, all 25 targets tagged with that same key
    ///   (one image covered by 25 shutters, not 25 different illustrations).
    /// - <see cref="OnHit"/> resolves each accepted hit against the struck cell's
    ///   <see cref="Target"/> using the shared HIT / HIT_DEAD / DEBOUNCED / MISS_OUT outcome
    ///   model (docs/05_game_design.md 5.2.4, 374): HIT scores and consumes the pitch; HIT_DEAD
    ///   (re-hit of an already-cleared tile) is scoreless but still consumes the pitch and breaks
    ///   combo; DEBOUNCED (second near-simultaneous hit on the same tile within
    ///   <c>cellCooldownMs</c>) and MISS_OUT (outside the active grid) are both ignored entirely
    ///   and are NOT consumed.
    /// - <see cref="IsComplete"/> becomes true the moment all 25 cells have been struck at least
    ///   once (<see cref="TargetGrid.AllExtinguished"/>), at which point
    ///   <see cref="IsClearCelebrationPending"/> is raised for the presentation layer to play the
    ///   completion animation (docs/05_game_design.md 5.5.5 ART_CLEAR -&gt; CELEBRATE). Continuous
    ///   "endless" replay across multiple illustrations (CELEBRATE -&gt; LOAD_ART) is intentionally
    ///   left to a higher-level orchestrator that re-enters this mode; per the IGameMode contract
    ///   (see ModeManager.CheckCompletion), IsComplete signals "ready to leave for Result", so this
    ///   class keeps single-round semantics rather than looping internally.
    ///
    /// Design note (resolves a wording conflict with the task brief, favoring the already-fixed
    /// Target/TargetGrid contract per the "prefer the real files" rule): the task brief describes
    /// clearing a tile as moving it "to Hidden state", but Target.cs's own contract defines
    /// <see cref="TargetState.Hidden"/> as "not part of the currently playable layout" and
    /// <see cref="TargetState.Hit"/> as the terminal "already struck / extinguished" state that
    /// <see cref="TargetGrid.AllExtinguished"/> actually checks. This mode therefore extinguishes
    /// tiles via <see cref="Target.RegisterHit"/> (Active -&gt; Hit), not <see cref="Target.Hide"/>.
    ///
    /// DEPENDENCY ASSUMPTION: Strikeout.Config.ModesConfigDto mirrors
    /// Strikeout.Shared.Config.ModesConfig's shape (BallCount, HardTargetScale,
    /// ModeSelectIdleSec, ResultIdleSec, PlayRetireSec, HeartbeatLostMs, MaintenanceHotkey,
    /// RevealBackgroundKeys: string[]) -- the same shape already assumed by Core/GameStateMachine.cs.
    /// Strikeout.Config.CalibrationConfigDto is assumed per Core/TargetGrid.cs and
    /// Calibration/CalibrationWizardController.cs (ActiveDisplayRect: DisplayRectDto, Grid3x3/
    /// Grid5x5: GridLayoutDto with Rows/Cols/MarginPx). Strikeout.Networking.HitEventDto is
    /// assumed per Core/ModeManager.cs and Core/GameStateMachine.cs, exposing at least
    /// <c>TCaptureMs</c> (long, OS-uptime ms mirroring HitEvent.TCaptureMs) and <c>Cell</c> (int).
    /// If any concrete DTO differs, only this file's field access needs to change.
    /// </summary>
    public sealed class RevealMode : IGameMode
    {
        /// <summary>Stable registration key (docs/05_game_design.md 5.5.5 / modes.yaml "reveal").</summary>
        public const string ModeKey = "reveal";

        /// <summary>Points per tile removal before combo multiplier (docs/05_game_design.md 5.5.5 scoring formula).</summary>
        private const int TileScorePoints = 100;

        /// <summary>Flat bonus awarded once the illustration is fully revealed (docs/05_game_design.md 5.5.5).</summary>
        private const int IllustrationClearBonus = 2000;

        /// <summary>Canonical per-cell hit debounce window (docs/10_canonical_decisions.md 10.4: 150ms).</summary>
        private const int DefaultCellDebounceMs = 150;

        private readonly CalibrationConfigDto _calibrationConfig;
        private readonly ModesConfigDto _modesConfig;
        private readonly ScoreManager _scoreManager;
        private readonly Func<double> _randomSource;
        private readonly int _cellDebounceMs;

        private TargetGrid _grid;
        private string _previousIllustrationKey;
        private bool _roundComplete;
        private bool _clearCelebrationPending;

        /// <inheritdoc />
        public string Key => ModeKey;

        /// <summary>The illustration currently hidden behind the 25-tile grid for this round (e.g. "dinosaur").</summary>
        public string CurrentIllustrationKey { get; private set; }

        /// <summary>Number of cells struck at least once so far this round (0..TotalCellCount).</summary>
        public int RevealedCount => _grid?.Targets.Count(t => t.State == TargetState.Hit) ?? 0;

        /// <summary>Total number of cells in the active grid (25 for the canonical 5x5 layout).</summary>
        public int TotalCellCount => _grid?.Targets.Count ?? 0;

        /// <summary>RevealedCount / TotalCellCount in [0,1]; 0 before the round has started.</summary>
        public float RevealProgressRatio => TotalCellCount == 0 ? 0f : (float)RevealedCount / TotalCellCount;

        /// <summary>
        /// True once the presentation layer should play the illustration-complete celebration
        /// (docs/05_game_design.md 5.5.5 ART_CLEAR -&gt; CELEBRATE). Consume with
        /// <see cref="AcknowledgeClearCelebration"/> so the animation is not re-triggered.
        /// </summary>
        public bool IsClearCelebrationPending => _clearCelebrationPending;

        /// <inheritdoc />
        public bool IsComplete => _roundComplete;

        /// <param name="calibrationConfig">Supplies the active display rect and Grid5x5 layout (margins) used to build the 25-cell grid.</param>
        /// <param name="modesConfig">Supplies the five canonical illustration keys to draw from.</param>
        /// <param name="scoreManager">Shared scoring/combo tracker (docs/05_game_design.md 5.4.4).</param>
        /// <param name="randomSource">Optional deterministic random source in [0,1) for tests; defaults to UnityEngine.Random.value.</param>
        /// <param name="cellDebounceMs">Optional override of the canonical 150ms cell debounce window.</param>
        public RevealMode(
            CalibrationConfigDto calibrationConfig,
            ModesConfigDto modesConfig,
            ScoreManager scoreManager,
            Func<double> randomSource = null,
            int cellDebounceMs = DefaultCellDebounceMs)
        {
            _calibrationConfig = calibrationConfig ?? throw new ArgumentNullException(nameof(calibrationConfig));
            _modesConfig = modesConfig ?? throw new ArgumentNullException(nameof(modesConfig));
            _scoreManager = scoreManager ?? throw new ArgumentNullException(nameof(scoreManager));
            _randomSource = randomSource ?? (() => UnityEngine.Random.value);
            _cellDebounceMs = cellDebounceMs;
        }

        /// <inheritdoc />
        public void OnEnter()
        {
            _scoreManager.BeginMode(ModeKey);

            CurrentIllustrationKey = PickIllustrationKey();
            _previousIllustrationKey = CurrentIllustrationKey;

            var layout = _calibrationConfig.Grid5x5;
            var tileCount = layout.Rows * layout.Cols;
            var illustrationKeys = Enumerable.Repeat(CurrentIllustrationKey, tileCount).ToArray();

            _grid = TargetGrid.Create5x5(_calibrationConfig, illustrationKeys);
            _roundComplete = false;
            _clearCelebrationPending = false;
        }

        /// <inheritdoc />
        public void OnHit(HitEventDto hit, int cell)
        {
            if (_roundComplete || _grid == null)
            {
                return;
            }

            if (!_grid.TryGetTarget(cell, out var target))
            {
                // MISS_OUT (docs/05_game_design.md 5.2.4, line 374): outside the active 5x5 grid
                // (sensor's -1 sentinel, or a stale cell id). Score-exempt and NOT consumed.
                return;
            }

            var resolution = target.RegisterHit(hit.TCaptureMs, _cellDebounceMs);
            switch (resolution)
            {
                case HitResolution.Hit:
                    _scoreManager.RegisterThrow();
                    _scoreManager.RegisterHit(TileScorePoints);
                    break;

                case HitResolution.HitDead:
                    // Re-hit of an already-extinguished tile: no score, but the pitch is still
                    // consumed and the combo streak breaks (docs/05_game_design.md 5.2.4, line 374).
                    _scoreManager.RegisterThrow();
                    _scoreManager.RegisterComboBreak();
                    break;

                case HitResolution.Debounced:
                    // Near-simultaneous second hit on the same tile within cellCooldownMs: ignored
                    // entirely and NOT consumed (docs/05_game_design.md 5.5.5 end case, line 374).
                    break;
            }

            if (!_roundComplete && _grid.AllExtinguished)
            {
                // All-clear (docs/05_game_design.md 5.5.5 end case): transitions straight to
                // ART_CLEAR; any surplus hits from the same scan are simply discarded because
                // _roundComplete now short-circuits OnHit above.
                _scoreManager.AddBonus(IllustrationClearBonus);
                _roundComplete = true;
                _clearCelebrationPending = true;
            }
        }

        /// <inheritdoc />
        public void OnTick(float deltaTime)
        {
            // No per-frame timer in the endless-round variant this mode implements; a future
            // "timed" variant (docs/05_game_design.md 5.5.5 revealMode=timed) would count down a
            // time budget here.
        }

        /// <inheritdoc />
        public void OnExit()
        {
            _clearCelebrationPending = false;
        }

        /// <summary>Consumes the pending clear-celebration flag once the presentation layer has started the animation.</summary>
        public void AcknowledgeClearCelebration() => _clearCelebrationPending = false;

        private string PickIllustrationKey()
        {
            var keys = _modesConfig.RevealBackgroundKeys;
            if (keys == null || keys.Length == 0)
            {
                throw new InvalidOperationException(
                    "ModesConfigDto.RevealBackgroundKeys must contain at least one illustration key.");
            }

            if (keys.Length == 1)
            {
                return keys[0];
            }

            string candidate;
            do
            {
                var index = (int)(_randomSource() * keys.Length);
                if (index < 0 || index >= keys.Length)
                {
                    index = keys.Length - 1; // guards float rounding when randomSource() returns exactly 1.0
                }

                candidate = keys[index];
            } while (candidate == _previousIllustrationKey);

            return candidate;
        }
    }
}
