using System;
using NUnit.Framework;
using UnityEngine;
using StrikeOut.Core;
using StrikeOut.Domain;

namespace StrikeOut.Tests.EditMode.Domain
{
    /// <summary>Judge.Resolve: docs/05 §5.2.4 resolveHit の正準挙動検証。</summary>
    public class JudgeTests
    {
        private static readonly Vector2[] Centers3 =
        {
            new Vector2(680, 340), new Vector2(960, 340), new Vector2(1240, 340),
            new Vector2(680, 620), new Vector2(960, 620), new Vector2(1240, 620),
            new Vector2(680, 900), new Vector2(960, 900), new Vector2(1240, 900),
        };

        private static HitEventIn Ev(int u, int v, int cell, long tMs)
        {
            return new HitEventIn(1, tMs, u, v, 0, 0, cell, 3, 0.9f);
        }

        // ---- cell → TargetId と HIT ----

        [Test]
        public void 全9セル_中心命中でHitかつTargetIdはcellプラス1()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            for (int cell = 0; cell < 9; cell++)
            {
                var c = Centers3[cell];
                var r = Judge.Resolve(Ev((int)c.x, (int)c.y, cell, 1000), grid, 1000);
                Assert.That(r.Kind, Is.EqualTo(HitJudgeKind.Hit), $"cell={cell}");
                Assert.That(r.TargetId, Is.EqualTo(cell + 1), $"cell={cell}");
                Assert.That(r.CenterAccuracy, Is.EqualTo(1f).Within(1e-4f), $"cell={cell} 中心=1.0");
            }
        }

