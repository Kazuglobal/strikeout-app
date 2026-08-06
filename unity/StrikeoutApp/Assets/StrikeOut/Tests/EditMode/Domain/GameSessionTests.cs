using System;
using NUnit.Framework;
using StrikeOut.Core;
using StrikeOut.Domain;

namespace StrikeOut.Tests.EditMode.Domain
{
    /// <summary>GameSession: 球消費規則・コンボ帳簿・スナップショット変換の検証。</summary>
    public class GameSessionTests
    {
        private static JudgeResult Hit(int targetId, float acc = 1f)
            => new JudgeResult(HitJudgeKind.Hit, targetId, acc);

        private static readonly JudgeResult HitDead = new JudgeResult(HitJudgeKind.HitDead, 5, 0f);
        private static readonly JudgeResult MissWall = new JudgeResult(HitJudgeKind.MissWall, 0, 0f);
        private static readonly JudgeResult MissOut = new JudgeResult(HitJudgeKind.MissOut, 0, 0f);
        private static readonly JudgeResult Debounced = new JudgeResult(HitJudgeKind.Debounced, 5, 0f);

        // ---- 球消費規則: Hit/HitDead/MissWall=消費, MissOut/Debounced=非消費 ----

        [Test]
        public void Hitは球消費し命中を記録する()
        {
            var s = GameSession.CreateBasic();
            var outcome = s.ApplyJudge(Hit(5), 1000);

            Assert.That(outcome.BallConsumed, Is.True);
            Assert.That(outcome.IsHit, Is.True);
            Assert.That(s.BallsThrown, Is.EqualTo(1));
            Assert.That(s.RemainingBalls, Is.EqualTo(9));
            Assert.That(s.Hits, Is.EqualTo(1));
            Assert.That(s.HitOrder, Is.EqualTo(new[] { 5 }));
            Assert.That(s.Combo.Count, Is.EqualTo(1));
        }

        [Test]
        public void HitDeadは球消費のみ_命中もコンボも変化なし()
        {
            var s = GameSession.CreateBasic();
            s.ApplyJudge(Hit(1), 1000);
            var outcome = s.ApplyJudge(HitDead, 1500);

            Assert.That(outcome.BallConsumed, Is.True);
            Assert.That(outcome.IsHit, Is.False);
            Assert.That(s.BallsThrown, Is.EqualTo(2));
            Assert.That(s.RemainingBalls, Is.EqualTo(8));
            Assert.That(s.Hits, Is.EqualTo(1));
            Assert.That(s.Combo.Count, Is.EqualTo(1), "HIT_DEAD はコンボ中立");
        }

        [Test]
        public void MissWallは球消費しコンボ解除()
        {
            var s = GameSession.CreateBasic();
            s.ApplyJudge(Hit(1), 1000);
            s.ApplyJudge(Hit(2), 1500);
            Assert.That(s.Combo.Count, Is.EqualTo(2));

            var outcome = s.ApplyJudge(MissWall, 2000);
            Assert.That(outcome.BallConsumed, Is.True);
            Assert.That(s.BallsThrown, Is.EqualTo(3));
            Assert.That(s.Combo.Count, Is.EqualTo(0), "ミスで解除");
            Assert.That(outcome.ComboMultiplier, Is.EqualTo(1.0f));
            Assert.That(s.MaxCombo, Is.EqualTo(2), "MaxCombo は保持");
        }

        [Test]
        public void MissOutとDebouncedは何も消費しない()
        {
            var s = GameSession.CreateBasic();
            s.ApplyJudge(Hit(1), 1000);

            foreach (var r in new[] { MissOut, Debounced })
            {
                var outcome = s.ApplyJudge(r, 1100);
                Assert.That(outcome.BallConsumed, Is.False, r.Kind.ToString());
                Assert.That(outcome.IsHit, Is.False);
            }
            Assert.That(s.BallsThrown, Is.EqualTo(1));
            Assert.That(s.RemainingBalls, Is.EqualTo(9));
            Assert.That(s.Combo.Count, Is.EqualTo(1), "非消費イベントはコンボにも影響しない");
        }

