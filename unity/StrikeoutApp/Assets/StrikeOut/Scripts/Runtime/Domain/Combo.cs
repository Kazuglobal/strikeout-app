using System;

namespace StrikeOut.Domain
{
    /// <summary>
    /// コンボ段階表 (docs/05 §5.4.4 comboTable・全モード共通)。
    /// 連続命中 0–1: ×1.0 / 2–3: ×1.2 / 4–5: ×1.5 / 6–9: ×2.0 / 10+: ×3.0
    /// </summary>
    public static class ComboTable
    {
        public static float MultiplierFor(int consecutiveHits)
        {
            if (consecutiveHits <= 1) return 1.0f;
            if (consecutiveHits <= 3) return 1.2f;
            if (consecutiveHits <= 5) return 1.5f;
            if (consecutiveHits <= 9) return 2.0f;
            return 3.0f;
        }
    }

    /// <summary>
    /// コンボ状態 (不変値オブジェクト)。更新は新しい値を返す。
    ///
    /// 規則 (docs/05 §5.4.4 / §5.5.4):
    /// - 直前 HIT から comboWindowSec=2.0s 以内の連続 HIT でカウント。窓超過は新チェーン (count=1) 開始。
    /// - ミス/時間切れで解除 (Break / ExpireIfNeeded)。
    /// - 同一走査 (同一 t_capture_ms) 内の複数 HIT は 1 ステップ増に制限 (comboPerScanCap=1)。
    /// - イベントは受信層で seq 並べ替え済み (時刻昇順) の前提。
    /// </summary>
    public readonly struct ComboState
    {
        /// <summary>コンボ有効窓の既定値 (comboWindowSec=2.0s)。</summary>
        public const long DefaultWindowMs = 2000;

        private const long NeverMs = long.MinValue;

        /// <summary>現在の連続命中数 (0=コンボなし)。</summary>
        public readonly int Count;

        /// <summary>最後にカウントした HIT の時刻 (OS起動後ms)。未計上は long.MinValue。</summary>
        public readonly long LastHitMs;

        /// <summary>最後にコンボ増分が発生した走査の t_capture_ms (同一走査キャップ用)。</summary>
        public readonly long LastScanMs;

        private ComboState(int count, long lastHitMs, long lastScanMs)
        {
            Count = count;
            LastHitMs = lastHitMs;
            LastScanMs = lastScanMs;
        }

        /// <summary>初期状態 (コンボなし)。</summary>
        public static ComboState Initial => new ComboState(0, NeverMs, NeverMs);

        /// <summary>現在のコンボ倍率 (段階表参照)。</summary>
        public float Multiplier => ComboTable.MultiplierFor(Count);

        /// <summary>
        /// HIT を計上した新しい状態を返す。
        /// 同一走査 (tMs == LastScanMs) は増分なし、窓内は +1、窓超過/初回は count=1 で開始。
        /// </summary>
        public ComboState RegisterHit(long tMs, long windowMs = DefaultWindowMs)
        {
            if (windowMs <= 0)
                throw new ArgumentOutOfRangeException(nameof(windowMs), windowMs, "コンボ窓は正の値");

            if (Count > 0)
            {
                if (tMs == LastScanMs)
                    return new ComboState(Count, tMs, LastScanMs);   // 同一走査内キャップ (増分1に制限)
                if (tMs - LastHitMs <= windowMs)
                    return new ComboState(Count + 1, tMs, tMs);      // 窓内: 連続命中
            }
            return new ComboState(1, tMs, tMs);                      // 初回 or 窓切れ: 新チェーン
        }

        /// <summary>ミス等による即時解除。</summary>
        public ComboState Break() => Initial;

        /// <summary>時間切れ判定: 最終 HIT から窓超過なら解除した状態を返す (HUD 表示の遅延解除用)。</summary>
        public ComboState ExpireIfNeeded(long nowMs, long windowMs = DefaultWindowMs)
        {
            if (windowMs <= 0)
                throw new ArgumentOutOfRangeException(nameof(windowMs), windowMs, "コンボ窓は正の値");
            return (Count > 0 && nowMs - LastHitMs > windowMs) ? Initial : this;
        }
    }
}
