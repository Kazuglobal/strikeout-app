#nullable enable
// HitEventFilter の仕様テスト (決定的: 時刻は引数注入、乱数不使用)。
// 正典: confidence_min=0.30 (docs/10 §10.4)、maxSimultaneousHits=8 (docs/05 §5.6)。

using NUnit.Framework;
using StrikeOut.Core;
using StrikeOut.Net;

namespace StrikeOut.Tests.Net
{
    public class HitEventFilterTests
    {
        private static HitEventIn Hit(int seq, long tCaptureMs, float confidence)
        {
            return new HitEventIn(seq, tCaptureMs, 960, 600, 2700, 1500, 4, 3, confidence);
        }

        // ------------------------------------------------------------------
        // (1) confidence 足切り境界
        // ------------------------------------------------------------------

        [Test]
        public void Confidence_AtThreshold_IsAccepted()
        {
            // 閾値ちょうどは受理 (「閾値以上を受理」の境界仕様)。0.5f は二進で正確に表現できる値。
            var filter = new HitEventFilter(confidenceThreshold: 0.5f);

            Assert.That(filter.Offer(Hit(1, 1000L, 0.5f), 1010L), Is.EqualTo(HitFilterVerdict.Accepted));
            Assert.That(filter.AcceptedCount, Is.EqualTo(1));
            Assert.That(filter.LowConfidenceDropCount, Is.EqualTo(0));
        }

        [Test]
        public void Confidence_BelowThreshold_IsDropped()
        {
            var filter = new HitEventFilter(confidenceThreshold: 0.5f);

            Assert.That(filter.Offer(Hit(1, 1000L, 0.499f), 1010L), Is.EqualTo(HitFilterVerdict.LowConfidence));
            Assert.That(filter.AcceptedCount, Is.EqualTo(0));
            Assert.That(filter.LowConfidenceDropCount, Is.EqualTo(1));
        }

        [Test]
        public void Confidence_DefaultThreshold_IsCanonical030()
        {
            // 既定閾値 = 0.30 (docs/10 §10.4)。0.30f ちょうどは受理、それ未満は破棄。
            var filter = new HitEventFilter();

            Assert.That(filter.Offer(Hit(1, 1000L, 0.30f), 1010L), Is.EqualTo(HitFilterVerdict.Accepted));
            Assert.That(filter.Offer(Hit(2, 1025L, 0.29f), 1035L), Is.EqualTo(HitFilterVerdict.LowConfidence));
        }

        // ------------------------------------------------------------------
        // (2) seq ギャップ / 重複 / 逆順 (統計のみ。破棄しない)
        // ------------------------------------------------------------------

        [Test]
        public void SeqGap_IsCountedAsMissingCount()
        {
            var filter = new HitEventFilter();

            filter.Offer(Hit(1, 1000L, 0.9f), 1010L);
            filter.Offer(Hit(2, 1025L, 0.9f), 1035L);
            filter.Offer(Hit(5, 1050L, 0.9f), 1060L); // 3, 4 が欠番

            Assert.That(filter.SeqGapCount, Is.EqualTo(2));
            Assert.That(filter.SeqDuplicateCount, Is.EqualTo(0));
            Assert.That(filter.SeqReorderCount, Is.EqualTo(0));
            Assert.That(filter.AcceptedCount, Is.EqualTo(3)); // 欠番があっても破棄はしない (UDP 欠番許容)
        }

        [Test]
        public void SeqDuplicateAndReorder_AreCountedSeparately()
        {
            var filter = new HitEventFilter();

            filter.Offer(Hit(5, 1000L, 0.9f), 1010L);
            filter.Offer(Hit(5, 1025L, 0.9f), 1035L); // 重複
            filter.Offer(Hit(3, 1050L, 0.9f), 1060L); // 逆順

            Assert.That(filter.SeqDuplicateCount, Is.EqualTo(1));
            Assert.That(filter.SeqReorderCount, Is.EqualTo(1));
            Assert.That(filter.SeqGapCount, Is.EqualTo(0));
        }

        [Test]
        public void SeqStats_AreUpdatedEvenForConfidenceDroppedEvents()
        {
            // 破棄イベントも受信は成立している → 転送品質統計には含める
            var filter = new HitEventFilter(confidenceThreshold: 0.5f);

            filter.Offer(Hit(1, 1000L, 0.9f), 1010L);
            filter.Offer(Hit(4, 1025L, 0.1f), 1035L); // 低confidence だが seq 統計対象

            Assert.That(filter.SeqGapCount, Is.EqualTo(2));
        }

        // ------------------------------------------------------------------
        // (3) 同一走査 (t_capture_ms) の上限超過破棄
        // ------------------------------------------------------------------

