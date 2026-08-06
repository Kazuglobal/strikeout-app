using System;
using StrikeOut.Core;
using UnityEngine;
using UnityEngine.UI;

namespace StrikeOut.View
{
    /// <summary>
    /// View 階層のルート。ViewFactory.Create が生成し、各ビューへの参照を保持する。
    /// 表示の指揮 (ScreenChanged に応じた Show/Hide) は app 側の責務。
    /// </summary>
    public sealed class ViewRoot : MonoBehaviour
    {
        public Canvas Canvas { get; internal set; }
        public GridView Grid { get; internal set; }
        public RevealView Reveal { get; internal set; }
        public EffectsView Effects { get; internal set; }
        public HudView Hud { get; internal set; }
        public AttractView Attract { get; internal set; }
        public ResultView Result { get; internal set; }
        public PauseOverlay Pause { get; internal set; }
        internal ViewSprites Sprites { get; set; }

        private void OnDestroy()
        {
            Sprites?.Destroy();
            Sprites = null;
        }
    }

    /// <summary>
    /// 全ビュー階層をコードから構築するファクトリ (シーン/プレハブ依存禁止 — docs/05 §5.2)。
    /// 座標系: 1920×1200 投影px を CanvasScaler (ScaleWithScreenSize 1920×1200) で px 等倍写像する。
    /// </summary>
    public static class ViewFactory
    {
        /// <summary>
        /// View 階層を生成する。uiCamera を渡すと Screen Space - Camera (ParticleSystem 描画可)、
        /// null なら Screen Space - Overlay (パーティクルは非表示になり得るが UI 演出は全て有効)。
        /// </summary>
        public static ViewRoot Create(EventBus bus, IMessageCatalog catalog,
                                      Camera uiCamera = null, IRevealArtProvider artProvider = null)
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            artProvider = artProvider ?? new ProceduralRevealArtProvider();

            var rootGo = new GameObject("StrikeOutView", typeof(RectTransform));
            var root = rootGo.AddComponent<ViewRoot>();

            var canvas = rootGo.AddComponent<Canvas>();
            if (uiCamera != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = uiCamera;
                canvas.planeDistance = 1f;
            }
            else
            {
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            }
            canvas.sortingOrder = 10;

            var scaler = rootGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ViewLayout.CanvasWidth, ViewLayout.CanvasHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            var sprites = new ViewSprites();
            sprites.Build();
            root.Sprites = sprites;
            root.Canvas = canvas;

            // ---- レイヤ順 (下→上): 背景 → リビール → グリッド → 演出 → HUD →
            //      アトラクト → リザルト → 黒帯 → PAUSE ----

            var bgLayer = UiBuilder.CreateLayer(rootGo.transform, "Background");
            UiBuilder.CreatePanel(bgLayer, "Backdrop",
                new Rect(0f, 0f, ViewLayout.CanvasWidth, ViewLayout.CanvasHeight), ViewPalette.Background);

            root.Reveal = CreateView<RevealView>(rootGo.transform, "RevealView");
            root.Reveal.Initialize(bus, catalog, artProvider, sprites);

            root.Grid = CreateView<GridView>(rootGo.transform, "GridView");
            root.Grid.Initialize(bus, sprites);

            root.Effects = CreateView<EffectsView>(rootGo.transform, "EffectsView");
            root.Effects.Initialize(bus, catalog, sprites);

            root.Hud = CreateView<HudView>(rootGo.transform, "HudView");
            root.Hud.Initialize(bus, catalog);

            root.Attract = CreateView<AttractView>(rootGo.transform, "AttractView");
            root.Attract.Initialize(catalog, sprites);

            root.Result = CreateView<ResultView>(rootGo.transform, "ResultView");
            root.Result.Initialize(bus, catalog);

            // レターボックス黒帯 (y<60, y>1140 — 非表示域, docs/05 §5.2.1)。演出より上に敷く。
            var letterbox = UiBuilder.CreateLayer(rootGo.transform, "Letterbox");
            UiBuilder.CreatePanel(letterbox, "TopBar", ViewLayout.TopLetterboxRect, ViewPalette.Letterbox);
            UiBuilder.CreatePanel(letterbox, "BottomBar", ViewLayout.BottomLetterboxRect, ViewPalette.Letterbox);

            root.Pause = CreateView<PauseOverlay>(rootGo.transform, "PauseOverlay");
            root.Pause.Initialize(catalog, sprites);

            // 初期状態: すべて非表示 (表示切替は app が ScreenChanged で指揮する)
            root.Reveal.Hide();
            root.Grid.Hide();
            root.Effects.Hide();
            root.Hud.Hide();
            root.Attract.Hide();
            root.Result.Hide();
            root.Pause.Hide();

            return root;
        }

        private static T CreateView<T>(Transform parent, string name) where T : MonoBehaviour
        {
            var layer = UiBuilder.CreateLayer(parent, name);
            return layer.gameObject.AddComponent<T>();
        }
    }
}
