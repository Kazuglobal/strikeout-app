using System;
using System.Collections.Generic;
using StrikeOut.Core;

namespace StrikeOut.Domain
{
    /// <summary>ApplyJudge の結果概要 (モードロジック・演出への通知用)。</summary>
    public readonly struct BallOutcome
    {
        /// <summary>球を消費したか (Hit / HitDead / MissWall = 消費, MissOut / Debounced = 非消費)。</summary>
        public readonly bool BallConsumed;

        /// <summary>加点対象の HIT か。</summary>
        public readonly bool IsHit;

        /// <summary>反映後のコンボ倍率 (加点計算にそのまま使える)。</summary>
        public readonly float ComboMultiplier;

        public BallOutcome(bool ballConsumed, bool isHit, float comboMultiplier)
        {
            BallConsumed = ballConsumed;
            IsHit = isHit;
            ComboMultiplier = comboMultiplier;
        }
    }

    /// <summary>
    /// ゲームセッション状態 (docs/05 §5.3.2 GameSession 相当)。
    /// 球消費・命中数・コンボ・スコアの帳簿を持つ集約。的の状態遷移 (消灯/再点灯) と
    /// モード固有ルール (出題・ボーナス的・リビール巡回) はモードロジック側の責務。
    ///
    /// 球消費規則 (docs/05 §5.5.1):
    /// - Hit / HitDead / MissWall = 球消費
    /// - MissOut / Debounced     = 非消費
    /// コンボ規則: Hit で計上、MissWall で解除、HitDead は中立 (解除も延長もしない・§5.4.4 の
    /// 「ミス」は場内空振りを指し HIT_DEAD は別種別のため)。
    /// </summary>
    public sealed class GameSession
    {
        /// <summary>球数無制限 (モード3–5)。</summary>
        public const int UnlimitedBalls = -1;

        /// <summary>非時限 (モード1–3, エンドレス5)。</summary>
        public const float Untimed = -1f;

        private readonly List<int> _hitOrder = new List<int>();
        private readonly bool _ballLimited;
        private readonly bool _timed;

        public GameModeId Mode { get; }
        public Difficulty Difficulty { get; }
        public int Score { get; private set; }
        public ComboState Combo { get; private set; }
        public int BallsThrown { get; private set; }
        public int Hits { get; private set; }

        /// <summary>残球数。球数無制限モードでは UnlimitedBalls (-1) のまま変化しない。</summary>
        public int RemainingBalls { get; private set; }

        /// <summary>残り時間秒。非時限モードでは Untimed (-1) のまま変化しない。</summary>
        public float TimeLeftSec { get; private set; }

        public int MaxCombo { get; private set; }
        public IReadOnlyList<int> HitOrder => _hitOrder;

        public bool IsBallLimited => _ballLimited;
        public bool IsTimed => _timed;
        public bool IsOutOfBalls => _ballLimited && RemainingBalls <= 0;
        public bool IsTimeUp => _timed && TimeLeftSec <= 0f;

        /// <param name="initialBalls">規定球数。無制限は UnlimitedBalls (-1)。</param>
        /// <param name="timeLimitSec">制限時間秒。非時限は Untimed (-1)。</param>
        public GameSession(GameModeId mode, Difficulty difficulty, int initialBalls, float timeLimitSec)
        {
            if (initialBalls != UnlimitedBalls && initialBalls <= 0)
                throw new ArgumentOutOfRangeException(nameof(initialBalls), initialBalls,
                    "規定球数は正の値、または UnlimitedBalls (-1)");
            if (timeLimitSec != Untimed && timeLimitSec <= 0f)
                throw new ArgumentOutOfRangeException(nameof(timeLimitSec), timeLimitSec,
                    "制限時間は正の値、または Untimed (-1)");

            Mode = mode;
            Difficulty = difficulty;
            _ballLimited = initialBalls != UnlimitedBalls;
            _timed = timeLimitSec != Untimed;
            RemainingBalls = initialBalls;
            TimeLeftSec = timeLimitSec;
            Combo = ComboState.Initial;
        }

        // ---- 正準既定値のファクトリ (docs/05 §5.5 / §5.7) ----

        /// <summary>モード1: 基本 (規定投球数 既定10・正準)。</summary>
        public static GameSession CreateBasic(int ballCount = 10)
        {
            return new GameSession(GameModeId.Basic, Difficulty.Normal, ballCount, Untimed);
        }

        /// <summary>モード2: 難易度 (規定球数 = 10±補正: Easy 12 / Normal 10 / Hard 8)。</summary>
        public static GameSession CreateDifficulty(Difficulty difficulty)
        {
            int balls;
            switch (difficulty)
            {
                case Difficulty.Easy: balls = 12; break;
                case Difficulty.Normal: balls = 10; break;
                case Difficulty.Hard: balls = 8; break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(difficulty), difficulty, "未知の難易度");
            }
            return new GameSession(GameModeId.Difficulty, difficulty, balls, Untimed);
        }

        /// <summary>モード3: 指定ターゲット (球数無制限・出題管理はモードロジック側)。</summary>
        public static GameSession CreateDesignated()
        {
            return new GameSession(GameModeId.Designated, Difficulty.Normal, UnlimitedBalls, Untimed);
        }