        [Test]
        public void NinthHitInSameScan_IsDropped_WithDefaultLimit8()
        {
            var filter = new HitEventFilter(); // maxSimultaneousHits = 8 (docs/05 §5.6)
            const long scanT = 20_000L;

            for (var i = 1; i <= 8; i++)
            {
                Assert.That(filter.Offer(Hit(i, scanT, 0.9f), scanT + 30), Is.EqualTo(HitFilterVerdict.Accepted),
                    $"同一走査 {i} 発目は受理されるべき");
            }

            Assert.That(filter.Offer(Hit(9, scanT, 0.9f), scanT + 30), Is.EqualTo(HitFilterVerdict.ScanOverflow));
            Assert.That(filter.ScanOverflowDropCount, Is.EqualTo(1));
            Assert.That(filter.AcceptedCount, Is.EqualTo(8));
        }

        [Test]
        public void NewScanTime_ResetsSimultaneousCount()
        {
            var filter = new HitEventFilter(maxSimultaneousHits: 2);

            filter.Offer(Hit(1, 1000L, 0.9f), 1010L);
            filter.Offer(Hit(2, 1000L, 0.9f), 1010L);
            Assert.That(filter.Offer(Hit(3, 1000L, 0.9f), 1010L), Is.EqualTo(HitFilterVerdict.ScanOverflow));

            // 次走査 (t_capture_ms が変わる) でカウンタはリセットされる
            Assert.That(filter.Offer(Hit(4, 1025L, 0.9f), 1035L), Is.EqualTo(HitFilterVerdict.Accepted));
        }

        [Test]
        public void LowConfidenceEvents_DoNotConsumeScanSlots()
        {
            var filter = new HitEventFilter(confidenceThreshold: 0.5f, maxSimultaneousHits: 2);
            const long scanT = 1000L;

            filter.Offer(Hit(1, scanT, 0.1f), 1010L); // 低confidence → 枠を消費しない
            filter.Offer(Hit(2, scanT, 0.9f), 1010L);
            filter.Offer(Hit(3, scanT, 0.9f), 1010L);

            Assert.That(filter.AcceptedCount, Is.EqualTo(2));
            Assert.That(filter.ScanOverflowDropCount, Is.EqualTo(0));
        }

        // ------------------------------------------------------------------
        // (4) レイテンシ統計 (最近接順位法)
        // ------------------------------------------------------------------

        [Test]
        public void LatencyStats_MedianAndP95_UseNearestRank()
        {
            var filter = new HitEventFilter();

            // レイテンシ 1..100 ms を走査時刻をずらして投入 (各イベントは別走査)
            for (var i = 1; i <= 100; i++)
            {
                var tCapture = i * 25L;
                filter.Offer(Hit(i, tCapture, 0.9f), tCapture + i);
            }

            Assert.That(filter.LatencySampleCount, Is.EqualTo(100));
            Assert.That(filter.LatencyMedianMs(), Is.EqualTo(50L)); // ceil(0.50*100)=50 番目
            Assert.That(filter.LatencyP95Ms(), Is.EqualTo(95L));    // ceil(0.95*100)=95 番目
        }

        [Test]
        public void LatencyStats_NoSamples_ReturnsMinusOne()
        {
            var filter = new HitEventFilter();

            Assert.That(filter.LatencyMedianMs(), Is.EqualTo(-1L));
            Assert.That(filter.LatencyP95Ms(), Is.EqualTo(-1L));
        }

        [Test]
        public void LatencyRingBuffer_KeepsOnlyMostRecentWindow()
        {
            var filter = new HitEventFilter(latencyWindowSize: 4);

            // 古いサンプル (レイテンシ 1000ms) → 新しい 4 サンプル (10,20,30,40ms) で押し出される
            filter.Offer(Hit(1, 100L, 0.9f), 1100L);
            filter.Offer(Hit(2, 200L, 0.9f), 210L);
            filter.Offer(Hit(3, 300L, 0.9f), 320L);
            filter.Offer(Hit(4, 400L, 0.9f), 430L);
            filter.Offer(Hit(5, 500L, 0.9f), 540L);

            Assert.That(filter.LatencySampleCount, Is.EqualTo(4));
            // 残存サンプル = {10,20,30,40}: 中央値 = ceil(0.5*4)=2 番目 = 20
            Assert.That(filter.LatencyMedianMs(), Is.EqualTo(20L));
            // 95%ile = ceil(0.95*4)=4 番目 = 40
            Assert.That(filter.LatencyP95Ms(), Is.EqualTo(40L));
        }

        [Test]
        public void LatencySample_SingleEvent_MedianEqualsSample()
        {
            var filter = new HitEventFilter();

            filter.Offer(Hit(1, 1000L, 0.9f), 1042L);

            Assert.That(filter.LatencyMedianMs(), Is.EqualTo(42L));
            Assert.That(filter.LatencyP95Ms(), Is.EqualTo(42L));
        }
    }
}
