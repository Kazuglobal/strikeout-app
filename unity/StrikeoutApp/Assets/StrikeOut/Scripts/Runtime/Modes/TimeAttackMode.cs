using System;
using StrikeOut.Core;
using StrikeOut.Domain;

namespace StrikeOut.Modes
{
    /// <summary>
    /// モード4: タイムアタック (docs/05 §5.5.4)。制限時間内に命中で得点を稼ぐ。
    /// 的は短いクールダウン後に再点灯し、確率でボーナス的 (金) / タイムボーナス的が出現する。
    /// 端ケース: t_capture_ms が時間切れ時刻以前の命中は有効得点、以後は破棄する。
    /// </summary>
    public sealed class TimeAttackMode : GameModeBase
    {
        public const string LayoutId = "3x3";

        public const float DefaultRespawnDelaySec = 0.4f;
        public const float DefaultBonusTargetRate = 0.05f;
        public const float DefaultTimeBonusRate = 0.03f;
        public const float DefaultMaxTimeCapSec = 90f;
        public const float TimeBonusSec = 5f;
        public const float FinalRushThresholdSec = 10f;

        private readonly IRng _rng;
        private readonly float _respawnDelaySec;
        private readonly float _bonusTargetRate;
        private readonly float _timeBonusRate;
        private readonly float _maxTimeCapSec;

        private float[] _respawnLeftSec;   // index = TargetId - 1。>0 なら再点灯待ち
        private bool[] _isBonus;           // 金の的
        private bool[] _isTimeBonus;       // タイムボーナス的
        private long _timeUpMs;            // 残時間 0 に到達した時刻 (未到達は long.MaxValue)

        /// <summary>残り10秒を切ったか (演出切替 FINAL_RUSH)。</summary>
        public bool IsFinalRush { get; private set; }

        public TimeAttackMode(EventBus bus, IRng rng,
                              float respawnDelaySec = DefaultRespawnDelaySec,
                              float bonusTargetRate = DefaultBonusTargetRate,
                              float timeBonusRate = DefaultTimeBonusRate,
                              float maxTimeCapSec = DefaultMaxTimeCapSec)
            : base(GameModeId.TimeAttack, bus)
        {
            _rng = rng ?? throw new ArgumentNullException(nameof(rng), "ボーナス的抽選の決定性のため IRng が必要");
            if (respawnDelaySec < 0f)
                throw new ArgumentOutOfRangeException(nameof(respawnDelaySec), respawnDelaySec, "再出現遅延は 0 以上");
            _respawnDelaySec = respawnDelaySec;
            _bonusTargetRate = bonusTargetRate;
            _timeBonusRate = timeBonusRate;
            _maxTimeCapSec = maxTimeCapSec;
        }

        protected override void OnStart(long nowMs)
        {
            RequireGrid(Acceptance.Circle, 9);
            RequireTimed(true);
            ResetAllTargets(TargetState.Active);

            _respawnLeftSec = new float[Grid.Count];
            _isBonus = new bool[Grid.Count];
            _isTimeBonus = new bool[Grid.Count];
            _timeUpMs = long.MaxValue;
            IsFinalRush = false;

            for (int id = 1; id <= Grid.Count; id++) RollTargetKind(id);
        }

        /// <summary>時間切れ時刻より後の走査で確定した命中は破棄する (§5.5.4 端ケース)。</summary>
        protected override bool ShouldAccept(in HitJudged judged, long tMs) => tMs <= _timeUpMs;

        protected override void OnJudgedCore(in HitJudged judged, long tMs, long nowMs)
        {
            var outcome = Session.ApplyJudge(judged.Result, tMs);
            if (!outcome.IsHit) return;

            int id = judged.Result.TargetId;
            int index = id - 1;

            if (_isTimeBonus[index])
            {
                // タイムボーナス的: 加点なし・残時間 +5s (上限 maxTimeCap でクランプ)。
                Session.AddTime(TimeBonusSec, _maxTimeCapSec);
            }
            else
            {
                int baseValue = _isBonus[index] ? Scoring.Mode4BonusTargetBase : Scoring.Mode4BaseValue(id);
                Session.AddScore(Scoring.Mode4HitScore(
                    baseValue, outcome.ComboMultiplier, judged.Result.CenterAccuracy));
            }

            SetTargetState(id, TargetState.Extinguished);
            _respawnLeftSec[index] = _respawnDelaySec;
        }

        protected override void OnTickCore(long nowMs, float dtSec)
        {
            Session.AdvanceTime(dtSec);

            if (!IsFinalRush && Session.TimeLeftSec <= FinalRushThresholdSec)
            {
                IsFinalRush = true;
            }

            // 再点灯 (消灯中の的のみ)。時間切れ後は新たに点灯させない。
            if (!Session.IsTimeUp)
            {
                for (int id = 1; id <= Grid.Count; id++)
                {
                    int index = id - 1;
                    if (_respawnLeftSec[index] <= 0f) continue;

                    _respawnLeftSec[index] -= dtSec;
                    if (_respawnLeftSec[index] > 0f) continue;

                    _respawnLeftSec[index] = 0f;
                    RollTargetKind(id);
                    SetTargetState(id, TargetState.Active);
                }
            }

            if (Session.IsTimeUp)
            {
                if (_timeUpMs == long.MaxValue) _timeUpMs = nowMs;
                Finish(ModeEndReason.TimeUp);
            }
        }

        /// <summary>的の種別 (通常 / ボーナス金 / タイムボーナス) を抽選する。</summary>
        private void RollTargetKind(int id)
        {
            int index = id - 1;
            float roll = _rng.Value();
            _isTimeBonus[index] = roll < _timeBonusRate;
            _isBonus[index] = !_isTimeBonus[index] && roll < _timeBonusRate + _bonusTargetRate;
        }

        /// <summary>的がボーナス的 (金) か (View の表示切替用)。</summary>
        public bool IsBonusTarget(int targetId) => _isBonus[targetId - 1];

        /// <summary>的がタイムボーナス的か (View の表示切替用)。</summary>
        public bool IsTimeBonusTarget(int targetId) => _isTimeBonus[targetId - 1];
    }
}
