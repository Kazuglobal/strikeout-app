using System;
using UnityEngine;
using Strikeout.Core;
using Strikeout.Networking;

namespace Strikeout.Modes
{
    /// <summary>
    /// Mode 3: designated target-call mode (1 player) — RFP 5 game modes (3), docs/05_game_design.md
    /// 5.5.3. The screen designates exactly one of the nine 3x3 targets at a time; the player is
    /// scored on hit accuracy against that single target (center precision + consecutive-correct
    /// combo), not on clearing the whole grid.
    ///
    /// This type only consumes the already-decoded <see cref="HitEventDto"/> handed to it by
    /// <see cref="ModeManager"/>; it never re-parses OSC or re-derives <c>cell</c> from (u,v) itself
    /// (docs/05_game_design.md 5.2.4: cell resolution belongs to the sensor service). The `/hit` and
    /// `/heartbeat` wire schemas those DTOs originate from are fixed by
    /// docs/10_canonical_decisions.md 10.1 and must not be altered here.
    ///
    /// DEPENDENCY ASSUMPTION (Strikeout.Networking / Strikeout.Config Unity assemblies are authored
    /// by other parallel agents): <see cref="HitEventDto"/> exposes Seq/TCaptureMs/U/V/XWallMm/
    /// YWallMm/Cell/ClusterSize/Confidence mirroring Strikeout.Shared.HitEvent exactly
    /// (docs/10_canonical_decisions.md 10.1); this mirrors the same assumption already made by
    /// Core/IGameMode.cs and Core/ModeManager.cs. If the concrete shape differs once that file
    /// lands, only <see cref="ComputeCenterAccuracy"/> below needs updating.
    ///
    /// UNLIKE Strikeout.Modes.BasicMode/DifficultyMode, this mode never calls
    /// <see cref="Target.RegisterHit"/> and never permanently extinguishes a <see cref="Target"/>:
    /// the same physical cell is re-designated across later prompts (docs/05_game_design.md 5.5.3
    /// re-designation), so target lifecycle stays Active for the whole session and "designated vs
    /// not" is tracked purely by this mode's own <see cref="DesignatedCellId"/>, independent of
    /// <see cref="TargetState"/>. Cell-level re-hit debounce (10.4: 150ms) is therefore not
    /// re-applied client-side here either, since it is not needed to disambiguate hit outcomes the
    /// way the extinguish-based modes require.
    /// </summary>
    public sealed class TargetCallMode : IGameMode
    {
        private enum Phase
        {
            /// <summary>Designated target just chosen; a short zoom-in presentation is playing and
            /// hits are not yet judged (docs/05_game_design.md 5.5.3 mermaid: SHOW_PROMPT, 600ms).</summary>
            ShowPrompt,

            /// <summary>Presentation finished; hits are being judged against the designated cell
            /// (mermaid: AWAIT).</summary>
            Await
        }

        /// <summary>Base points per correct hit before the center-accuracy and combo factors
        /// (docs/05_game_design.md 5.5.3 scoring formula: <c>base = 100</c>). A formula constant,
        /// not a staff-tunable parameter, so it is not exposed via <see cref="TargetCallModeConfig"/>.</summary>
        private const int BaseScore = 100;

        /// <summary>Flat penalty applied per wrong hit (docs/05_game_design.md 5.5.3: <c>missPenalty = -50</c>).</summary>
        private const int MissPenalty = -50;

        private readonly TargetGrid _grid;
        private readonly ScoreManager _scoreManager;
        private readonly TargetCallModeConfig _config;

        // Fully-qualified System.Random: this file has both `using System;` and `using UnityEngine;`
        // in scope, so the bare identifier `Random` is ambiguous (CS0104) between System.Random and
        // the static UnityEngine.Random class (see Modes/RevealMode.cs, which sidesteps the same
        // ambiguity by always qualifying it as UnityEngine.Random).
        private readonly System.Random _random;

        private Phase _phase;
        private float _showPromptTimer;
        private float _promptTimer;
        private int _previousDesignatedCellId = -1;
        private int _skipCount;
        private bool _isComplete;

        /// <summary>Buffered non-designated hit awaiting possible supersession by a same-scan
        /// designated hit (docs/05_game_design.md 5.5.3 edge case: "指定的と非指定的の同時命中
        /// （1走査に複数クラスタ）: 指定的のHITを優先採用し正解確定、同走査の他クラスタは誤爆判定せず無視").
        /// Null when nothing is buffered.</summary>
        private long? _pendingWrongTCaptureMs;
        private int _pendingWrongCell;
        private float _pendingWrongAgeSec;

