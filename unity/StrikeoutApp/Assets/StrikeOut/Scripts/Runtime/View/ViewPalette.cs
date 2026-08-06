using System;
using UnityEngine;

namespace StrikeOut.View
{
    /// <summary>
    /// 色覚安全パレット (docs/05 §5.4.7 正典)。
    /// 赤×緑のみの対比を禁止し、状態は色+形状の二重符号化で表す。
    /// </summary>
    public static class ViewPalette
    {
        // ---- 的状態の正準色 (docs/05 §5.4.7 の hex と一致させること — テストで検証) ----
        public const string ActiveHex = "#1F77B4";        // ACTIVE: 青
        public const string DesignatedHex = "#FF7F0E";    // DESIGNATED: 橙
        public const string ExtinguishedHex = "#9E9E9E";  // EXTINGUISHED: 灰
        public const string BonusHex = "#F2C037";         // BONUS: 金

        public static readonly Color Active = FromHex(ActiveHex);
        public static readonly Color Designated = FromHex(DesignatedHex);
        public static readonly Color Extinguished = FromHex(ExtinguishedHex);
        public static readonly Color Bonus = FromHex(BonusHex);

        // ---- UI 基調色 (背景との輝度比 ≥4.5:1 目安を満たす明色テキスト) ----
        public static readonly Color Background = FromHex("#0B1020");      // 深紺 (プレイフィールド背景)
        public static readonly Color PanelDim = new Color(0f, 0f, 0f, 0.55f);
        public static readonly Color Letterbox = Color.black;              // 黒帯 (非表示域)
        public static readonly Color TextPrimary = FromHex("#F5F7FA");
        public static readonly Color TextSub = FromHex("#B8C4D0");
        public static readonly Color HudBand = new Color(0f, 0f, 0f, 0.35f);
        public static readonly Color InkMark = new Color(0.12f, 0.13f, 0.16f, 0.55f); // MISS_WALL インク跡
        public static readonly Color RippleFaint = new Color(0.48f, 0.72f, 0.90f, 0.35f); // HIT_DEAD 波紋

        // ---- ランク色 (赤×緑対比を避ける: 金/青/シアン/灰) ----
        public static readonly Color RankS = Bonus;
        public static readonly Color RankA = Active;
        public static readonly Color RankB = FromHex("#17BECF");
        public static readonly Color RankC = Extinguished;

        /// <summary>明滅上限 3Hz (docs/05 §5.4.7 光感受性配慮)。全 View の点滅・脈動はこれ以下で行う。</summary>
        public const float MaxBlinkHz = 3f;

        /// <summary>PERFECT 判定の中心精度しきい値 (docs/05 §5.4.4)。</summary>
        public const float PerfectAccuracy = 0.8f;

        /// <summary>
        /// "#RRGGBB" / "#RRGGBBAA" を Color へ変換する。不正入力はマゼンタを返す (落とさない)。
        /// </summary>
        public static Color FromHex(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return Color.magenta;
            var s = hex[0] == '#' ? hex.Substring(1) : hex;
            if (s.Length != 6 && s.Length != 8) return Color.magenta;
            try
            {
                var r = Convert.ToInt32(s.Substring(0, 2), 16);
                var g = Convert.ToInt32(s.Substring(2, 2), 16);
                var b = Convert.ToInt32(s.Substring(4, 2), 16);
                var a = s.Length == 8 ? Convert.ToInt32(s.Substring(6, 2), 16) : 255;
                return new Color(r / 255f, g / 255f, b / 255f, a / 255f);
            }
            catch (Exception)
            {
                return Color.magenta;
            }
        }

        /// <summary>ランク文字 (S/A/B/C) の表示色。未知ランクは主要テキスト色。</summary>
        public static Color RankColor(string rank)
        {
            switch (rank)
            {
                case "S": return RankS;
                case "A": return RankA;
                case "B": return RankB;
                case "C": return RankC;
                default: return TextPrimary;
            }
        }
    }
}
