using System;
using UnityEngine;
using Strikeout.Config;
using Strikeout.Core;
using Strikeout.Networking;

namespace Strikeout.Modes
{
    /// <summary>
    /// The three difficulty tiers selectable for <see cref="DifficultyMode"/>
    /// (RFP 5 game modes (2); docs/05_game_design.md 5.5.2). Fixed for the whole session once the
    /// mode is entered ("難易度途中変更不可（セッション内固定、リザルト後に再選択）").
    /// </summary>
    public enum Difficulty
    {
        Easy,
        Normal,
        Hard
    }

    /// <summary>
    /// Difficulty mode (1 player, RFP 4-(2); docs/05_game_design.md 5.5.2). Same 3x3 layout,
    /// scoring plumbing (<see cref="ScoreManager"/>) and Hit/HitDead/Debounced resolution as the
    /// basic mode (5.5.1), but the *visual* target size, the regulation ball count, and the
    /// per-hit score multiplier vary with <see cref="CurrentDifficulty"/>.
    ///
    /// NOTE (/hit schema): <see cref="OnHit"/> receives the canonical `/hit` OSC payload via
    /// <see cref="HitEventDto"/>, whose 9-argument schema (seq, t_capture_ms, u, v, x_wall_mm,
    /// y_wall_mm, cell, cluster_size, confidence) is fixed by docs/10_canonical_decisions.md 10.1;
    /// this mode must not re-derive `cell` from (u,v) itself (that resolution is owned upstream by
    /// the sensor service / TargetGridMapper, per <see cref="IGameMode"/>'s contract).
    ///
    /// SCOPE NOTE: hit *detection* geometry is untouched by difficulty — a hit's `cell` id keeps
    /// coming from the sensor-resolved, fixed <see cref="TargetGrid"/> cell rectangles (task
    /// contract: "当たり判定はTargetGridMapper側のセル区画のまま"). This mode only changes how large
    /// the target should be *drawn* within its cell, exposed via <see cref="TargetDisplayScale"/>
    /// and <see cref="GetVisualRect"/> for a future rendering/UI layer to bind to. Hard difficulty's
    /// moving-target / timed-respawn behaviour (docs 5.5.2 table: "的生存時間 6.0s(消灯→別位置再点灯)")
    /// is intentionally out of scope here — it would require mutating cell geometry owned by
    /// TargetGrid/Target (Core), which is outside this file's contract.
    ///
    /// DEPENDENCY ASSUMPTION (Config/ModesConfigDto.cs did not exist yet when this file was
    /// written): assumed to mirror src/Strikeout.Shared/Config/ModesConfig.cs field-for-field,
    /// exposing at least <c>int BallCount</c> (canonical regulation ball count, default 10) and
    /// <c>float HardTargetScale</c> (canonical Hard target-size multiplier, 0.70x;
    /// docs/10_canonical_decisions.md 10.4). This is consistent with Core/GameStateMachine.cs's own
    /// existing dependency on `ModesConfigDto` (HeartbeatLostMs/ModeSelectIdleSec/ResultIdleSec/
    /// PlayRetireSec) and its `new ModesConfigDto()` default-construction pattern, reused here.
    ///
    /// DEPENDENCY ASSUMPTION (Networking/HitEventDto.cs did not exist yet when this file was
    /// written): assumed to mirror src/Strikeout.Shared/HitEvent.cs field-for-field (Seq,
    /// TCaptureMs, U, V, XWallMm, YWallMm, Cell, ClusterSize, Confidence), consistent with the
    /// `hit.Cell` usage already present in Core/ModeManager.cs. If the concrete member names differ
    /// once the real type lands, only <see cref="ComputeCenterAccuracy"/> and <see cref="OnHit"/>
    /// need to change.
    /// </summary>
    public sealed class DifficultyMode : IGameMode
    {
        public const string ModeKey = "difficulty";

        /// <summary>Per-cell re-hit debounce window (docs/10_canonical_decisions.md 10.4: cellCooldownMs=150ms).</summary>
        private const int CellDebounceMs = 150;

        /// <summary>All-clear bonus before the difficulty multiplier is applied (docs/05_game_design.md 5.5.1/5.5.2).</summary>
        private const int AllClearBonus = 1000;

        /// <summary>Points awarded per unused ball at completion (docs/05_game_design.md 5.5.1 ballBonus).</summary>
        private const int PerBallBonus = 200;

        // Visual target-size multipliers per difficulty (task contract for this mode). Hard is
        // sourced from the canonical ModesConfigDto.HardTargetScale (0.70x, cross-cutting canonical
        // value per docs/10_canonical_decisions.md 10.4); Easy/Normal have no cross-cutting
        // canonical value, so they are this mode's own in-code defaults.
        private const float EasyTargetScale = 1.0f;
        private const float NormalTargetScale = 0.85f;