        /// <summary>How long a buffered wrong hit is held waiting for a same-scan designated hit to
        /// arrive before it is treated as final. Covers cross-frame arrival jitter between clusters
        /// belonging to the same LiDAR scan; not part of the canonical parameter set, kept small and
        /// well under the 150ms cell debounce window (docs/10_canonical_decisions.md 10.4) so it
        /// never masks a genuinely new, later hit.</summary>
        private const float PendingWrongGraceSec = 0.05f;

        /// <inheritdoc />
        public string Key => "designated";

        /// <summary>1-based index of the prompt currently shown/awaited (HUD "お題 n/総数"); 0 before
        /// <see cref="OnEnter"/> has run.</summary>
        public int PromptIndex { get; private set; }

        /// <summary>Total number of prompts this session will present (docs/05_game_design.md 5.7:
        /// staff-tunable <c>modes.designated.promptCount</c>).</summary>
        public int PromptCount => _config.PromptCount;

        /// <summary>Row-major cell id of the currently designated target, or -1 before the first
        /// prompt has been shown / after the session completes.</summary>
        public int DesignatedCellId { get; private set; } = -1;

        /// <summary>Consecutive correct hits (HUD "連続正解"); mirrors <see cref="ScoreManager.Combo"/>
        /// so combo state has a single source of truth shared with the common combo table
        /// (docs/05_game_design.md 5.4.4).</summary>
        public int ConsecutiveCorrect => _scoreManager.Combo;

        /// <summary>Correct-hit accuracy in [0,100] (HUD "精度%"): <c>correct / (correct + wrong) * 100</c>
        /// per docs/05_game_design.md 5.5.3, backed directly by <see cref="ScoreManager.HitRate"/>
        /// (Hits / BallsThrown) rather than a duplicate counter. Timed-out/skipped prompts are not
        /// counted in either bucket, matching the documented formula.</summary>
        public float Accuracy => _scoreManager.HitRate * 100f;

        /// <summary>Prompts that expired via <c>promptTimeoutSec</c> without any hit being registered
        /// at all (docs/05_game_design.md 5.5.3: "スキップ（不正解扱い）"). Tracked separately from
        /// <see cref="Accuracy"/>'s correct/wrong buckets since a skip is not an actual thrown hit.</summary>
        public int SkipCount => _skipCount;

        /// <summary>Seconds remaining before the current prompt times out; 0 while
        /// <c>promptTimeoutSec</c> is disabled (&lt;= 0, the documented "OFF" option).</summary>
        public float PromptTimeRemainingSec =>
            _config.PromptTimeoutSec <= 0f ? 0f : Mathf.Max(0f, _config.PromptTimeoutSec - _promptTimer);

        /// <inheritdoc />
        public bool IsComplete => _isComplete;

        /// <summary>Raised whenever a new prompt is presented: (1-based prompt index, designated cell id).</summary>
        public event Action<int, int> PromptShown;

        /// <summary>Raised when the designated target is hit: (designated cell id, awarded points).</summary>
        public event Action<int, int> Correct;

        /// <summary>Raised when a non-designated active cell is hit: (hit cell id).</summary>
        public event Action<int> Wrong;

        /// <summary>Raised when a prompt expires with no (or no further) hit registered against it.</summary>
        public event Action PromptTimedOut;

