using System;
using StrikeOut.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StrikeOut.View
{
    /// <summary>
    /// PAUSE オーバーレイ (docs/05 §5.4.1)。センサー切断→自動復旧中の案内表示。
    /// 表示制御は app が ScreenChanged/SensorChanged を裁いて Show/Hide を呼ぶ (受動)。
    /// </summary>
    public sealed class PauseOverlay : MonoBehaviour
    {
        private const float SpinnerRps = 0.8f; // 回転速度 (回/秒)

        private RectTransform _spinner;

        /// <summary>ViewFactory から一度だけ呼ぶ。</summary>
        public void Initialize(IMessageCatalog catalog, ViewSprites sprites)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            if (sprites == null) throw new ArgumentNullException(nameof(sprites));

            // 全面ディム
            UiBuilder.CreatePanel(transform, "PauseDim",
                new Rect(0f, 0f, ViewLayout.CanvasWidth, ViewLayout.CanvasHeight),
                new Color(0f, 0f, 0f, 0.7f));

            // スピナー (リングを回転)
            var ring = UiBuilder.CreateImageAt(transform, "Spinner",
                new Vector2(ViewLayout.CanvasWidth / 2f, 500f), new Vector2(160f, 160f),
                sprites.Ring, ViewPalette.TextSub);
            _spinner = (RectTransform)ring.transform;

            // メイン文言 (メッセージカタログ経由)
            UiBuilder.CreateText(transform, "PauseMessage",
                new Rect(0f, 620f, ViewLayout.CanvasWidth, 120f),
                catalog.Get("pause.sensorRecovering"), 72f,
                ViewPalette.TextPrimary, TextAlignmentOptions.Center);

            UiBuilder.CreateText(transform, "PauseSubMessage",
                new Rect(0f, 750f, ViewLayout.CanvasWidth, 90f),
                catalog.Get("pause.pleaseWait"), 48f,
                ViewPalette.TextSub, TextAlignmentOptions.Center);
        }

        public void Show() => gameObject.SetActive(true);
        public void Hide() => gameObject.SetActive(false);

        private void Update()
        {
            if (_spinner != null)
                _spinner.localRotation = Quaternion.Euler(0f, 0f, -360f * SpinnerRps * Time.time);
        }
    }
}