        // ---- コンボ連携 ----

        [Test]
        public void 連続Hitでコンボ倍率がOutcomeに反映される()
        {
            var s = GameSession.CreateTimeAttack();
            Assert.That(s.ApplyJudge(Hit(5), 1000).ComboMultiplier, Is.EqualTo(1.0f));
            Assert.That(s.ApplyJudge(Hit(2), 1500).ComboMultiplier, Is.EqualTo(1.2f));
            Assert.That(s.ApplyJudge(Hit(8), 2000).ComboMultiplier, Is.EqualTo(1.2f));
            Assert.That(s.ApplyJudge(Hit(4), 2500).ComboMultiplier, Is.EqualTo(1.5f));
            Assert.That(s.MaxCombo, Is.EqualTo(4));
        }

        [Test]
        public void ExpireComboで窓超過解除_BreakComboで即時解除()
        {
            var s = GameSession.CreateDesignated();
            s.ApplyJudge(Hit(1), 1000);

            s.ExpireCombo(3000);   // 2000ms ちょうど → 維持
            Assert.That(s.Combo.Count, Is.EqualTo(1));
            s.ExpireCombo(3001);   // 窓超過 → 解除
            Assert.That(s.Combo.Count, Is.EqualTo(0));

            s.ApplyJudge(Hit(2), 4000);
            s.BreakCombo();        // お題タイムアウト等
            Assert.That(s.Combo.Count, Is.EqualTo(0));
        }

        // ---- 残球 ----

        [Test]
        public void 残球0で枯渇_それ以上は負にならない()
        {
            var s = GameSession.CreateBasic(2);
            s.ApplyJudge(MissWall, 1000);
            Assert.That(s.IsOutOfBalls, Is.False);
            s.ApplyJudge(MissWall, 2000);
            Assert.That(s.IsOutOfBalls, Is.True);
            Assert.That(s.RemainingBalls, Is.EqualTo(0));

            s.ApplyJudge(HitDead, 3000);   // 終了処理前の余剰イベント
            Assert.That(s.RemainingBalls, Is.EqualTo(0), "負にならない");
            Assert.That(s.BallsThrown, Is.EqualTo(3));
        }

        [Test]
        public void 球数無制限モードは残球が変化しない()
        {
            var s = GameSession.CreateTimeAttack();
            s.ApplyJudge(Hit(5), 1000);
            s.ApplyJudge(MissWall, 2000);
            Assert.That(s.RemainingBalls, Is.EqualTo(GameSession.UnlimitedBalls));
            Assert.That(s.IsOutOfBalls, Is.False);
            Assert.That(s.BallsThrown, Is.EqualTo(2));
        }

        [TestCase(Difficulty.Easy, 12)]
        [TestCase(Difficulty.Normal, 10)]
        [TestCase(Difficulty.Hard, 8)]
        public void M2_難易度別の規定球数(Difficulty d, int expected)
        {
            var s = GameSession.CreateDifficulty(d);
            Assert.That(s.RemainingBalls, Is.EqualTo(expected));
            Assert.That(s.Difficulty, Is.EqualTo(d));
            Assert.That(s.Mode, Is.EqualTo(GameModeId.Difficulty));
        }

        // ---- 時間管理 ----

        [Test]
        public void 時限モードの経過と0クランプ()
        {
            var s = GameSession.CreateTimeAttack(60f);
            s.AdvanceTime(20f);
            Assert.That(s.TimeLeftSec, Is.EqualTo(40f));
            Assert.That(s.IsTimeUp, Is.False);
            s.AdvanceTime(50f);
            Assert.That(s.TimeLeftSec, Is.EqualTo(0f));
            Assert.That(s.IsTimeUp, Is.True);
        }

