using System;
using StrikeOut.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StrikeOut.View
{
    /// <summary>
    /// アトラクト画面 (docs/05 §5.4.2)。タイトル+CTA 点滅 (3Hz 以下)+3×3 デモ命中演出。
    /// 復帰トリガ (命中/スタッフ操作) の処理は app 側 — 本ビューは表示のみ。
    /// </summary>
    public sealed class AttractView : MonoBehaviour
    {
        private const float CtaBlinkHz = 1f;        // ≤3Hz (光感受性配慮)
        private const float DemoStepSec = 0.8f;     // デモ命中の巡回間隔

        private IMessageCatalog _catalog;
        private TextMeshProUGUI _cta;
        private Image _demoRing;
        private Image[] _ghostTargets;
        private Texture2D _bgTexture;
        private int _lastDemoIndex = -1;
        private float _demoRingStartTime;

        /// <summary>ViewFactory から一度だけ呼ぶ。</summary>
        public void Initialize(IMessageCatalog catalog, ViewSprites sprites)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            if (sprites == null) throw new ArgumentNullException(nameof(sprites));
            _catalog = catalog;

            // 背景グラデ (手続き生成)
            _bgTexture = ProceduralTextureUtil.VerticalGradient(64, 256,
                ViewPalette.FromHex("#16223F"), ViewPalette.FromHex("#060A16"));
            var bg = UiBuilder.CreatePanel(transform, "AttractBg",
                new Rect(0f, 0f, ViewLayout.CanvasWidth, ViewLayout.CanvasHeight), Color.white);
            bg.sprite = ProceduralTextureUtil.ToSprite(_bgTexture);

            // タイトル
            UiBuilder.CreateText(transform, "Title",
                new Rect(0f, 160f, ViewLayout.CanvasWidth, 200f), _catalog.Get("attract.title"),
                140f, ViewPalette.TextPrimary, TextAlignmentOptions.Center);

            // 3×3 デモ的 (薄表示) + デモ命中リング
            _ghostTargets = new Image[9];
            for (var id = 1; id <= 9; id++)
            {
                var center = ViewLayout.Grid3Center(id);
                _ghostTargets[id - 1] = UiBuilder.CreateImageAt(transform, $"Ghost_{id}", center,
                    new Vector2(ViewLayout.Grid3DrawRadius * 2f, ViewLayout.Grid3DrawRadius * 2f),
                    sprites.Target(TargetVisualStyle.Active), new Color(1f, 1f, 1f, 0.35f));
            }
            _demoRing = UiBuilder.CreateImageAt(transform, "DemoRing", ViewLayout.Grid3Center(1),
                new Vector2(240f, 240f), sprites.Ring, ViewPalette.Bonus);
            _demoRing.gameObject.SetActive(false);

            // CTA (点滅)
            _cta = UiBuilder.CreateText(transform, "Cta",
                new Rect(0f, 960f, ViewLayout.CanvasWidth, 110f), _catalog.Get("common.start"),
                72f, ViewPalette.Bonus, TextAlignmentOptions.Center);
        }

        public void Show()
        {
            gameObject.SetActive(true);
            _lastDemoIndex = -1;
        }

        public void Hide() => gameObject.SetActive(false);

        private void Update()
        {
            // CTA 明滅 (1Hz サイン波, 完全消灯させず 0.35–1.0)
            if (_cta != null)
            {
                var a = 0.675f + 0.325f * Mathf.Sin(2f * Mathf.PI * CtaBlinkHz * Time.time);
                var c = _cta.color;
                _cta.color = new Color(c.r, c.g, c.b, a);
            }

            // デモ命中演出: 0.8s ごとに的を巡回しリング拡散
            var step = Mathf.FloorToInt(Time.time / DemoStepSec);
            var index = ((step % 9) + 9) % 9;
            if (index != _lastDemoIndex)
            {
                _lastDemoIndex = index;
                _demoRingStartTime = Time.time;
                if (_demoRing != null)
                {
                    UiBuilder.SetCentered((RectTransform)_demoRing.transform,
                        ViewLayout.Grid3Center(index + 1), new Vector2(240f, 240f));
                    _demoRing.gameObject.SetActive(true);
                }
            }
            if (_demoRing != null && _demoRing.gameObject.activeSelf)
            {
                var t = Mathf.Clamp01((Time.time - _demoRingStartTime) / 0.5f);
                _demoRing.transform.localScale = Vector3.one * Mathf.Lerp(0.4f, 1.8f, t);
                var c = ViewPalette.Bonus;
                _demoRing.color = new Color(c.r, c.g, c.b, 1f - t);
                if (t >= 1f) _demoRing.gameObject.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            if (_bgTexture != null)
            {
                if (Application.isPlaying) Destroy(_bgTexture);
                else DestroyImmediate(_bgTexture);
            }
        }
    }
}