        [Test]
        public void Judgeは純関数_グリッド状態を変更しない()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            Judge.Resolve(Ev(960, 620, 4, 1000), grid, 1000);
            Assert.That(grid.GetLastHitMs(5), Is.EqualTo(TargetGrid.NeverHitMs));
            Assert.That(grid.GetState(5), Is.EqualTo(TargetState.Active));
        }

        // ---- centerAccuracy 境界 (Normal: 判定半径120) ----

        [TestCase(0, 1f)]        // 中心 = 1.0
        [TestCase(60, 0.5f)]     // 半径の半分 = 0.5
        [TestCase(120, 0f)]      // 判定半径上 = 0.0
        [TestCase(150, 0f)]      // 判定半径超 (センサー確定セルは覆さない) = clamp 0.0
        public void CenterAccuracy境界(int distX, float expected)
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            var r = Judge.Resolve(Ev(960 + distX, 620, 4, 1000), grid, 1000);
            Assert.That(r.Kind, Is.EqualTo(HitJudgeKind.Hit));
            Assert.That(r.CenterAccuracy, Is.EqualTo(expected).Within(1e-4f));
        }

        [Test]
        public void CenterAccuracy_描画半径100上は6分の1()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            var r = Judge.Resolve(Ev(960, 620 + 100, 4, 1000), grid, 1000);
            Assert.That(r.CenterAccuracy, Is.EqualTo(1f - 100f / 120f).Within(1e-4f));
        }

        // ---- MISS_OUT vs MISS_WALL (cell = -1) ----

        [TestCase(960, 50, HitJudgeKind.MissOut)]      // 上部黒帯 (y<60)
        [TestCase(960, 100, HitJudgeKind.MissOut)]     // 上部HUD帯 (y:60–200)
        [TestCase(960, 1100, HitJudgeKind.MissOut)]    // 下部HUD帯 (y>1040)
        [TestCase(100, 620, HitJudgeKind.MissOut)]     // フィールド左外
        [TestCase(1500, 620, HitJudgeKind.MissOut)]    // フィールド右外
        [TestCase(820, 480, HitJudgeKind.MissWall)]    // フィールド内ガター
        [TestCase(541, 201, HitJudgeKind.MissWall)]    // フィールド左上隅ぎわ (内側)
        public void セル外イベントはフィールド内外でMissを区別(int u, int v, HitJudgeKind expected)
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            var r = Judge.Resolve(Ev(u, v, -1, 1000), grid, 1000);
            Assert.That(r.Kind, Is.EqualTo(expected));
            Assert.That(r.TargetId, Is.EqualTo(0));
        }

        [Test]
        public void 契約外のセル値はMiss扱い_フィールド内はMissWall()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            // 3×3 に cell=9 や 25 は契約外 → (u,v) でフィールド内外を判定
            Assert.That(Judge.Resolve(Ev(960, 620, 9, 1000), grid, 1000).Kind,
                Is.EqualTo(HitJudgeKind.MissWall));
            Assert.That(Judge.Resolve(Ev(960, 50, 25, 1000), grid, 1000).Kind,
                Is.EqualTo(HitJudgeKind.MissOut));
        }

        // ---- クールダウン境界 (150ms) ----

        [TestCase(149, HitJudgeKind.Debounced)]   // 未満 → 二重加点抑止
        [TestCase(150, HitJudgeKind.HitDead)]     // ちょうど → クールダウン明け
        [TestCase(151, HitJudgeKind.HitDead)]
        public void 消灯的への再命中_クールダウン境界(int deltaMs, HitJudgeKind expected)
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            grid.SetState(5, TargetState.Extinguished);
            grid.MarkHit(5, 10_000);

            var r = Judge.Resolve(Ev(960, 620, 4, 10_000 + deltaMs), grid, 10_000 + deltaMs);
            Assert.That(r.Kind, Is.EqualTo(expected));
            Assert.That(r.TargetId, Is.EqualTo(5));
        }

        [TestCase(149, HitJudgeKind.Debounced)]   // ACTIVE でもクールダウン内は Debounced
        [TestCase(150, HitJudgeKind.Hit)]
        [TestCase(151, HitJudgeKind.Hit)]
        public void Active的への連打_クールダウン境界(int deltaMs, HitJudgeKind expected)
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            grid.MarkHit(5, 20_000);   // 状態は Active のまま (モード4 の再点灯直後などを想定)

            var r = Judge.Resolve(Ev(960, 620, 4, 20_000 + deltaMs), grid, 20_000 + deltaMs);
            Assert.That(r.Kind, Is.EqualTo(expected));
        }

        [Test]
        public void 未命中セルの初回命中はDebouncedにならない()
        {
            // LastHitMs=NeverHitMs (long.MinValue) との減算オーバーフロー回帰テスト
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            var r = Judge.Resolve(Ev(960, 620, 4, 5), grid, 5);
            Assert.That(r.Kind, Is.EqualTo(HitJudgeKind.Hit));
        }

        [Test]
        public void tCaptureMs不正時はnowMsで代用()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            grid.SetState(5, TargetState.Extinguished);
            grid.MarkHit(5, 4_900);

            var r = Judge.Resolve(Ev(960, 620, 4, 0), grid, 5_000);   // t_capture_ms=0 → nowMs=5000
            Assert.That(r.Kind, Is.EqualTo(HitJudgeKind.Debounced), "5000-4900=100ms < 150ms");
        }

        // ---- 5×5 RECT 受入 ----

        [Test]
        public void Rect受入_タイル内はどこでもHitで精度1()
        {
            var grid = TargetGrid.CreateGrid5x5();
            // cell=12 (中央タイル, 的13): タイル矩形 [800,510,320,180]
            var center = Judge.Resolve(Ev(960, 600, 12, 1000), grid, 1000);
            Assert.That(center.Kind, Is.EqualTo(HitJudgeKind.Hit));
            Assert.That(center.TargetId, Is.EqualTo(13));
            Assert.That(center.CenterAccuracy, Is.EqualTo(1f));

            var corner = Judge.Resolve(Ev(1110, 680, 12, 1000), grid, 1000);   // タイル隅寄り
            Assert.That(corner.Kind, Is.EqualTo(HitJudgeKind.Hit));
            Assert.That(corner.CenterAccuracy, Is.EqualTo(1f), "RECT は常に 1.0");
        }

        [Test]
        public void Rect受入_除去済みタイルはクールダウン後HitDead()
        {
            var grid = TargetGrid.CreateGrid5x5();
            grid.SetState(13, TargetState.Extinguished);
            grid.MarkHit(13, 1_000);

            Assert.That(Judge.Resolve(Ev(960, 600, 12, 1_100), grid, 1_100).Kind,
                Is.EqualTo(HitJudgeKind.Debounced));
            Assert.That(Judge.Resolve(Ev(960, 600, 12, 1_150), grid, 1_150).Kind,
                Is.EqualTo(HitJudgeKind.HitDead));
        }

        [Test]
        public void Rect受入_セル外は5x5フィールドで区別()
        {
            var grid = TargetGrid.CreateGrid5x5();
            Assert.That(Judge.Resolve(Ev(960, 600, -1, 1000), grid, 1000).Kind,
                Is.EqualTo(HitJudgeKind.MissWall), "フィールド内 (空隙なしだが防御的に)");
            Assert.That(Judge.Resolve(Ev(960, 100, -1, 1000), grid, 1000).Kind,
                Is.EqualTo(HitJudgeKind.MissOut), "上部HUD帯");
        }

        // ---- ACTIVE 以外の状態 ----

        [TestCase(TargetState.Hidden)]
        [TestCase(TargetState.Spawning)]
        [TestCase(TargetState.HitAnim)]
        [TestCase(TargetState.Extinguished)]
        [TestCase(TargetState.Respawning)]
        public void Active以外への命中はHitDead(TargetState state)
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            grid.SetState(5, state);
            var r = Judge.Resolve(Ev(960, 620, 4, 1000), grid, 1000);
            Assert.That(r.Kind, Is.EqualTo(HitJudgeKind.HitDead));
            Assert.That(r.CenterAccuracy, Is.EqualTo(0f));
        }

        // ---- 引数検証 ----

        [Test]
        public void grid未指定と負のクールダウンは例外()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            Assert.Throws<ArgumentNullException>(() => Judge.Resolve(Ev(960, 620, 4, 1000), null, 1000));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => Judge.Resolve(Ev(960, 620, 4, 1000), grid, 1000, -1));
        }
    }
}
