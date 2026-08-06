using System;
using NUnit.Framework;
using StrikeOut.Domain;

namespace StrikeOut.Tests.EditMode.Domain
{
    /// <summary>ComboTable / ComboState: docs/05 §5.4.4 段階表・2.0s 窓・同一走査キャップの検証。</summary>
    public class ComboTests
    {
        // ---- 段階表 (0–1:×1.0 / 2–3:×1.2 / 4–5:×1.5 / 6–9:×2.0 / 10+:×3.0) ----

        [TestCase(0, 1.0f)]
        [TestCase(1, 1.0f)]
        [TestCase(2, 1.2f)]
        [TestCase(3, 1.2f)]
        [TestCase(4, 1.5f)]
        [TestCase(5, 1.5f)]
        [TestCase(6, 2.0f)]
        [TestCase(9, 2.0f)]
        [TestCase(10, 3.0f)]
        [TestCase(15, 3.0f)]
        public void 段階表の全境界(int consecutive, float expected)
        {
            Assert.That(ComboTable.MultiplierFor(consecutive), Is.EqualTo(expected));
        }

        [Test]
        public void 連続命中でカウントと倍率が段階的に上がる()
        {
            float[] expectedMult = { 1.0f, 1.2f, 1.2f, 1.5f, 1.5f, 2.0f, 2.0f, 2.0f, 2.0f, 3.0f };
            var combo = ComboState.Initial;
            for (int i = 0; i < 10; i++)
            {
                combo = combo.RegisterHit(1000 + i * 100);   // 100ms 間隔 (窓内)
                Assert.That(combo.Count, Is.EqualTo(i + 1));
                Assert.That(combo.Multiplier, Is.EqualTo(expectedMult[i]), $"count={i + 1}");
            }
        }

        // ---- 2.0s 窓 ----

        [Test]
        public void 窓境界_2000ms以内は継続_2001msで新チェーン()
        {
            var combo = ComboState.Initial.RegisterHit(1000);
            Assert.That(combo.Count, Is.EqualTo(1));

            var kept = combo.RegisterHit(3000);      // 差 2000ms = 窓内 (以内)
            Assert.That(kept.Count, Is.EqualTo(2));

            var reset = combo.RegisterHit(3001);     // 差 2001ms = 窓切れ → 新チェーン
            Assert.That(reset.Count, Is.EqualTo(1));
            Assert.That(reset.LastHitMs, Is.EqualTo(3001));
        }

        [Test]
        public void ExpireIfNeeded_窓超過で解除_境界は維持()
        {
            var combo = ComboState.Initial.RegisterHit(1000).RegisterHit(1500);
            Assert.That(combo.Count, Is.EqualTo(2));

            Assert.That(combo.ExpireIfNeeded(3500).Count, Is.EqualTo(2), "最終HIT+2000ms は維持");
            Assert.That(combo.ExpireIfNeeded(3501).Count, Is.EqualTo(0), "窓超過で解除");
            Assert.That(combo.ExpireIfNeeded(3501).Multiplier, Is.EqualTo(1.0f));
        }

        // ---- 同一走査キャップ (comboPerScanCap=1) ----

        [Test]
        public void 同一走査内の複数HITは増分1に制限()
        {
            var combo = ComboState.Initial;
            combo = combo.RegisterHit(1000);
            Assert.That(combo.Count, Is.EqualTo(1));
            combo = combo.RegisterHit(1000);   // 同一 t_capture_ms → 増分なし
            Assert.That(combo.Count, Is.EqualTo(1), "同一走査キャップ");

            combo = combo.RegisterHit(1100);
            Assert.That(combo.Count, Is.EqualTo(2));
            combo = combo.RegisterHit(1100);
            Assert.That(combo.Count, Is.EqualTo(2), "2走査目も同様にキャップ");

            combo = combo.RegisterHit(1200);
            Assert.That(combo.Count, Is.EqualTo(3), "次走査では増える");
        }

        // ---- 解除 ----

        [Test]
        public void Breakで即時解除()
        {
            var combo = ComboState.Initial.RegisterHit(1000).RegisterHit(1100);
            var broken = combo.Break();
            Assert.That(broken.Count, Is.EqualTo(0));
            Assert.That(broken.Multiplier, Is.EqualTo(1.0f));

            // 解除後の HIT は新チェーン
            Assert.That(broken.RegisterHit(1200).Count, Is.EqualTo(1));
        }

        [Test]
        public void 初期状態は倍率1でExpireは無害()
        {
            var initial = ComboState.Initial;
            Assert.That(initial.Count, Is.EqualTo(0));
            Assert.That(initial.Multiplier, Is.EqualTo(1.0f));
            Assert.That(initial.ExpireIfNeeded(long.MaxValue).Count, Is.EqualTo(0));
        }

        [Test]
        public void 不正な窓幅は例外()
        {
            var combo = ComboState.Initial;
            Assert.Throws<ArgumentOutOfRangeException>(() => combo.RegisterHit(1000, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => combo.ExpireIfNeeded(1000, -1));
        }
    }
}