        /// <summary>モード4: タイムアタック (制限時間 既定60s)。</summary>
        public static GameSession CreateTimeAttack(float timeLimitSec = 60f)
        {
            return new GameSession(GameModeId.TimeAttack, Difficulty.Normal, UnlimitedBalls, timeLimitSec);
        }

        /// <summary>モード5: イラスト出現 (endless=非時限 / timed=制限時間 既定90s)。</summary>
        public static GameSession CreateReveal(bool timed, float timeLimitSec = 90f)
        {
            return new GameSession(GameModeId.Reveal, Difficulty.Normal, UnlimitedBalls,
                                   timed ? timeLimitSec : Untimed);
        }

        // ---- 判定反映 ----

        /// <summary>
        /// 判定結果を球消費・命中数・コンボへ反映する。加点はモードロジックが式 (Scoring) で算出し
        /// AddScore で行う (誤爆判定・ボーナス的などモード固有文脈が必要なため)。
        /// </summary>
        /// <param name="result">Judge.Resolve の結果。</param>
        /// <param name="tMs">走査確定時刻 t_capture_ms (コンボ窓・同一走査キャップの基準)。</param>
        public BallOutcome ApplyJudge(in JudgeResult result, long tMs)
        {
            switch (result.Kind)
            {
                case HitJudgeKind.Hit:
                    if (result.TargetId <= 0)
                        throw new ArgumentException("Hit の TargetId は 1 以上", nameof(result));
                    ConsumeBall();
                    Hits++;
                    _hitOrder.Add(result.TargetId);
                    Combo = Combo.RegisterHit(tMs);
                    if (Combo.Count > MaxCombo) MaxCombo = Combo.Count;
                    return new BallOutcome(true, true, Combo.Multiplier);

                case HitJudgeKind.HitDead:
                    ConsumeBall();   // 加点なしだが現実の投球を消費 (§5.5.1)。コンボは中立。
                    return new BallOutcome(true, false, Combo.Multiplier);

                case HitJudgeKind.MissWall:
                    ConsumeBall();
                    Combo = Combo.Break();
                    return new BallOutcome(true, false, Combo.Multiplier);

                case HitJudgeKind.MissOut:
                case HitJudgeKind.Debounced:
                    return new BallOutcome(false, false, Combo.Multiplier);

                default:
                    throw new ArgumentOutOfRangeException(nameof(result), result.Kind, "未知の判定種別");
            }
        }

        /// <summary>加点/減点 (モード3 の missPenalty など負値も許す。総スコアの下限クランプはしない)。</summary>
        public void AddScore(int delta)
        {
            Score += delta;
        }

        /// <summary>ミス以外の要因 (モード3 お題タイムアウト等) によるコンボ解除。</summary>
        public void BreakCombo()
        {
            Combo = Combo.Break();
        }

        /// <summary>コンボ窓 (2.0s) 超過の遅延解除。毎フレームの時刻更新で呼ぶ。</summary>
        public void ExpireCombo(long nowMs)
        {
            Combo = Combo.ExpireIfNeeded(nowMs);
        }

        // ---- 時間管理 (時限モードのみ) ----

        /// <summary>残り時間を進める (0 でクランプ)。非時限モードでは何もしない。</summary>
        public void AdvanceTime(float deltaSec)
        {
            if (deltaSec < 0f)
                throw new ArgumentOutOfRangeException(nameof(deltaSec), deltaSec, "経過時間は 0 以上");
            if (!_timed) return;
            TimeLeftSec = Math.Max(0f, TimeLeftSec - deltaSec);
        }

        /// <summary>タイムボーナス的による残時間加算 (上限 maxTimeCap でクランプ, §5.5.4)。</summary>
        public void AddTime(float bonusSec, float maxTimeCapSec)
        {
            if (bonusSec < 0f)
                throw new ArgumentOutOfRangeException(nameof(bonusSec), bonusSec, "加算時間は 0 以上");
            if (!_timed)
                throw new InvalidOperationException("非時限モードでは残時間を加算できない");
            TimeLeftSec = Math.Min(TimeLeftSec + bonusSec, maxTimeCapSec);
        }

        // ---- スナップショット ----

        /// <summary>
        /// HUD/リザルト用の読み取り専用スナップショット (Core.GameSnapshot)。
        /// 規約: 球数無制限モードは RemainingBalls=-1、非時限モードは TimeLeftSec=-1。
        /// HitOrder は複製を渡す (以後のセッション更新に影響されない)。
        /// </summary>
        public GameSnapshot ToSnapshot()
        {
            return new GameSnapshot(
                Mode, Difficulty, Score,
                Combo.Count, Combo.Multiplier,
                BallsThrown, Hits,
                _ballLimited ? RemainingBalls : UnlimitedBalls,
                _timed ? TimeLeftSec : Untimed,
                MaxCombo,
                _hitOrder.ToArray());
        }

        // ---- 内部 ----

        private void ConsumeBall()
        {
            BallsThrown++;
            if (_ballLimited && RemainingBalls > 0) RemainingBalls--;
        }
    }
}
