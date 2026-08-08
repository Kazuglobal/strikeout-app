using NUnit.Framework;
using StrikeOut.Core;
using StrikeOut.View;
using UnityEngine;
using UnityEngine.UI;

namespace StrikeOut.Tests.EditMode.View
{
    /// <summary>
    /// ViewFactory がエラーなく全ビュー階層を生成し、的・タイルが正準座標に配置されることの検証。
    /// EditMode のため Update 系アニメは対象外 (構造とレイアウトのみ)。
    /// </summary>
    [TestFixture]
    public sealed class ViewFactoryTests
    {
        private sealed class StubCatalog : IMessageCatalog
        {
            public string Language => "ja";
            public string Get(string key) => key; // 契約どおりキー自身を返す
            public void SetLanguage(string lang) { }
        }

        private ViewRoot _root;

        [SetUp]
        public void SetUp()
        {
            _root = ViewFactory.Create(new EventBus(), new StubCatalog());
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root.gameObject);
            _root = null;
        }

        [Test]
        public void Create_BuildsAllViewsAndHidesThemInitially()
        {
            Assert.IsNotNull(_root.Canvas, "Canvas");
            Assert.IsNotNull(_root.Grid, "GridView");
            Assert.IsNotNull(_root.Reveal, "RevealView");
            Assert.IsNotNull(_root.Effects, "EffectsView");
            Assert.IsNotNull(_root.Hud, "HudView");
            Assert.IsNotNull(_root.Attract, "AttractView");
            Assert.IsNotNull(_root.Result, "ResultView");
            Assert.IsNotNull(_root.Pause, "PauseOverlay");

            // 表示切替は app の指揮 — 生成直後は全ビュー非表示
            Assert.IsFalse(_root.Grid.gameObject.activeSelf);
            Assert.IsFalse(_root.Reveal.gameObject.activeSelf);
            Assert.IsFalse(_root.Effects.gameObject.activeSelf);
            Assert.IsFalse(_root.Hud.gameObject.activeSelf);
            Assert.IsFalse(_root.Attract.gameObject.activeSelf);
            Assert.IsFalse(_root.Result.gameObject.activeSelf);
            Assert.IsFalse(_root.Pause.gameObject.activeSelf);
        }

        [Test]
        public void Create_UsesReferenceResolution1920x1200()
        {
            var scaler = _root.GetComponent<CanvasScaler>();
            Assert.IsNotNull(scaler);
            Assert.AreEqual(1920f, scaler.referenceResolution.x, 0.001f);
            Assert.AreEqual(1200f, scaler.referenceResolution.y, 0.001f);
        }

        [Test]
        public void BuildGrid3x3_Places9TargetsAtCanonicalCenters()
        {
            _root.Grid.BuildGrid3x3();
            Assert.AreEqual(9, _root.Grid.Targets.Count);
            float[] xs = { 680f, 960f, 1240f };
            float[] ys = { 340f, 620f, 900f };
            for (var id = 1; id <= 9; id++)
            {
                var target = _root.Grid.Targets[id - 1];
                Assert.IsNotNull(target, $"Target_{id}");
                Assert.AreEqual(id, target.TargetId);
                var rt = (RectTransform)target.transform;
                // 左上アンカー・y反転写像: anchoredPosition = (Cx, −Cy)
                Assert.AreEqual(xs[(id - 1) % 3], rt.anchoredPosition.x, 0.001f, $"id={id} X");
                Assert.AreEqual(-ys[(id - 1) / 3], rt.anchoredPosition.y, 0.001f, $"id={id} Y");
                // Normal=100%: 描画直径 200px
                Assert.AreEqual(200f, rt.sizeDelta.x, 0.001f, $"id={id} 直径");
            }
        }

        [Test]
        public void BuildGrid3x3_WithHardScale_ShrinksTargetsTo70Percent()
        {
            _root.Grid.BuildGrid3x3(0.70f); // Hard=0.70× (docs/10 §10.4)
            var rt = (RectTransform)_root.Grid.Targets[0].transform;
            Assert.AreEqual(140f, rt.sizeDelta.x, 0.001f);
        }

        [Test]
        public void BuildGrid5x5_Places25Targets()
        {
            _root.Grid.BuildGrid5x5();
            Assert.AreEqual(25, _root.Grid.Targets.Count);
            var center = (RectTransform)_root.Grid.Targets[12].transform; // id=13 中央
            Assert.AreEqual(960f, center.anchoredPosition.x, 0.001f);
            Assert.AreEqual(-600f, center.anchoredPosition.y, 0.001f);
        }

        [Test]
        public void RevealView_Builds25ShutterTilesGapFreeFromOrigin()
        {
            var tiles = _root.Reveal.Tiles;
            Assert.AreEqual(25, tiles.Count);
            for (var id = 1; id <= 25; id++)
            {
                var tile = tiles[id - 1];
                Assert.IsNotNull(tile, $"Shutter_{id}");
                var rt = (RectTransform)tile.transform;
                var col = (id - 1) % 5;
                var row = (id - 1) / 5;
                // (160,150) 起点 320×180 空隙なし敷詰め (docs/05 §5.2.3)
                Assert.AreEqual(160f + col * 320f, rt.anchoredPosition.x, 0.001f, $"id={id} X");
                Assert.AreEqual(-(150f + row * 180f), rt.anchoredPosition.y, 0.001f, $"id={id} Y");
                Assert.AreEqual(320f, rt.sizeDelta.x, 0.001f, $"id={id} W");
                Assert.AreEqual(180f, rt.sizeDelta.y, 0.001f, $"id={id} H");
                Assert.AreEqual(new Vector2(0f, 1f), rt.pivot, $"id={id} pivot は左上");
            }
        }

        [Test]
        public void GridView_TargetChangedEvent_UpdatesTargetState()
        {
            var bus = new EventBus();
            var catalog = new StubCatalog();
            var root = ViewFactory.Create(bus, catalog);
            try
            {
                root.Grid.BuildGrid3x3();
                bus.Publish(new TargetChanged(5, TargetState.Extinguished));
                Assert.AreEqual(TargetState.Extinguished, root.Grid.Targets[4].State);
                // 範囲外 id は無視される (落ちない)
                Assert.DoesNotThrow(() => bus.Publish(new TargetChanged(99, TargetState.Active)));
            }
            finally
            {
                Object.DestroyImmediate(root.gameObject);
            }
        }
    }
}
