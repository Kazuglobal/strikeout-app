using System;
using NUnit.Framework;
using UnityEngine;
using StrikeOut.Core;
using StrikeOut.Domain;

namespace StrikeOut.Tests.EditMode.Domain
{
    /// <summary>TargetGrid: レイアウト正準値 (docs/05 §5.2.2/§5.2.3) と状態管理の検証。</summary>
    public class TargetGridTests
    {
        // 3×3 正準中心 (Cx={680,960,1240}, Cy={340,620,900}, 的番号=左上起点行優先)
        private static readonly Vector2[] Centers3 =
        {
            new Vector2(680, 340), new Vector2(960, 340), new Vector2(1240, 340),
            new Vector2(680, 620), new Vector2(960, 620), new Vector2(1240, 620),
            new Vector2(680, 900), new Vector2(960, 900), new Vector2(1240, 900),
        };

        [Test]
        public void Grid3x3_Normal_中心座標と番号が正準値()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);

            Assert.That(grid.Count, Is.EqualTo(9));
            Assert.That(grid.Columns, Is.EqualTo(3));
            Assert.That(grid.Rows, Is.EqualTo(3));
            Assert.That(grid.Acceptance, Is.EqualTo(Acceptance.Circle));
            for (int id = 1; id <= 9; id++)
            {
                var def = grid.GetDef(id);
                Assert.That(def.Id, Is.EqualTo(id));
                Assert.That(def.Center, Is.EqualTo(Centers3[id - 1]), $"的{id} の中心");
            }
        }

        [Test]
        public void Grid3x3_プレイフィールドは_540_200_840_840()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            Assert.That(grid.Playfield, Is.EqualTo(new Rect(540, 200, 840, 840)));
        }

        [TestCase(Difficulty.Easy, 120f, 130f)]
        [TestCase(Difficulty.Normal, 100f, 120f)]
        [TestCase(Difficulty.Hard, 70f, 90f)]
        public void Grid3x3_難易度別の描画_判定半径(Difficulty difficulty, float drawR, float hitR)
        {
            var grid = TargetGrid.CreateGrid3x3(difficulty, new SeededRng(1));
            var def = grid.GetDef(5);
            Assert.That(def.DrawRadius, Is.EqualTo(drawR));
            Assert.That(def.HitRadius, Is.EqualTo(hitR));
        }

        [Test]
        public void Grid3x3_M4基礎点_中央50_辺30_隅20()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            Assert.That(grid.GetDef(5).PointValue, Is.EqualTo(50));
            foreach (int id in new[] { 2, 4, 6, 8 })
                Assert.That(grid.GetDef(id).PointValue, Is.EqualTo(30), $"的{id}");
            foreach (int id in new[] { 1, 3, 7, 9 })
                Assert.That(grid.GetDef(id).PointValue, Is.EqualTo(20), $"的{id}");
        }

        [Test]
        public void Grid5x5_中心とタイル矩形が正準値()
        {
            var grid = TargetGrid.CreateGrid5x5();
            float[] cx = { 320, 640, 960, 1280, 1600 };
            float[] cy = { 240, 420, 600, 780, 960 };

            Assert.That(grid.Count, Is.EqualTo(25));
            Assert.That(grid.Acceptance, Is.EqualTo(Acceptance.Rect));
            Assert.That(grid.Playfield, Is.EqualTo(new Rect(160, 150, 1600, 900)));
            for (int row = 0; row < 5; row++)
            {
                for (int col = 0; col < 5; col++)
                {
                    int id = row * 5 + col + 1;
                    var def = grid.GetDef(id);
                    Assert.That(def.Center, Is.EqualTo(new Vector2(cx[col], cy[row])), $"的{id} の中心");
                    Assert.That(def.CellRect,
                        Is.EqualTo(new Rect(160 + col * 320, 150 + row * 180, 320, 180)), $"的{id} のタイル");
                    Assert.That(def.PointValue, Is.EqualTo(100));
                }
            }
        }

        [Test]
        public void Cell対TargetId_全セルで_cellプラス1()
        {
            var grid3 = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            for (int cell = 0; cell < 9; cell++)
            {
                Assert.That(grid3.TryGetTargetIdForCell(cell, out int id), Is.True);
                Assert.That(id, Is.EqualTo(cell + 1));
            }
            Assert.That(grid3.TryGetTargetIdForCell(-1, out _), Is.False);
            Assert.That(grid3.TryGetTargetIdForCell(9, out _), Is.False);

            var grid5 = TargetGrid.CreateGrid5x5();
            for (int cell = 0; cell < 25; cell++)
            {
                Assert.That(grid5.TryGetTargetIdForCell(cell, out int id), Is.True);
                Assert.That(id, Is.EqualTo(cell + 1));
            }
            Assert.That(grid5.TryGetTargetIdForCell(25, out _), Is.False);
        }

        [Test]
        public void Hard_ジッタはシード固定で再現し40px以内()
        {
            var a = TargetGrid.CreateGrid3x3(Difficulty.Hard, new SeededRng(42));
            var b = TargetGrid.CreateGrid3x3(Difficulty.Hard, new SeededRng(42));

            for (int id = 1; id <= 9; id++)
            {
                var ca = a.GetDef(id).Center;
                Assert.That(ca, Is.EqualTo(b.GetDef(id).Center), $"的{id}: 同一シードで再現しない");
                var nominal = Centers3[id - 1];
                Assert.That(Mathf.Abs(ca.x - nominal.x), Is.LessThanOrEqualTo(40f), $"的{id} X ジッタ超過");
                Assert.That(Mathf.Abs(ca.y - nominal.y), Is.LessThanOrEqualTo(40f), $"的{id} Y ジッタ超過");
            }
        }

        [Test]
        public void Hard_IRng未注入は例外()
        {
            Assert.Throws<ArgumentNullException>(() => TargetGrid.CreateGrid3x3(Difficulty.Hard, null));
        }

        [Test]
        public void RelocateTarget_シード固定で再現し40px以内()
        {
            var a = TargetGrid.CreateGrid3x3(Difficulty.Hard, new SeededRng(1));
            var b = TargetGrid.CreateGrid3x3(Difficulty.Hard, new SeededRng(1));
            a.RelocateTarget(5, new SeededRng(7));
            b.RelocateTarget(5, new SeededRng(7));

            var def = a.GetDef(5);
            Assert.That(def.Center, Is.EqualTo(b.GetDef(5).Center));
            Assert.That(Mathf.Abs(def.Center.x - 960f), Is.LessThanOrEqualTo(40f));
            Assert.That(Mathf.Abs(def.Center.y - 620f), Is.LessThanOrEqualTo(40f));
            Assert.That(def.Id, Is.EqualTo(5));
            Assert.That(def.HitRadius, Is.EqualTo(90f), "半径は再配置で不変");
        }

        [Test]
        public void RelocateTarget_ジッタなしレイアウトでは例外()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            Assert.Throws<InvalidOperationException>(() => grid.RelocateTarget(5, new SeededRng(1)));
        }

        [Test]
        public void 状態管理_初期はActive_SetStateとMarkHitが反映される()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            Assert.That(grid.GetState(1), Is.EqualTo(TargetState.Active));
            Assert.That(grid.GetLastHitMs(1), Is.EqualTo(TargetGrid.NeverHitMs));
            Assert.That(grid.HasBeenHit(1), Is.False);

            grid.SetState(1, TargetState.Extinguished);
            grid.MarkHit(1, 12345);
            Assert.That(grid.GetState(1), Is.EqualTo(TargetState.Extinguished));
            Assert.That(grid.GetLastHitMs(1), Is.EqualTo(12345));
            Assert.That(grid.HasBeenHit(1), Is.True);
        }

        [Test]
        public void 状態集計_CountInStateとAllInState()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            Assert.That(grid.AllInState(TargetState.Active), Is.True);
            Assert.That(grid.CountInState(TargetState.Extinguished), Is.EqualTo(0));

            for (int id = 1; id <= 9; id++) grid.SetState(id, TargetState.Extinguished);
            Assert.That(grid.AllInState(TargetState.Extinguished), Is.True, "全消灯=オールクリア");

            grid.ResetAll(TargetState.Active);
            Assert.That(grid.AllInState(TargetState.Active), Is.True);
            Assert.That(grid.GetLastHitMs(5), Is.EqualTo(TargetGrid.NeverHitMs), "ResetAll は命中履歴も初期化");
        }

        [Test]
        public void 的番号の範囲外は例外()
        {
            var grid = TargetGrid.CreateGrid3x3(Difficulty.Normal);
            Assert.Throws<ArgumentOutOfRangeException>(() => grid.GetDef(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => grid.GetDef(10));
            Assert.Throws<ArgumentOutOfRangeException>(() => grid.SetState(10, TargetState.Active));
        }
    }
}
