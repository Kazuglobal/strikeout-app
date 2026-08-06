using System;
using StrikeOut.Core;
using StrikeOut.Domain;

namespace StrikeOut.Modes
{
    /// <summary>
    /// モード2: 難易度 (docs/05 §5.5.2)。的サイズ・球数・スコア倍率が難易度で変化する。
    /// Hard のみ的生存時間 6.0s で消灯し、セル内の別位置へ再点灯する (RelocateTarget)。
    /// 的サイズ 0.70× / 球数 8 / 倍率 2.0 は docs/10 §10.4 の正準値。
    /// </summary>
    public sealed class DifficultyMode : GameModeBase
    {
        public const string LayoutId = "3x3";

        /// <summary>Hard の的生存時間 (docs/05 §5.5.2 表)。</summary>
        public const float HardTargetLifeSec = 6.0f;

        private readonly IRng _rng;
        private readonly float _targetLifeSec;
        private float[] _aliveSec;   // index = TargetId - 1。Active 的の経過秒 (Hard のみ使用)

        /// <param name="rng">Hard の再配置に使う決定的乱数。Hard 以外では未使用。</param>
        /// <param name="targetLifeSec">的生存時間 (Hard のみ)。0 以下で無制限。</param>
        public DifficultyMode(EventBus bus, IRng rng, float targetLifeSec = HardTargetLifeSec)
            : base(GameModeId.Difficulty, bus)
        {
            _rng = rng;
            _targetLifeSec = targetLifeSec;
        }

        private bool HasTargetLifeLimit => Session.Difficulty == Difficulty.Hard && _targetLifeSec > 0f;

        protected override void OnStart(long nowMs)
        {
            RequireGrid(Acceptance.Circle, 9);
            RequireTimed(false);
            if (Session.Difficulty == Difficulty.Hard && _rng == null)
                throw new InvalidOperationException("Hard は的の再配置に IRng の注入が必要 (決定性のため)");

            ResetAllTargets(TargetState.Active);
            _aliveSec = new float[Grid.Count];
        }

        protected override void OnJudgedCore(in HitJudged judged, long tMs, long nowMs)
        {
            var outcome = Session.ApplyJudge(judged.Result, tMs);

            if (outcome.IsHit)
            {
                Session.AddScore(Scoring.Mode2HitScore(judged.Result.CenterAccuracy, Session.Difficulty));
                SetTargetState(judged.Result.TargetId, TargetState.Extinguished);
                _aliveSec[judged.Result.TargetId - 1] = 0f;
            }

            if (Grid.AllInState(TargetState.Extinguished))
            {
                FinishWithBonus(allClear: true, ModeEndReason.AllClear);
            }
            else if (Session.IsOutOfBalls)
            {
                FinishWithBonus(allClear: false, ModeEndReason.OutOfBalls);
            }
        }

        protected override void OnTickCore(long nowMs, float dtSec)
        {
            if (!HasTargetLifeLimit) return;

            // Hard: 生存時間を超えた Active 的はセル内の別位置へ再点灯する (消灯済みは対象外)。
            for (int id = 1; id <= Grid.Count; id++)
            {
                if (Grid.GetState(id) != TargetState.Active) continue;

                _aliveSec[id - 1] += dtSec;
                if (_aliveSec[id - 1] < _targetLifeSec) continue;

                _aliveSec[id - 1] = 0f;
                Grid.RelocateTarget(id, _rng);
                SetTargetState(id, TargetState.Active);   // 再配置を View へ通知する
            }
        }

        private void FinishWithBonus(bool allClear, ModeEndReason reason)
        {
            Session.AddScore(Scoring.Mode2FinalBonus(allClear, Session.RemainingBalls, Session.Difficulty));
            Finish(reason);
        }
    }
}
