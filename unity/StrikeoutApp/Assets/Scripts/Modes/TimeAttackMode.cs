using System;
using System.Collections.Generic;
using Strikeout.Core;
using Strikeout.Networking;

namespace Strikeout.Modes
{
    /// <summary>
    /// Mode 4: Time Attack (1 player) — RFP 5 game modes (4), docs/05_game_design.md 5.5.4,
    /// docs/08_requirements_traceability.md GM-04.
    ///
    /// Score accumulates for every accepted hit for a fixed time limit (default 60s per
    /// docs/05_game_design.md 5.5.4, constructor-configurable; callers may still wire an
    /// override from <c>Strikeout.Shared.Config</c>/modes.yaml). A struck target goes dark and respawns
    /// (becomes Active again) after <see cref="RespawnDelaySeconds"/> (default 4s, field-mutable)
    /// so players can keep scoring against the same 3x3 layout for the whole run. Consecutive
    /// scoring hits build a combo that <see cref="Strikeout.Core.ScoreManager"/> converts into a
    /// multiplier (docs/05_game_design.md 5.4.4 combo table); a wasted hit (already-dark target,
    /// or outside the active grid) breaks the combo without ending the run.
    ///
    /// DEPENDENCY ASSUMPTION: <c>Strikeout.Networking.HitEventDto</c> is a struct/record exposing
    /// at least <c>TCaptureMs</c> (long, OS-uptime ms — see docs/10_canonical_decisions.md 10.1)
    /// alongside the fields already relied on elsewhere in Strikeout.Core (e.g. <c>Cell</c>, per
    /// ModeManager.HandleHit). This mirrors the canonical `/hit` OSC payload; if the concrete DTO
    /// names differ, only the two <see cref="OnHit"/> field accesses below need to change.
    /// </summary>
    public sealed class TimeAttackMode : IGameMode
    {
        /// <summary>Cell-level re-hit debounce (docs/10_canonical_decisions.md 10.4: 150ms), distinct
        /// from the (much longer) game-design respawn delay below.</summary>
        private const int CellDebounceMs = 150;

        private readonly TargetGrid _grid;
        private readonly ScoreManager _scoreManager;

        /// <summary>Pending respawns: cellId -> seconds remaining until the target goes Active again.</summary>
        private readonly Dictionary<int, float> _pendingRespawns = new();

        private bool _finalRushRaised;

        public TimeAttackMode(TargetGrid grid, ScoreManager scoreManager, float timeLimitSeconds = 60f)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));
            _scoreManager = scoreManager ?? throw new ArgumentNullException(nameof(scoreManager));

            if (timeLimitSeconds <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(timeLimitSeconds), timeLimitSeconds,
                    "Time limit must be positive.");
            }

            TimeLimitSeconds = timeLimitSeconds;
            RemainingSeconds = timeLimitSeconds;
        }

        public string Key => "timeAttack";

        /// <summary>Configured run length in seconds (constructor-fixed for the current run).</summary>
        public float TimeLimitSeconds { get; }

        /// <summary>Seconds left in the current run; clamped to zero once the run ends.</summary>
        public float RemainingSeconds { get; private set; }

        /// <summary>Seconds a struck target stays dark before respawning (default 4s, field-mutable).</summary>
        public float RespawnDelaySeconds { get; set; } = 4f;

        /// <summary>Flat points awarded per scoring hit before the combo multiplier is applied
        /// (docs/04_software_architecture.md modes.yaml id 4: scorePerHit=100). Field-mutable so a
        /// later position-weighted scoring table (docs/05_game_design.md 5.5.4) can be layered on
        /// without touching this mode's public shape.</summary>
        public int BaseScorePerHit { get; set; } = 100;

        /// <summary>Threshold (seconds remaining) at which the "final rush" presentation cue fires once
        /// (docs/05_game_design.md 5.5.4 FINAL_RUSH state, canonical default 10s).</summary>
        public float FinalRushThresholdSeconds { get; set; } = 10f;

        public bool IsComplete { get; private set; }

        /// <summary>Raised once a scoring hit is applied: (cellId, points awarded including combo multiplier).</summary>
        public event Action<int, int> HitScored;

        /// <summary>Raised when a previously-struck target becomes Active again.</summary>
        public event Action<int> TargetRespawned;

        /// <summary>Raised once when RemainingSeconds first crosses <see cref="FinalRushThresholdSeconds"/>.</summary>
        public event Action FinalRushEntered;

        /// <summary>Raised once when the timer reaches zero and the run ends.</summary>
        public event Action TimeExpired;

        public void OnEnter()
        {
            _grid.ResetAll();
            _pendingRespawns.Clear();
            _scoreManager.BeginMode(Key);

            RemainingSeconds = TimeLimitSeconds;
            IsComplete = false;
            _finalRushRaised = false;
        }

        public void OnHit(HitEventDto hit, int cell)
        {
            if (IsComplete)
            {
                // Run already ended (docs/05_game_design.md 5.5.4 end case): a hit whose
                // t_capture_ms lands after time-up is discarded, not scored.
                return;
            }

            _scoreManager.RegisterThrow();

            if (!_grid.TryGetTarget(cell, out var target))
            {
                // cell == -1 (outside active grid) or an id from a different layout: wasted throw.
                _scoreManager.RegisterComboBreak();
                return;
            }

            var resolution = target.RegisterHit(hit.TCaptureMs, CellDebounceMs);
            switch (resolution)
            {
                case HitResolution.Hit:
                    var awarded = _scoreManager.RegisterHit(BaseScorePerHit);
                    HitScored?.Invoke(cell, awarded);
                    ScheduleRespawn(cell);
                    break;

                case HitResolution.HitDead:
                    // Re-hit of a target that is still dark (respawn not yet due): no score, breaks combo.
                    _scoreManager.RegisterComboBreak();
                    break;

                case HitResolution.Debounced:
                    // Sensor-level duplicate within the cell debounce window: ignore entirely, no
                    // throw penalty in spirit, but RegisterThrow above already matches
                    // docs/05_game_design.md's "every accepted impact consumes a pitch" model.
                    break;
            }
        }

        public void OnTick(float deltaTime)
        {
            if (IsComplete)
            {
                return;
            }

            TickRespawns(deltaTime);

            RemainingSeconds -= deltaTime;

            if (!_finalRushRaised && RemainingSeconds <= FinalRushThresholdSeconds)
            {
                _finalRushRaised = true;
                FinalRushEntered?.Invoke();
            }

            if (RemainingSeconds <= 0f)
            {
                RemainingSeconds = 0f;
                IsComplete = true;
                TimeExpired?.Invoke();
            }
        }

        public void OnExit()
        {
            _pendingRespawns.Clear();
        }

        private void ScheduleRespawn(int cellId)
        {
            _pendingRespawns[cellId] = RespawnDelaySeconds;
        }

        private void TickRespawns(float deltaTime)
        {
            if (_pendingRespawns.Count == 0)
            {
                return;
            }

            List<int> ready = null;
            var keys = new List<int>(_pendingRespawns.Keys);
            foreach (var cellId in keys)
            {
                var remaining = _pendingRespawns[cellId] - deltaTime;
                if (remaining <= 0f)
                {
                    (ready ??= new List<int>()).Add(cellId);
                }
                else
                {
                    _pendingRespawns[cellId] = remaining;
                }
            }

            if (ready == null)
            {
                return;
            }

            foreach (var cellId in ready)
            {
                _pendingRespawns.Remove(cellId);

                if (_grid.TryGetTarget(cellId, out var target))
                {
                    target.Reset();
                    TargetRespawned?.Invoke(cellId);
                }
            }
        }
    }
}
