#nullable enable
// 受信 /hit イベントの前処理フィルタ (純粋 C#、Unity API 非依存)。
// (1) confidence 足切り (既定 0.30 = docs/10 §10.4 confidence_min)
// (2) seq ギャップ/重複/逆順の統計カウンタ (UDP は欠番許容 = docs/10 §10.1。破棄はしない)
// (3) 同一 t_capture_ms (= 同一走査) の受理イベントが maxSimultaneousHits (既定 8 = docs/05 §5.6) を
//     超えた分を破棄 (暴発的多重加算の防止)
// (4) 受信レイテンシ (now - t_capture_ms) のリングバッファ統計 (中央値/95%ile。docs/10 §10.4 受入統計量)
// 時刻は呼び出し側から nowMs として注入する (IMonotonicClock を直接参照しない = 決定的テスト可能)。

using System;
using StrikeOut.Core;

namespace StrikeOut.Net
{
    /// <summary><see cref="HitEventFilter.Offer"/> の判定結果。</summary>
    public enum HitFilterVerdict
    {
        /// <summary>受理 (後段のゲーム判定へ渡す)。</summary>
        Accepted,

        /// <summary>confidence が閾値未満のため破棄。</summary>
        LowConfidence,

        /// <summary>同一走査内の受理数が上限超過のため破棄。</summary>
        ScanOverflow,
    }

    /// <summary>
    /// /hit イベントの前処理フィルタ。設定値はコンストラクタ注入。
    /// フィルタとしての性質上、内部に統計状態を持つ (状態は本クラス内に閉じる)。スレッド非対応
    /// (メインスレッドの Pump 経路専用)。
    /// </summary>
    public sealed class HitEventFilter
    {
        /// <summary>既定 confidence 受理閾値 (docs/10 §10.4 confidence_min = 0.30)。</summary>
        public const float DefaultConfidenceThreshold = 0.30f;

        /// <summary>既定同時命中上限 (docs/05 §5.6 maxSimultaneousHits = 8)。</summary>
        public const int DefaultMaxSimultaneousHits = 8;

        /// <summary>レイテンシ統計の既定ウィンドウ (直近サンプル数)。</summary>
        public const int DefaultLatencyWindowSize = 256;

        private readonly float _confidenceThreshold;
        private readonly int _maxSimultaneousHits;

        // seq 統計
        private bool _hasSeq;
        private int _lastSeq;

        // 同一走査 (t_capture_ms) の受理数
        private bool _hasScan;
        private long _currentScanTMs;
        private int _currentScanAccepted;

        // レイテンシ リングバッファ
        private readonly long[] _latencySamples;
        private int _latencyIndex;
        private int _latencyCount;

        /// <param name="confidenceThreshold">confidence 受理閾値 [0..1]。この値以上を受理 (未満を破棄)。</param>
        /// <param name="maxSimultaneousHits">同一走査内の受理上限 (1..)。</param>
        /// <param name="latencyWindowSize">レイテンシ統計の直近サンプル数 (1..)。</param>
        public HitEventFilter(
            float confidenceThreshold = DefaultConfidenceThreshold,
            int maxSimultaneousHits = DefaultMaxSimultaneousHits,
            int latencyWindowSize = DefaultLatencyWindowSize)
        {
            if (float.IsNaN(confidenceThreshold) || confidenceThreshold < 0f || confidenceThreshold > 1f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(confidenceThreshold), confidenceThreshold, "confidence 閾値は 0..1 で指定してください。");
            }

