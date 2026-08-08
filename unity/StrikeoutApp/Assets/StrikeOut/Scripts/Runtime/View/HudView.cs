using System;
using System.Collections.Generic;
using System.Text;
using StrikeOut.Core;
using TMPro;
using UnityEngine;

namespace StrikeOut.View
{
    /// <summary>
    /// HUD (docs/05 §5.2.1 / §5.4.5)。上部帯 y:60–200 にモード名/スコア/サブ指標、
    /// 下部帯 y:1040–1140 に操作ガイド (メッセージカタログ経由)。
    /// SessionUpdated / CountdownTick を購読して受動更新する。
    /// </summary>
    public sealed class HudView : MonoBehaviour
    {
        private const float CountdownStepSec = 0.6f;   // 各カウント 600ms (docs/05 §5.4.5)
        private const float ScoreLerpPerSec = 4f;      // スコア加算アニメの追従速度
        private const int MaxBallDots = 10;

        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();
        private IMessageCatalog _catalog;

        private TextMeshProUGUI _modeLabel;
        private TextMeshProUGUI _scoreLabel;
        private TextMeshProUGUI _subLabel;
        private TextMeshProUGUI _guideLabel;
        private TextMeshProUGUI _countdownLabel;

        private float _displayedScore;
        private int _targetScore;
        private float _countdownShownTime = -1f;

        /// <summary>ViewFactory から一度だけ呼ぶ。</summary>
        public void Initialize(EventBus bus, IMessageCatalog catalog)
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            _catalog = catalog;

            // 上部HUD帯 (y:60–200) 背景
            UiBuilder.CreatePanel(transform, "TopBand", ViewLayout.TopHudRect, ViewPalette.HudBand);
            _modeLabel = UiBuilder.CreateText(transform, "ModeName",
                new Rect(40f, 70f, 500f, 120f), string.Empty, 56f,
                ViewPalette.TextPrimary, TextAlignmentOptions.MidlineLeft);
            _scoreLabel = UiBuilder.CreateText(transform, "Score",
                new Rect(660f, 60f, 600f, 140f), "0", 96f,
                ViewPalette.TextPrimary, TextAlignmentOptions.Center);
            _subLabel = UiBuilder.CreateText(transform, "SubInfo",
                new Rect(1320f, 70f, 560f, 120f), string.Empty, 48f,
                ViewPalette.TextSub, TextAlignmentOptions.MidlineRight);

            // 下部HUD帯 (y:1040–1140) 操作ガイド
            UiBuilder.CreatePanel(transform, "BottomBand", ViewLayout.BottomHudRect, ViewPalette.HudBand);
            _guideLabel = UiBuilder.CreateText(transform, "Guide",
                new Rect(0f, 1050f, ViewLayout.CanvasWidth, 80f), _catalog.Get("common.start"), 60f,
                ViewPalette.TextPrimary, TextAlignmentOptions.Center);

            // カウントダウン (プレイフィールド中央, 3→2→1→START!)
            _countdownLabel = UiBuilder.CreateTextAt(transform, "Countdown",
                new Vector2(ViewLayout.CanvasWidth / 2f, 620f), new Vector2(800f, 300f),
                string.Empty, 220f, ViewPalette.TextPrimary);
            _countdownLabel.gameObject.SetActive(false);

            _subscriptions.Add(bus.Subscribe<SessionUpdated>(OnSessionUpdated));
            _subscriptions.Add(bus.Subscribe<CountdownTick>(OnCountdownTick));
        }

        /// <summary>下部ガイド文言をカタログキーで差替える (画面ごとの案内は app が指揮)。</summary>
        public void SetGuideKey(string catalogKey)
        {
            if (_guideLabel == null || string.IsNullOrEmpty(catalogKey)) return;
            _guideLabel.text = _catalog.Get(catalogKey);
        }

        public void Show() => gameObject.SetActive(true);
        public void Hide() => gameObject.SetActive(false);

        private void OnSessionUpdated(SessionUpdated e)
        {
            var s = e.Snapshot;
            if (s == null) return;
            _modeLabel.text = _catalog.Get($"mode{(int)s.Mode}.title");
            _targetScore = s.Score;
            if (_targetScore < _displayedScore) _displayedScore = _targetScore; // リセット時は即時反映
            _subLabel.text = BuildSubInfo(s);
        }

        /// <summary>サブ指標: 残球●表示 / 残時間 / コンボ (該当するものを併記)。</summary>
        private static string BuildSubInfo(GameSnapshot s)
        {
            var sb = new StringBuilder(64);
            if (s.RemainingBalls >= 0)
            {
                var dots = Mathf.Min(s.RemainingBalls, MaxBallDots);
                for (var i = 0; i < dots; i++) sb.Append('●');
                if (s.RemainingBalls > MaxBallDots) sb.Append('+');
                if (s.RemainingBalls == 0) sb.Append('－');
            }
            if (s.TimeLeftSec >= 0f)
            {
                if (sb.Length > 0) sb.Append("  ");
                sb.Append(Mathf.CeilToInt(s.TimeLeftSec)).Append('秒');
            }
            if (s.Combo >= 2)
            {
                if (sb.Length > 0) sb.Append("  ");
                sb.Append("COMBO ×").Append(s.Combo);
            }
            return sb.ToString();
        }

        private void OnCountdownTick(CountdownTick e)
        {
            if (_countdownLabel == null) return;
            _countdownLabel.text = e.Value > 0 ? e.Value.ToString() : _catalog.Get("common.countGo");
            _countdownLabel.gameObject.SetActive(true);
            _countdownShownTime = Time.time;
        }

        private void Update()
        {
            // スコア加算アニメ (タイムライン加算, docs/05 §5.4.5)
            if (_scoreLabel != null)
            {
                if (!Mathf.Approximately(_displayedScore, _targetScore))
                {
                    _displayedScore = Mathf.MoveTowards(_displayedScore, _targetScore,
                        Mathf.Max(60f, Mathf.Abs(_targetScore - _displayedScore) * ScoreLerpPerSec) * Time.deltaTime);
                }
                _scoreLabel.text = Mathf.RoundToInt(_displayedScore).ToString("N0");
            }

            // カウントダウンの自動消灯 + 拡縮パンチ
            if (_countdownShownTime >= 0f && _countdownLabel != null)
            {
                var t = (Time.time - _countdownShownTime) / CountdownStepSec;
                if (t >= 1f)
                {
                    _countdownLabel.gameObject.SetActive(false);
                    _countdownShownTime = -1f;
                }
                else
                {
                    _countdownLabel.transform.localScale =
                        Vector3.one * Mathf.Lerp(1.25f, 1f, Mathf.Clamp01(t * 3f));
                }
            }
        }

        private void OnDestroy()
        {
            foreach (var s in _subscriptions) s?.Dispose();
            _subscriptions.Clear();
        }
    }
}
