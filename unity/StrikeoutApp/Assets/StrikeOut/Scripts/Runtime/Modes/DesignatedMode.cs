using System;
using StrikeOut.Core;
using StrikeOut.Domain;

namespace StrikeOut.Modes
{
    /// <summary>
    /// モード3: 指定ターゲット (docs/05 §5.5.3)。画面が次に狙う的を1つ指定し、正解精度を competes。
    /// 出題列は IRng で決定的に生成する (同一的の連続を回避)。
    /// 端ケース: 同一走査に指定的と非指定的が同時命中した場合は指定的の正解を優先し、
    /// 同走査の他クラスタは誤爆判定しない (理不尽ペナルティ回避)。
    /// </summary>
    public sealed class DesignatedMode : GameModeBase
    {
        public const string LayoutId = "3x3";

        public const int DefaultPromptCount = 15;
        public const float DefaultPromptTimeoutSec = 8f;

        private readonly IRng _rng;
        private readonly int _promptCount;
        private readonly float _promptTimeoutSec;   // 0 以下で無制限
        private readonly bool _missAdvances;

        private int _promptIndex;          // 0 起点。出題済み数
        private int _designatedId;         // 現在の指定的 (1..9)
        private float _promptElapsedSec;
        private long _lastCorrectScanMs;   // 同一走査の誤爆抑止用 (正解が確定した走査時刻)

        public int Correct { get; private set; }
        public int Wrong { get; private set; }

        /// <summary>現在の指定的 (未開始/終了後は 0)。</summary>
        public int DesignatedTargetId => _designatedId;

        /// <summary>命中精度 % (正解 / (正解+誤爆) × 100)。分母 0 のときは 0。</summary>
        public float AccuracyPct
        {
            get
            {
                int total = Correct + Wrong;
                return total == 0 ? 0f : Correct * 100f / total;
            }
        }

        public DesignatedMode(EventBus bus, IRng rng,
                              int promptCount = DefaultPromptCount,
                              float promptTimeoutSec = DefaultPromptTimeoutSec,
                              bool missAdvances = false)
            : base(GameModeId.Designated, bus)
        {
            _rng = rng ?? throw new ArgumentNullException(nameof(rng), "出題列の決定性のため IRng が必要");
            if (promptCount <= 0)
                throw new ArgumentOutOfRangeException(nameof(promptCount), promptCount, "出題数は正の値");
            _promptCount = promptCount;
            _promptTimeoutSec = promptTimeoutSec;
            _missAdvances = missAdvances;
        }

        protected override void OnStart(long nowMs)
        {
            RequireGrid(Acceptance.Circle, 9);
            RequireTimed(false);
            ResetAllTargets(TargetState.Active);

            _promptIndex = 0;
            _designatedId = 0;
            Correct = 0;
            Wrong = 0;
            _lastCorrectScanMs = long.MinValue;
            NextPrompt();
        }

        protected override void OnJudgedCore(in HitJudged judged, long tMs, long nowMs)
        {
            Session.ApplyJudge(judged.Result, tMs);

            if (judged.Result.Kind != HitJudgeKind.Hit) return;

            if (judged.Result.TargetId == _designatedId)
            {
                Correct++;
                _lastCorrectScanMs = tMs;
                Session.AddScore(Scoring.Mode3CorrectScore(
                    judged.Result.CenterAccuracy, Session.Combo.Multiplier));
                AdvanceOrFinish();
                return;
            }

            // 同一走査で既に正解が確定していれば、他クラスタは誤爆にしない (§5.5.3 端ケース)。
            if (tMs == _lastCorrectScanMs) return;

            Wrong++;
            Session.AddScore(Scoring.Mode3MissPenalty);
            Session.BreakCombo();
            if (_missAdvances) AdvanceOrFinish();
        }

        protected override void OnTickCore(long nowMs, float dtSec)
        {
            if (_promptTimeoutSec <= 0f) return;

            _promptElapsedSec += dtSec;
            if (_promptElapsedSec < _promptTimeoutSec) return;

            // 制限時間切れ = スキップ (不正解扱い・コンボ解除)。
            Wrong++;
            Session.BreakCombo();
            AdvanceOrFinish();
        }

        private void AdvanceOrFinish()
        {
            if (_promptIndex >= _promptCount)
            {
                _designatedId = 0;
                Finish(ModeEndReason.AllPrompts);
                return;
            }
            NextPrompt();
        }

        private void NextPrompt()
        {
            int previous = _designatedId;
            int next;
            do
            {
                next = _rng.Next(Grid.Count) + 1;   // 1..9
            }
            while (Grid.Count > 1 && next == previous);   // 同一的の連続を回避

            // 前回の指定的を通常表示へ戻し、新しい指定的を DESIGNATED として提示する。
            if (previous != 0) SetTargetState(previous, TargetState.Active);
            _designatedId = next;
            SetTargetState(next, TargetState.Active);

            _promptIndex++;
            _promptElapsedSec = 0f;
            Bus.Publish(new PromptChanged(next, _promptIndex, _promptCount));
        }
    }
}