            if (maxSimultaneousHits < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxSimultaneousHits), maxSimultaneousHits, "同時命中上限は 1 以上で指定してください。");
            }

            if (latencyWindowSize < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(latencyWindowSize), latencyWindowSize, "レイテンシ窓は 1 以上で指定してください。");
            }

            _confidenceThreshold = confidenceThreshold;
            _maxSimultaneousHits = maxSimultaneousHits;
            _latencySamples = new long[latencyWindowSize];
        }

        // ---- 統計カウンタ (読み取り専用公開) ----

        /// <summary>Offer された総数。</summary>
        public long OfferedCount { get; private set; }

        /// <summary>受理数。</summary>
        public long AcceptedCount { get; private set; }

        /// <summary>confidence 足切りで破棄した数。</summary>
        public long LowConfidenceDropCount { get; private set; }

        /// <summary>同一走査上限超過で破棄した数。</summary>
        public long ScanOverflowDropCount { get; private set; }

        /// <summary>seq の欠番総数 (欠けた連番の個数。UDP ロスの指標)。</summary>
        public long SeqGapCount { get; private set; }

        /// <summary>直前 seq と同一の重複受信数。</summary>
        public long SeqDuplicateCount { get; private set; }

        /// <summary>直前 seq より小さい逆順受信数 (UDP 順序逆転の指標)。</summary>
        public long SeqReorderCount { get; private set; }

        /// <summary>現在保持しているレイテンシサンプル数 (窓サイズが上限)。</summary>
        public int LatencySampleCount => _latencyCount;

        /// <summary>
        /// 1 イベントを判定する。統計 (seq/レイテンシ) は判定結果によらず全イベントで更新する
        /// (破棄イベントも受信自体は成立しており、転送品質の観測対象のため)。
        /// </summary>
        /// <param name="e">受信イベント。</param>
        /// <param name="nowMs">現在時刻 [ms] (IMonotonicClock.NowMs。t_capture_ms と同一時間軸)。</param>
        public HitFilterVerdict Offer(in HitEventIn e, long nowMs)
        {
            OfferedCount++;
            UpdateSeqStats(e.Seq);
            RecordLatency(nowMs - e.TCaptureMs);

            if (e.Confidence < _confidenceThreshold)
            {
                LowConfidenceDropCount++;
                return HitFilterVerdict.LowConfidence;
            }

            // 同一走査カウント (confidence を通過した受理候補のみが枠を消費する)
            if (_hasScan && e.TCaptureMs == _currentScanTMs)
            {
                _currentScanAccepted++;
            }
            else
            {
                _hasScan = true;
                _currentScanTMs = e.TCaptureMs;
                _currentScanAccepted = 1;
            }

            if (_currentScanAccepted > _maxSimultaneousHits)
            {
                ScanOverflowDropCount++;
                return HitFilterVerdict.ScanOverflow;
            }

            AcceptedCount++;
            return HitFilterVerdict.Accepted;
        }

        /// <summary>レイテンシ中央値 [ms] (最近接順位法の 50%ile)。サンプルなしは -1。</summary>
        public long LatencyMedianMs() => LatencyPercentileMs(50.0);

        /// <summary>レイテンシ 95%ile [ms] (最近接順位法)。サンプルなしは -1。</summary>
        public long LatencyP95Ms() => LatencyPercentileMs(95.0);

        /// <summary>
        /// レイテンシの百分位数 [ms]。最近接順位法: 昇順ソート後の ceil(p/100·n) 番目 (1 起点)。
        /// サンプルなしは -1。
        /// </summary>
        public long LatencyPercentileMs(double percentile)
        {
            if (percentile <= 0.0 || percentile > 100.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(percentile), percentile, "百分位は (0, 100] で指定してください。");
            }

            var n = _latencyCount;
            if (n == 0)
            {
                return -1;
            }

            var snapshot = new long[n];
            Array.Copy(_latencySamples, snapshot, n);
            Array.Sort(snapshot);

            var rank = (int)Math.Ceiling(percentile / 100.0 * n); // 1..n
            if (rank < 1)
            {
                rank = 1;
            }
            else if (rank > n)
            {
                rank = n;
            }

            return snapshot[rank - 1];
        }

        private void UpdateSeqStats(int seq)
        {
            if (!_hasSeq)
            {
                _hasSeq = true;
                _lastSeq = seq;
                return;
            }

            if (seq == _lastSeq)
            {
                SeqDuplicateCount++;
                return;
            }

            if (seq < _lastSeq)
            {
                SeqReorderCount++;
                return; // 逆順は最大 seq を巻き戻さない
            }

            if (seq > _lastSeq + 1)
            {
                SeqGapCount += seq - _lastSeq - 1;
            }

            _lastSeq = seq;
        }

        private void RecordLatency(long latencyMs)
        {
            _latencySamples[_latencyIndex] = latencyMs;
            _latencyIndex = (_latencyIndex + 1) % _latencySamples.Length;
            if (_latencyCount < _latencySamples.Length)
            {
                _latencyCount++;
            }
        }
    }
}