        // Regulation ball-count deltas from the canonical base of 10 (docs/05_game_design.md 5.5.2
        // difficulty parameter table: Easy=+2, Normal=+-0, Hard=-2).
        private const int EasyBallCountBonus = 2;
        private const int HardBallCountPenalty = 2;

        // Difficulty-specific score multipliers (docs/05_game_design.md 5.5.2 hitScore formula).
        private const float EasyScoreMultiplier = 1.0f;
        private const float NormalScoreMultiplier = 1.5f;
        private const float HardScoreMultiplier = 2.0f;

        private readonly TargetGrid _grid;
        private readonly ScoreManager _score;

        private int _ballsRemaining;
        private bool _allClearBonusAwarded;

        /// <summary>Difficulty this instance was constructed for; fixed for the whole session
        /// (docs/05_game_design.md 5.5.2: "難易度途中変更不可").</summary>
        public Difficulty CurrentDifficulty { get; }

        /// <summary>
        /// Uniform visual scale factor (0&lt;scale, typically &lt;=1) applied to every target's
        /// *rendered* diameter for the active difficulty. Hit-detection geometry
        /// (<see cref="TargetGrid"/> cell rects) is unaffected by this value; a future
        /// rendering/UI layer multiplies each target's natural draw diameter by this scale (or
        /// calls <see cref="GetVisualRect"/> for a ready-made centered rect).
        /// </summary>
        public float TargetDisplayScale { get; }

        /// <summary>Per-hit score multiplier for the active difficulty (docs/05_game_design.md
        /// 5.5.2 hitScore formula); exposed for a future HUD difficulty badge.</summary>
        public float ScoreMultiplier { get; }

        /// <summary>Regulation ball count for the active difficulty (base 10 +/- difficulty delta).</summary>
        public int BallCount { get; }

        /// <summary>Balls left to throw in the current round.</summary>
        public int BallsRemaining => _ballsRemaining;

        public string Key => ModeKey;

        public bool IsComplete { get; private set; }