        [Test]
        public void タイムボーナスは上限でクランプ()
        {
            var s = GameSession.CreateTimeAttack(60f);
            s.AdvanceTime(10f);           // 残50
            s.AddTime(5f, 90f);
            Assert.That(s.TimeLeftSec, Is.EqualTo(55f));
            s.AddTime(50f, 90f);          // 105 → cap 90
            Assert.That(s.TimeLeftSec, Is.EqualTo(90f));
        }

        [Test]
        public void 非時限モードの時間操作()
        {
            var s = GameSession.CreateBasic();
            s.AdvanceTime(5f);   // no-op
            Assert.That(s.TimeLeftSec, Is.EqualTo(GameSession.Untimed));
            Assert.That(s.IsTimeUp, Is.False);
            Assert.Throws<InvalidOperationException>(() => s.AddTime(5f, 90f));
        }

        [Test]
        public void M5_timedは時限_endlessは非時限()
        {
            Assert.That(GameSession.CreateReveal(true).TimeLeftSec, Is.EqualTo(90f));
            Assert.That(GameSession.CreateReveal(false).IsTimed, Is.False);
        }

        // ---- スコア ----

        [Test]
        public void AddScoreは負値も許す()
        {
            var s = GameSession.CreateDesignated();
            s.AddScore(100);
            s.AddScore(Scoring.Mode3MissPenalty);
            Assert.That(s.Score, Is.EqualTo(50));
            s.AddScore(-100);
            Assert.That(s.Score, Is.EqualTo(-50), "下限クランプはしない (仕様に規定なし)");
        }

        // ---- スナップショット ----

        [Test]
        public void スナップショット変換_基本モード()
        {
            var s = GameSession.CreateBasic();
            s.ApplyJudge(Hit(5), 1000);
            s.ApplyJudge(Hit(2), 1500);
            s.AddScore(300);

            var snap = s.ToSnapshot();
            Assert.That(snap.Mode, Is.EqualTo(GameModeId.Basic));
            Assert.That(snap.Score, Is.EqualTo(300));
            Assert.That(snap.Combo, Is.EqualTo(2));
            Assert.That(snap.ComboMult, Is.EqualTo(1.2f));
            Assert.That(snap.BallsThrown, Is.EqualTo(2));
            Assert.That(snap.Hits, Is.EqualTo(2));
            Assert.That(snap.RemainingBalls, Is.EqualTo(8));
            Assert.That(snap.TimeLeftSec, Is.EqualTo(-1f), "非時限は -1");
            Assert.That(snap.MaxCombo, Is.EqualTo(2));
            Assert.That(snap.HitOrder, Is.EqualTo(new[] { 5, 2 }));
        }

        [Test]
        public void スナップショット規約_無制限はマイナス1()
        {
            var snap = GameSession.CreateTimeAttack(60f).ToSnapshot();
            Assert.That(snap.RemainingBalls, Is.EqualTo(-1), "球数無制限は -1");
            Assert.That(snap.TimeLeftSec, Is.EqualTo(60f));
        }

        [Test]
        public void スナップショットは以後の更新に影響されない()
        {
            var s = GameSession.CreateBasic();
            s.ApplyJudge(Hit(1), 1000);
            var snap = s.ToSnapshot();

            s.ApplyJudge(Hit(2), 1500);
            Assert.That(snap.HitOrder.Count, Is.EqualTo(1), "HitOrder は複製");
            Assert.That(snap.Hits, Is.EqualTo(1));
        }

        // ---- 引数検証 ----

        [Test]
        public void 不正な引数は例外()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new GameSession(GameModeId.Basic, Difficulty.Normal, 0, GameSession.Untimed));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new GameSession(GameModeId.TimeAttack, Difficulty.Normal, GameSession.UnlimitedBalls, 0f));

            var s = GameSession.CreateBasic();
            Assert.Throws<ArgumentException>(
                () => s.ApplyJudge(new JudgeResult(HitJudgeKind.Hit, 0, 1f), 1000));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.AdvanceTime(-1f));
        }
    }
}
