using System;
using NUnit.Framework;
using StrikeOut.Core;
using StrikeOut.Domain;

namespace StrikeOut.Tests.EditMode.Domain
{
    /// <summary>Scoring: docs/05 §5.5 のモード別スコア式を代表値で固定する。</summary>
    public class ScoringTests
    {
        // ---- モード1: hitScore = 100 + round(50*acc) ----

        [TestCase(1.0f, 150)]
        [TestCase(0.5f, 125)]
        [TestCase(0.0f, 100)]
        [TestCase(1.5f, 150)]    // clamp 上限
        [TestCase(-0.2f, 100)]   // clamp 下限
        public void M1_hitScore(float acc, int expected)
        {
            Assert.That(Scoring.Mode1HitScore(acc), Is.EqualTo(expected));
        }

        [Test]
        public void M1_全クリア残球3の代表値は2950()
        {
            // 9的すべて中心精度1.0で命中 (各150点) + オールクリア1000 + 残球3×200
            int hitSum = 0;
            for (int i = 0; i < 9; i++) hitSum += Scoring.Mode1HitScore(1.0f);
            int final = hitSum + Scoring.Mode1FinalBonus(true, 3);
            Assert.That(final, Is.EqualTo(9 * 150 + 1000 + 3 * 200));
            Assert.That(final, Is.EqualTo(2950));
        }

        [Test]
        public void M1_未クリアはボーナスなし_残球ボーナスのみ()
        {
            Assert.That(Scoring.Mode1FinalBonus(false, 0), Is.EqualTo(0));
            Assert.That(Scoring.Mode1FinalBonus(false, 2), Is.EqualTo(400));
            Assert.That(Scoring.Mode1FinalBonus(true, 0), Is.EqualTo(1000));
            Assert.That(Scoring.Mode1FinalBonus(true, -3), Is.EqualTo(1000), "負の残球は0扱い");
        }

        // ---- モード2: 難易度倍率 E1.0 / N1.5 / H2.0 ----

        [TestCase(Difficulty.Easy, 1.0f)]
        [TestCase(Difficulty.Normal, 1.5f)]
        [TestCase(Difficulty.Hard, 2.0f)]
        public void M2_難易度倍率(Difficulty d, float expected)
        {
            Assert.That(Scoring.DifficultyMult(d), Is.EqualTo(expected));
        }

        [TestCase(1.0f, Difficulty.Easy, 150)]     // = M1 相当
        [TestCase(1.0f, Difficulty.Normal, 225)]   // 150×1.5
        [TestCase(0.0f, Difficulty.Hard, 200)]     // 100×2.0
        [TestCase(0.5f, Difficulty.Hard, 250)]     // 125×2.0
        public void M2_hitScore(float acc, Difficulty d, int expected)
        {
            Assert.That(Scoring.Mode2HitScore(acc, d), Is.EqualTo(expected));
        }

        [Test]
        public void M2_終了ボーナスはクリア分のみ倍率適用()
        {
            Assert.That(Scoring.Mode2FinalBonus(true, 0, Difficulty.Hard), Is.EqualTo(2000));
            Assert.That(Scoring.Mode2FinalBonus(true, 2, Difficulty.Normal), Is.EqualTo(1500 + 400));
            Assert.That(Scoring.Mode2FinalBonus(false, 3, Difficulty.Easy), Is.EqualTo(600));
        }

        // ---- モード3: correctScore = round(100*(0.5+0.5*acc)*comboMult), missPenalty=-50 ----

        [TestCase(1.0f, 1.0f, 100)]
        [TestCase(0.0f, 1.0f, 50)]
        [TestCase(1.0f, 3.0f, 300)]
        [TestCase(0.5f, 1.2f, 90)]    // round(100×0.75×1.2)
        [TestCase(0.0f, 2.0f, 100)]
        public void M3_correctScore(float acc, float mult, int expected)
        {
            Assert.That(Scoring.Mode3CorrectScore(acc, mult), Is.EqualTo(expected));
        }

        [Test]
        public void M3_missPenaltyはマイナス50()
        {
            Assert.That(Scoring.Mode3MissPenalty, Is.EqualTo(-50));
        }

        // ---- モード4: hitScore = round(base×comboMult×(1+0.3*acc)), 基礎点 中央50/辺30/隅20 ----

        [Test]
        public void M4_基礎点_中央50_辺30_隅20()
        {
            Assert.That(Scoring.Mode4BaseValue(5), Is.EqualTo(50));
            foreach (int id in new[] { 2, 4, 6, 8 })
                Assert.That(Scoring.Mode4BaseValue(id), Is.EqualTo(30), $"的{id}");
            foreach (int id in new[] { 1, 3, 7, 9 })
                Assert.That(Scoring.Mode4BaseValue(id), Is.EqualTo(20), $"的{id}");
            Assert.Throws<ArgumentOutOfRangeException>(() => Scoring.Mode4BaseValue(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => Scoring.Mode4BaseValue(10));
        }

        [TestCase(50, 1.0f, 1.0f, 65)]    // 50×1.3
        [TestCase(20, 3.0f, 0.0f, 60)]    // 20×3
        [TestCase(30, 1.2f, 0.5f, 41)]    // round(30×1.2×1.15=41.4)
        [TestCase(100, 2.0f, 1.0f, 260)]  // ボーナス的(金)×2.0×1.3
        public void M4_hitScore(int baseValue, float mult, float acc, int expected)
        {
            Assert.That(Scoring.Mode4HitScore(baseValue, mult, acc), Is.EqualTo(expected));
        }

        // ---- モード5: tileScore=100, clearBonus=2000, timeBonus=round(timeLeft×20) ----

        [TestCase(1.0f, 100)]
        [TestCase(1.2f, 120)]
        [TestCase(3.0f, 300)]
        public void M5_tileScore(float mult, int expected)
        {
            Assert.That(Scoring.Mode5TileScore(mult), Is.EqualTo(expected));
        }

        [Test]
        public void M5_clearBonusとtimeBonus()
        {
            Assert.That(Scoring.Mode5ClearBonus, Is.EqualTo(2000));
            Assert.That(Scoring.Mode5TimeBonus(12.5f), Is.EqualTo(250));
            Assert.That(Scoring.Mode5TimeBonus(12.53f), Is.EqualTo(251), "round(250.6)");
            Assert.That(Scoring.Mode5TimeBonus(0f), Is.EqualTo(0), "endless 相当");
            Assert.That(Scoring.Mode5TimeBonus(-5f), Is.EqualTo(0), "負の残時間は0");
        }

        // ---- 引数検証 ----

        [Test]
        public void 不正なコンボ倍率と基礎点は例外()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Scoring.Mode3CorrectScore(1f, 0.5f));
            Assert.Throws<ArgumentOutOfRangeException>(() => Scoring.Mode4HitScore(50, 0f, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => Scoring.Mode4HitScore(0, 1f, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => Scoring.Mode5TileScore(-1f));
        }
    }
}
