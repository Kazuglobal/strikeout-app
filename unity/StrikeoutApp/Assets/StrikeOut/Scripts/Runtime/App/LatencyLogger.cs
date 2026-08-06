using System;
using System.Collections.Generic;

namespace StrikeOut.App
{
    /// <summary>
    /// 命中→受信のレイテンシ統計 (docs/10 §10.4 受入: 中央値&lt;100ms かつ 95%ile&lt;130ms)。
    /// 一定間隔でログへ要約を出す。百分位は最近接順位法 (昇順 ceil(p/100·n) 番目)。
    /// </summary>
    public sealed class LatencyLogger
    {
        public const int DefaultWindowSize = 512;
        public const float DefaultReportIntervalSec = 10f;

        private readonly List<long> _samples = new List<long>();
        private readonly int _windowSize;
        private readonly float _reportIntervalSec;
        private readonly Action<string> _sink;
        private float _sinceReportSec;

        public int SampleCount => _samples.Count;

        public LatencyLogger(Action<string> sink,
                             int windowSize = DefaultWindowSize,
                             float reportIntervalSec = DefaultReportIntervalSec)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            if (windowSize < 1)
                throw new ArgumentOutOfRangeException(nameof(windowSize), windowSize, "窓サイズは 1 以上");
            _windowSize = windowSize;
            _reportIntervalSec = reportIntervalSec;
        }

        /// <summary>1 件の計測を追加する (負値は時計のズレとみなし無視)。</summary>
        public void Record(long latencyMs)
        {
            if (latencyMs < 0) return;
            _samples.Add(latencyMs);
            if (_samples.Count > _windowSize) _samples.RemoveAt(0);
        }

        /// <summary>経過時間を進め、報告間隔に達したら要約を出力する。</summary>
        public void Tick(float dtSec)
        {
            if (_reportIntervalSec <= 0f) return;
            _sinceReportSec += dtSec;
            if (_sinceReportSec < _reportIntervalSec) return;

            _sinceReportSec = 0f;
            if (_samples.Count == 0) return;

            _sink($"latency n={_samples.Count} median={PercentileMs(50.0)}ms p95={PercentileMs(95.0)}ms " +
                  $"max={Max()}ms (受入: median<100 かつ p95<130)");
        }

        /// <summary>百分位 [ms]。サンプルなしは -1。</summary>
        public long PercentileMs(double percentile)
        {
            if (percentile <= 0.0 || percentile > 100.0)
                throw new ArgumentOutOfRangeException(nameof(percentile), percentile, "百分位は (0,100]");
            if (_samples.Count == 0) return -1;

            var sorted = new List<long>(_samples);
            sorted.Sort();
            int rank = (int)Math.Ceiling(percentile / 100.0 * sorted.Count);
            if (rank < 1) rank = 1;
            if (rank > sorted.Count) rank = sorted.Count;
            return sorted[rank - 1];
        }

        private long Max()
        {
            long max = 0;
            for (int i = 0; i < _samples.Count; i++)
                if (_samples[i] > max) max = _samples[i];
            return max;
        }
    }
}
