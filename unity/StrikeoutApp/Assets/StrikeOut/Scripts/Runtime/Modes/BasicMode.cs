using StrikeOut.Core;
using StrikeOut.Domain;

namespace StrikeOut.Modes
{
    /// <summary>
    /// モード1: 基本 (docs/05 §5.5.1)。規定投球数 (正準10球) 内に 3×3 の全9的へ命中させる。
    /// 終了時に allClearBonus + 残球ボーナスを加算する。
    /// </summary>
    public sealed class BasicMode : GameModeBase
    {
        public const string LayoutId = "3x3";

        public BasicMode(EventBus bus) : base(GameModeId.Basic, bus)
        {
        }

        protected override void OnStart(long nowMs)
        {
            RequireGrid(Acceptance.Circle, 9);
            RequireTimed(false);
            ResetAllTargets(TargetState.Active);
        }

        protected override void OnJudgedCore(in HitJudged judged, long tMs, long nowMs)
        {
            var outcome = Session.ApplyJudge(judged.Result, tMs);

            if (outcome.IsHit)
            {
                Session.AddScore(Scoring.Mode1HitScore(judged.Result.CenterAccuracy));
                SetTargetState(judged.Result.TargetId, TargetState.Extinguished);
            }

            // 終了条件は「9的全消灯」を先に見る (残球0と同時成立した場合はクリア扱い, §5.5.1)。
            if (Grid.AllInState(TargetState.Extinguished))
            {
                FinishWithBonus(allClear: true, ModeEndReason.AllClear);
            }
            else if (Session.IsOutOfBalls)
            {
                FinishWithBonus(allClear: false, ModeEndReason.OutOfBalls);
            }
        }

        private void FinishWithBonus(bool allClear, ModeEndReason reason)
        {
            Session.AddScore(Scoring.Mode1FinalBonus(allClear, Session.RemainingBalls));
            Finish(reason);
        }
    }
}
