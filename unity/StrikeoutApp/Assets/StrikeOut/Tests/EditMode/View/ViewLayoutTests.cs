using System;
using NUnit.Framework;
using StrikeOut.View;
using UnityEngine;

namespace StrikeOut.Tests.EditMode.View
{
    /// <summary>レイアウト正典 (docs/05 §5.2) と色覚安全パレット (§5.4.7) の検証。</summary>
    [TestFixture]
    public sealed class ViewLayoutTests
    {
        // ---- 3×3 正準中心座標 {680,960,1240}×{340,620,900} ----

        [Test]
        public void Grid3Center_ReturnsCanonicalCenters()
        {
            float[] xs = { 680f, 960f, 1240f };
            float[] ys = { 340f, 620f, 900f };
            for (var id = 1; id <= 9; id++)
            {
                var c = ViewLayout.Grid3Center(id);
                Assert.AreEqual(xs[(id - 1) % 3], c.x, 0.001f, $"id={id} の Cx");
                Assert.AreEqual(ys[(id - 1) / 3], c.y, 0.001f, $"id={id} の Cy");
            }
        }

        [Test]
        public void Grid3Center_OutOfRange_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => ViewLayout.Grid3Center(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => ViewLayout.Grid3Center(10));
        }

        [Test]
        public void Grid3_RadiiMatchCanonicalSpec()
        {
            Assert.AreEqual(100f, ViewLayout.Grid3DrawRadius); // Normal=100% 描画半径
            Assert.AreEqual(120f, ViewLayout.Grid3HitRadius);  // 判定半径 (+20px)
        }

        // ---- 5×5 タイル: (160,150) 起点 320×180 空隙なし ----

        [Test]
        public void Grid5TileRect_CornersAreCanonical()
        {
            var first = ViewLayout.Grid5TileRect(1);
            Assert.AreEqual(160f, first.x, 0.001f);
            Assert.AreEqual(150f, first.y, 0.001f);
            Assert.AreEqual(320f, first.width, 0.001f);
            Assert.AreEqual(180f, first.height, 0.001f);

            var last = ViewLayout.Grid5TileRect(25);
            Assert.AreEqual(160f + 4 * 320f, last.x, 0.001f);
            Assert.AreEqual(150f + 4 * 180f, last.y, 0.001f);
        }

        [Test]
        public void Grid5Tiles_CoverFieldWithoutGapsOrOverlaps()
        {
            // フィールド [160,1760)×[150,1050) 内の標本点が「ちょうど1タイル」に内包されること
            for (var x = 160f; x < 1760f; x += 53f)
            {
                for (var y = 150f; y < 1050f; y += 37f)
                {
                    var p = new Vector2(x, y);
                    var containing = 0;
                    for (var id = 1; id <= 25; id++)
                    {
                        if (ViewLayout.TileContains(ViewLayout.Grid5TileRect(id), p)) containing++;
                    }
                    Assert.AreEqual(1, containing, $"点 ({x},{y}) の内包タイル数");
                }
            }
        }

        [Test]
        public void Grid5Center_CenterTileIsCanvasCentered()
        {
            var c = ViewLayout.Grid5Center(13); // 中央タイル (col2,row2)
            Assert.AreEqual(960f, c.x, 0.001f);
            Assert.AreEqual(600f, c.y, 0.001f);
        }

        // ---- 帯割付 ----

        [Test]
        public void Bands_MatchLetterboxSpec()
        {
            Assert.AreEqual(60f, ViewLayout.TopHudTop);
            Assert.AreEqual(200f, ViewLayout.PlayfieldTop);
            Assert.AreEqual(1040f, ViewLayout.BottomHudTop);
            Assert.AreEqual(1140f, ViewLayout.BottomLetterboxTop);
        }

        [Test]
        public void ToAnchored_FlipsYAxis()
        {
            var a = ViewLayout.ToAnchored(new Vector2(680f, 340f));
            Assert.AreEqual(680f, a.x, 0.001f);
            Assert.AreEqual(-340f, a.y, 0.001f);
        }

        // ---- 色覚安全パレット (docs/05 §5.4.7 の hex と一致) ----

        [Test]
        public void Palette_MatchesCanonicalHexValues()
        {
            AssertColor(ViewPalette.Active, 0x1F, 0x77, 0xB4, "ACTIVE");
            AssertColor(ViewPalette.Designated, 0xFF, 0x7F, 0x0E, "DESIGNATED");
            AssertColor(ViewPalette.Extinguished, 0x9E, 0x9E, 0x9E, "EXTINGUISHED");
            AssertColor(ViewPalette.Bonus, 0xF2, 0xC0, 0x37, "BONUS");
        }

        [Test]
        public void Palette_FromHex_InvalidInput_ReturnsMagentaWithoutThrowing()
        {
            Assert.AreEqual(Color.magenta, ViewPalette.FromHex(null));
            Assert.AreEqual(Color.magenta, ViewPalette.FromHex(""));
            Assert.AreEqual(Color.magenta, ViewPalette.FromHex("#12345"));
            Assert.AreEqual(Color.magenta, ViewPalette.FromHex("#GGGGGG"));
        }

        [Test]
        public void Palette_BlinkLimit_IsAtMost3Hz()
        {
            Assert.LessOrEqual(ViewPalette.MaxBlinkHz, 3f);
        }

        private static void AssertColor(Color actual, int r, int g, int b, string label)
        {
            var c32 = (Color32)actual;
            Assert.AreEqual(r, c32.r, $"{label} R");
            Assert.AreEqual(g, c32.g, $"{label} G");
            Assert.AreEqual(b, c32.b, $"{label} B");
            Assert.AreEqual(255, c32.a, $"{label} A");
        }
    }
}