        public DifficultyMode(Difficulty difficulty, TargetGrid grid, ScoreManager scoreManager, ModesConfigDto config = null)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));
            _score = scoreManager ?? throw new ArgumentNullException(nameof(scoreManager));

            CurrentDifficulty = difficulty;

            var resolvedConfig = config ?? new ModesConfigDto();
            TargetDisplayScale = ResolveTargetScale(difficulty, (float)resolvedConfig.HardTargetScale);
            ScoreMultiplier = ResolveScoreMultiplier(difficulty);
            BallCount = ResolveBallCount(difficulty, resolvedConfig.BallCount);
        }

        private static float ResolveTargetScale(Difficulty difficulty, float hardTargetScale) => difficulty switch
        {
            Difficulty.Easy => EasyTargetScale,
            Difficulty.Normal => NormalTargetScale,
            Difficulty.Hard => hardTargetScale,
            _ => throw new ArgumentOutOfRangeException(nameof(difficulty), difficulty, "Unknown difficulty.")
        };

        private static float ResolveScoreMultiplier(Difficulty difficulty) => difficulty switch
        {
            Difficulty.Easy => EasyScoreMultiplier,
            Difficulty.Normal => NormalScoreMultiplier,
            Difficulty.Hard => HardScoreMultiplier,
            _ => throw new ArgumentOutOfRangeException(nameof(difficulty), difficulty, "Unknown difficulty.")
        };

        private static int ResolveBallCount(Difficulty difficulty, int baseBallCount) => difficulty switch
        {
            Difficulty.Easy => baseBallCount + EasyBallCountBonus,
            Difficulty.Normal => baseBallCount,
            Difficulty.Hard => Math.Max(1, baseBallCount - HardBallCountPenalty),
            _ => throw new ArgumentOutOfRangeException(nameof(difficulty), difficulty, "Unknown difficulty.")
        };

        /// <summary>
        /// Visual-only (render layer) rectangle for the given cell: the cell's full rect shrunk
        /// around its own center by <see cref="TargetDisplayScale"/>. Use
        /// <c>TargetGrid.GetCellRect</c>/<c>Target.CellRect</c> directly for hit-detection or
        /// layout math instead — this is purely what a future renderer should draw the target at.
        /// </summary>
        public RectInt GetVisualRect(int cellId)
        {
            var cellRect = _grid.GetCellRect(cellId);

            var scaledWidth = Mathf.RoundToInt(cellRect.width * TargetDisplayScale);
            var scaledHeight = Mathf.RoundToInt(cellRect.height * TargetDisplayScale);
            var offsetX = (cellRect.width - scaledWidth) / 2;
            var offsetY = (cellRect.height - scaledHeight) / 2;

            return new RectInt(cellRect.x + offsetX, cellRect.y + offsetY, scaledWidth, scaledHeight);
        }

        public void OnEnter()
        {
            _grid.ResetAll();
            _score.BeginMode(Key);
            _ballsRemaining = BallCount;
            _allClearBonusAwarded = false;
            IsComplete = false;
        }

        public void OnHit(HitEventDto hit, int cell)
        {
            if (IsComplete)
            {
                return;
            }

            if (cell < 0 || !_grid.TryGetTarget(cell, out var target))
            {
                // MISS_OUT (outside the active grid): non-scoring, non-consuming (docs 5.2.1).
                return;
            }

            var resolution = target.RegisterHit(hit.TCaptureMs, CellDebounceMs);
            if (resolution == HitResolution.Debounced)
            {
                // Inside the 150ms cell cooldown: ignored entirely, no ball consumed (docs 5.5.1
                // "MISS_OUT・DEBOUNCEDは非消費").
                return;
            }

            // Every other accepted impact on a valid cell consumes a regulation ball, whether it
            // scores or not (docs 5.5.1 "検知した各インパクト=1球消費").
            _score.RegisterThrow();
            _ballsRemaining = Math.Max(0, _ballsRemaining - 1);

            if (resolution == HitResolution.Hit)
            {
                AwardHit(hit, target);
            }
            else
            {
                // HitDead: re-hit of an already-extinguished target - no score, breaks the combo.
                _score.RegisterComboBreak();
            }

            CheckForCompletion();
        }

        private void AwardHit(HitEventDto hit, Target target)
        {
            var centerAccuracy = ComputeCenterAccuracy(hit, target);

            // docs/05_game_design.md 5.5.2: hitScore = (100 + 50*centerAccuracy) * difficultyMult.
            // ScoreManager layers the common combo multiplier (docs 5.4.4) on top of this result.
            var basePoints = 100f + (50f * centerAccuracy);
            var scaledPoints = (int)Math.Round(basePoints * ScoreMultiplier, MidpointRounding.AwayFromZero);
            _score.RegisterHit(scaledPoints);
        }

        /// <summary>
        /// [0,1] center-accuracy heuristic: 1.0 at the target's exact center, 0.0 at the cell's
        /// edge. The precise judgement-radius geometry tabulated in docs 5.2.2 is a hit-detection
        /// concern owned upstream (TargetGridMapper/sensor service); this is a self-contained
        /// approximation built only from geometry already exposed by TargetGrid/Target, so it stays
        /// valid regardless of the eventual judgement-radius values.
        /// </summary>
        private static float ComputeCenterAccuracy(HitEventDto hit, Target target)
        {
            var center = target.Center;
            var dx = hit.U - center.x;
            var dy = hit.V - center.y;
            var distance = Mathf.Sqrt((dx * dx) + (dy * dy));

            var halfExtent = Mathf.Min(target.CellRect.width, target.CellRect.height) * 0.5f;
            if (halfExtent <= 0f)
            {
                return 0f;
            }

            return Mathf.Clamp01(1f - (distance / halfExtent));
        }

        private void CheckForCompletion()
        {
            if (IsComplete)
            {
                return;
            }

            if (_grid.AllExtinguished)
            {
                // 9的目のHITで即CLEAR遷移 (docs 5.5.1 端ケース): all-clear wins even if balls remain.
                AwardAllClearBonus();
                IsComplete = true;
                return;
            }

            if (_ballsRemaining <= 0)
            {
                IsComplete = true;
            }
        }

        private void AwardAllClearBonus()
        {
            if (_allClearBonusAwarded)
            {
                return;
            }

            _allClearBonusAwarded = true;

            // docs/05_game_design.md 5.5.2: finalScore += allClearBonus*difficultyMult + ballBonus.
            var bonus = (int)Math.Round(AllClearBonus * ScoreMultiplier, MidpointRounding.AwayFromZero);
            bonus += _ballsRemaining * PerBallBonus;
            _score.AddBonus(bonus);
        }

        public void OnTick(float deltaTime)
        {
            // No per-frame timers are owned by this mode: idle/retire timeout is
            // GameStateMachine's responsibility (PlayRetireSec); Hard-mode target respawn timing is
            // intentionally out of scope here (see the class-level SCOPE NOTE above).
        }

        public void OnExit()
        {
            // No teardown state to release; ScoreManager's per-mode accumulation (ScoreByMode)
            // survives independently for the result screen (docs 5.4.5).
        }
    }
}
