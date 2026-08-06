using System;
using StrikeOut.Core;

namespace StrikeOut.Domain
{
    /// <summary>
    /// モード別スコア式 (docs/05 §5.5 正準) の純関数集。
    /// round は四捨五入 (MidpointRounding.AwayFromZero)。centerAccuracy は [0..1] に clamp して使う。
    /// </summary>
    public static class Scoring
    {
        // ---- モード1: 基本 (§5.5.1) ----

        public const int Mode1HitBase = 100;         // scorePerHit
        public const int Mode1CenterBonusMax = 50;   // centerBonus = round(50 * acc)
        public const int Mode1AllClearBonus = 1000;
        public const int Mode1BallBonusPerBall = 200;

        /// <summary>hitScore = 100 + round(50 * centerAccuracy)。</summary>
        public static int Mode1HitScore(float centerAccuracy)
        {
            return Mode1HitBase + RoundToInt(Mode1CenterBonusMax * Clamp01(centerAccuracy));
        }

        /// <summary>終了時ボーナス = allClearBonus + 残球×200。</summary>
        public static int Mode1FinalBonus(bool allClear, int remainingBalls)
        {
            int balls = Math.Max(0, remainingBalls);
            return (allClear ? Mode1AllClearBonus : 0) + balls * Mode1BallBonusPerBall;
        }

        // ---- モード2: 難易度 (§5.5.2) ----

        /// <summary>難易度倍率 Easy=1.0 / Normal=1.5 / Hard=2.0。</summary>
        public static float DifficultyMult(Difficulty difficulty)
        {
            switch (difficulty)
            {
                case Difficulty.Easy: return 1.0f;
                case Difficulty.Normal: return 1.5f;
                case Difficulty.Hard: return 2.0f;
                default:
                    throw new ArgumentOutOfRangeException(nameof(difficulty), difficulty, "未知の難易度");
            }
        }

        /// <summary>hitScore = round((100 + 50*centerAccuracy) * difficultyMult)。</summary>
        public static int Mode2HitScore(float centerAccuracy, Difficulty difficulty)
        {
            float raw = (Mode1HitBase + Mode1CenterBonusMax * Clamp01(centerAccuracy)) * DifficultyMult(difficulty);
            return RoundToInt(raw);
        }

        /// <summary>終了時ボーナス = round(allClearBonus × difficultyMult) + 残球×200 (ballBonus は倍率非適用)。</summary>
        public static int Mode2FinalBonus(bool allClear, int remainingBalls, Difficulty difficulty)
        {
            int balls = Math.Max(0, remainingBalls);
            int clear = allClear ? RoundToInt(Mode1AllClearBonus * DifficultyMult(difficulty)) : 0;
            return clear + balls * Mode1BallBonusPerBall;
        }

        // ---- モード3: 指定ターゲット (§5.5.3) ----

        public const int Mode3Base = 100;
        public const int Mode3MissPenalty = -50;

        /// <summary>correctScore = round(100 * (0.5 + 0.5*centerAccuracy) * comboMult)。</summary>
        public static int Mode3CorrectScore(float centerAccuracy, float comboMult)
        {
            ValidateComboMult(comboMult);
            float raw = Mode3Base * (0.5f + 0.5f * Clamp01(centerAccuracy)) * comboMult;
            return RoundToInt(raw);
        }

        // ---- モード4: タイムアタック (§5.5.4) ----

        public const int Mode4CenterBase = 50;   // 的5
        public const int Mode4EdgeBase = 30;     // 的2,4,6,8
        public const int Mode4CornerBase = 20;   // 的1,3,7,9
        public const int Mode4BonusTargetBase = 100;   // ボーナス的(金)

        /// <summary>3×3 的番号 → 基礎点 (中央50・辺30・隅20)。</summary>
        public static int Mode4BaseValue(int targetId)
        {
            switch (targetId)
            {
                case 5:
                    return Mode4CenterBase;
                case 2:
                case 4:
                case 6:
                case 8:
                    return Mode4EdgeBase;
                case 1:
                case 3:
                case 7:
                case 9:
                    return Mode4CornerBase;
                default:
                    throw new ArgumentOutOfRangeException(nameof(targetId), targetId, "3×3 の的番号は 1..9");
            }
        }

        /// <summary>hitScore = round(base × comboMult × (1 + 0.3*centerAccuracy))。</summary>
        public static int Mode4HitScore(int baseValue, float comboMult, float centerAccuracy)
        {
            if (baseValue <= 0)
                throw new ArgumentOutOfRangeException(nameof(baseValue), baseValue, "基礎点は正の値");
            ValidateComboMult(comboMult);
            float raw = baseValue * comboMult * (1f + 0.3f * Clamp01(centerAccuracy));
            return RoundToInt(raw);
        }

        // ---- モード5: イラスト出現 (§5.5.5) ----

        public const int Mode5TileBase = 100;    // tileScore
        public const int Mode5ClearBonus = 2000; // 1枚完成
        public const int Mode5TimeBonusPerSec = 20;

        /// <summary>tileScore = round(100 × comboMult) (コンボは全プレイヤー合算の連続除去)。</summary>
        public static int Mode5TileScore(float comboMult)
        {
            ValidateComboMult(comboMult);
            return RoundToInt(Mode5TileBase * comboMult);
        }

        /// <summary>timeBonus = round(timeLeft × 20)。endless では呼ばず 0 とする。負の残時間は 0。</summary>
        public static int Mode5TimeBonus(float timeLeftSec)
        {
            return RoundToInt(Math.Max(0f, timeLeftSec) * Mode5TimeBonusPerSec);
        }

        // ---- 内部 ----

        private static int RoundToInt(float value)
        {
            return (int)Math.Round(value, MidpointRounding.AwayFromZero);
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static void ValidateComboMult(float comboMult)
        {
            // コンボ倍率の最小は段階表の ×1.0。それ未満は呼び出し側のバグとして早期検出する。
            if (comboMult < 1f)
                throw new ArgumentOutOfRangeException(nameof(comboMult), comboMult, "コンボ倍率は 1.0 以上 (ComboTable 参照)");
        }
    }
}