        public TargetCallMode(TargetGrid grid, ScoreManager scoreManager, TargetCallModeConfig config = null, System.Random random = null)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));
            _scoreManager = scoreManager ?? throw new ArgumentNullException(nameof(scoreManager));

            if (_grid.Targets.Count == 0)
            {
                throw new ArgumentException("TargetCallMode requires a non-empty TargetGrid.", nameof(grid));
            }

            _config = config ?? new TargetCallModeConfig();
            _random = random ?? new System.Random();
        }

        /// <inheritdoc />
        public void OnEnter()
        {
            _grid.ResetAll();
            _scoreManager.BeginMode(Key);

            PromptIndex = 0;
            DesignatedCellId = -1;
            _previousDesignatedCellId = -1;
            _skipCount = 0;
            _pendingWrongTCaptureMs = null;
            _isComplete = false;

            AdvancePrompt();
        }

        /// <inheritdoc />
        public void OnHit(HitEventDto hit, int cell)
        {
            if (_isComplete)
            {
                return;
            }

            // A buffered miss from an earlier scan that was never superseded by a same-scan
            // designated hit is now final, since this hit belongs to a later scan.
            if (_pendingWrongTCaptureMs.HasValue && hit.TCaptureMs != _pendingWrongTCaptureMs.Value)
            {
                FlushPendingWrong();
            }

            if (_phase != Phase.Await)
            {
                // Hit landed during the SHOW_PROMPT zoom-in window, or after completion; not judged.
                return;
            }

            if (!_grid.TryGetTarget(cell, out _))
            {
                // MISS_OUT (cell == -1, outside the active grid) or an id from a mismatched layout:
                // not a hit on any target in this grid at all, so it is neither correct nor wrong
                // (mirrors the MISS_OUT handling in Strikeout.Modes.BasicMode/DifficultyMode).
                return;
            }

            if (cell == DesignatedCellId)
            {
                // Designated hit always wins over any buffered same-scan miss (edge case above).
                _pendingWrongTCaptureMs = null;
                HandleCorrect(hit);
                return;
            }

            // Buffer rather than resolve immediately: a designated hit from the very same scan
            // (same t_capture_ms) may still be on its way and must take priority.
            _pendingWrongTCaptureMs = hit.TCaptureMs;
            _pendingWrongCell = cell;
        }

        /// <inheritdoc />
        public void OnTick(float deltaTime)
        {
            if (_isComplete)
            {
                return;
            }

            if (_pendingWrongTCaptureMs.HasValue)
            {
                _pendingWrongAgeSec += deltaTime;
                if (_pendingWrongAgeSec >= PendingWrongGraceSec)
                {
                    FlushPendingWrong();
                }
            }

            if (_phase == Phase.ShowPrompt)
            {
                _showPromptTimer += deltaTime;
                if (_showPromptTimer >= _config.ShowPromptDurationSec)
                {
                    _phase = Phase.Await;
                }

                return;
            }

            if (_config.PromptTimeoutSec <= 0f)
            {
                // promptTimeoutSec "OFF" (docs/05_game_design.md 5.7 range: 4-15/off): no auto-skip.
                return;
            }

            // NOTE (docs/05_game_design.md 5.5.3 edge case): a hit whose t_capture_ms precedes the
            // timeout instant should win a same-frame race against the timeout. This mode resolves
            // that race correctly whenever ModeManager delivers the hit (OnHit) before the tick
            // (OnTick) within the frame, since AdvancePrompt() from HandleCorrect resets _promptTimer
            // before this check runs. A precise resolution independent of call order would require
            // comparing hit.TCaptureMs against a recorded OS-uptime deadline (docs 10.1
            // GetTickCount64 clock) once a shared Unity-side clock accessor exists; until then this
            // local Time.deltaTime-accumulated timer is the simplest correct-in-the-common-case choice.
            _promptTimer += deltaTime;
            if (_promptTimer >= _config.PromptTimeoutSec)
            {
                HandleTimeout();
            }
        }

        /// <inheritdoc />
        public void OnExit()
        {
            _pendingWrongTCaptureMs = null;
        }

        private void HandleCorrect(HitEventDto hit)
        {
            _scoreManager.RegisterThrow();

            var target = _grid.GetTarget(DesignatedCellId);
            var centerAccuracy = ComputeCenterAccuracy(hit, target);
            var basePoints = (int)Math.Round(BaseScore * (0.5 + (0.5 * centerAccuracy)), MidpointRounding.AwayFromZero);
            var awarded = _scoreManager.RegisterHit(basePoints);

            Correct?.Invoke(DesignatedCellId, awarded);
            AdvancePrompt();
        }

        private void ScoreMissedHit(int missedCell)
        {
            _scoreManager.RegisterThrow();
            _scoreManager.AddBonus(MissPenalty);
            _scoreManager.RegisterComboBreak();
            Wrong?.Invoke(missedCell);
        }

        private void FlushPendingWrong()
        {
            var missedCell = _pendingWrongCell;
            _pendingWrongTCaptureMs = null;
            _pendingWrongAgeSec = 0f;

            ScoreMissedHit(missedCell);

            if (_config.MissAdvances)
            {
                AdvancePrompt();
            }
        }

        private void HandleTimeout()
        {
            if (_pendingWrongTCaptureMs.HasValue)
            {
                var missedCell = _pendingWrongCell;
                _pendingWrongTCaptureMs = null;
                _pendingWrongAgeSec = 0f;
                ScoreMissedHit(missedCell);
            }
            else
            {
                // No hit at all landed before the deadline; still breaks the combo streak
                // (docs/05_game_design.md 5.4.4 common combo table applies to any non-hit outcome).
                _scoreManager.RegisterComboBreak();
            }

            _skipCount++;
            PromptTimedOut?.Invoke();
            AdvancePrompt(); // TIMEOUT --> NEXT unconditionally, regardless of missAdvances.
        }

        private void AdvancePrompt()
        {
            _showPromptTimer = 0f;
            _promptTimer = 0f;
            _phase = Phase.ShowPrompt;

            PromptIndex++;
            if (PromptIndex > _config.PromptCount)
            {
                _isComplete = true;
                DesignatedCellId = -1;
                return;
            }

            _previousDesignatedCellId = DesignatedCellId;
            DesignatedCellId = PickNextDesignatedCell();
            PromptShown?.Invoke(PromptIndex, DesignatedCellId);
        }

        private int PickNextDesignatedCell()
        {
            var targets = _grid.Targets;

            if (targets.Count == 1 || !_config.AvoidImmediateRepeat)
            {
                return targets[_random.Next(targets.Count)].CellId;
            }

            int cellId;
            do
            {
                cellId = targets[_random.Next(targets.Count)].CellId;
            }
            while (cellId == _previousDesignatedCellId);

            return cellId;
        }

        /// <summary>
        /// <c>centerAccuracy = clamp(1 - dist/hitRadius, 0, 1)</c> (docs/05_game_design.md 5.5.3),
        /// using the projected-pixel distance from the hit to the designated target's cell center
        /// and the canonical Normal-difficulty hit radius (docs/05_game_design.md 5.7:
        /// <c>input.hitRadiusPx = 120</c>). <see cref="Core.Target"/> itself carries no radius field
        /// (it is a rect-tile target whose cell membership is already resolved upstream), so the
        /// radius is this mode's own presentation-facing constant rather than read off the target.
        /// </summary>
        private float ComputeCenterAccuracy(HitEventDto hit, Target target)
        {
            var center = target.Center;
            var dx = hit.U - center.x;
            var dy = hit.V - center.y;
            var distance = Mathf.Sqrt((dx * dx) + (dy * dy));
            return Mathf.Clamp01(1f - (distance / _config.HitRadiusPx));
        }
    }

    /// <summary>
    /// Staff-tunable parameters for <see cref="TargetCallMode"/>
    /// (docs/05_game_design.md 5.5.3 difficulty table, 5.7 <c>settings.json</c>
    /// <c>modes.designated</c> block).
    /// </summary>
    public sealed class TargetCallModeConfig
    {
        /// <summary>Number of designated-target prompts in a full session
        /// (default 15 per docs/05_game_design.md 5.5.3/5.7).</summary>
        public int PromptCount { get; init; } = 15;

        /// <summary>Per-prompt time limit in seconds; &lt;= 0 disables the timeout entirely
        /// (docs/05_game_design.md 5.7 range: 4-15/off).</summary>
        public float PromptTimeoutSec { get; init; } = 8f;

        /// <summary>When true, a wrong (non-designated) hit still advances to the next prompt; when
        /// false (default/canonical), the same designated target is re-awaited until a correct hit
        /// or the per-prompt timeout.</summary>
        public bool MissAdvances { get; init; }

        /// <summary>When true (default), the next designated cell is never the same as the previous
        /// one (docs/05_game_design.md 5.5.3: "同一的連続回避").</summary>
        public bool AvoidImmediateRepeat { get; init; } = true;

        /// <summary>Zoom-in presentation duration before a newly designated target starts accepting
        /// judged hits (docs/05_game_design.md 5.5.3 mermaid: SHOW_PROMPT, 600ms).</summary>
        public float ShowPromptDurationSec { get; init; } = 0.6f;

        /// <summary>Hit-radius in projected pixels used for the center-accuracy score term
        /// (docs/05_game_design.md 5.7 canonical Normal-difficulty default: <c>input.hitRadiusPx = 120</c>).</summary>
        public float HitRadiusPx { get; init; } = 120f;
    }
}
