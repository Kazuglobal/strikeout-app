using System;
using System.Collections.Generic;
using StrikeOut.Core;
using TMPro;
using UnityEngine;

namespace StrikeOut.View
{
    /// <summary>
    /// リザルト画面 (docs/05 §5.4.5)。スコアカウントアップ→ランク S/A/B/C 発表→紙吹雪 (S のみ)。
    /// ResultReady を購読して内容を保持し、Show で演出を開始する受動ビュー。
    /// </summary>
    public sealed class ResultView : MonoBehaviour
    {
        private const float CountUpDurationSec = 1.2f;
        private const float RankPunchDurationSec = 0.25f;

        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();
        private IMessageCatalog _catalog;

        private TextMeshProUGUI _scoreLabel;
        private TextMeshProUGUI _statsLabel;
        private TextMeshProUGUI _rankLabel;
        private ParticleSystem _confetti;

        private GameSnapshot _final;
        private string _rank = string.Empty;
        private float _animStartTime = -1f;
        private bool _rankShown;

        /// <summary>ViewFactory から一度だけ呼ぶ。</summary>
        public void Initialize(EventBus bus, IMessageCatalog catalog)
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            _catalog = catalog;

            UiBuilder.CreatePanel(transform, "ResultDim",
                new Rect(0f, ViewLayout.TopLetterboxHeight, ViewLayout.CanvasWidth,
                         ViewLayout.BottomLetterboxTop - ViewLayout.TopLetterboxHeight),
                new Color(0f, 0f, 0f, 0.72f));

            UiBuilder.CreateText(transform, "ResultTitle",
                new Rect(0f, 180f, ViewLayout.CanvasWidth, 120f), _catalog.Get("result.title"),
                88f, ViewPalette.TextPrimary, TextAlignmentOptions.Center);

            _scoreLabel = UiBuilder.CreateText(transform, "ResultScore",
                new Rect(0f, 360f, ViewLayout.CanvasWidth, 220f), "0",
                180f, ViewPalette.TextPrimary, TextAlignmentOptions.Center);

            _statsLabel = UiBuilder.CreateText(transform, "ResultStats",
                new Rect(0f, 620f, ViewLayout.CanvasWidth, 120f), string.Empty,
                52f, ViewPalette.TextSub, TextAlignmentOptions.Center);

            _rankLabel = UiBuilder.CreateTextAt(transform, "ResultRank",
                new Vector2(ViewLayout.CanvasWidth / 2f, 860f), new Vector2(500f, 260f),
                string.Empty, 220f, ViewPalette.TextPrimary);
            _rankLabel.gameObject.SetActive(false);

            CreateConfetti();
            _subscriptions.Add(bus.Subscribe<ResultReady>(OnResultReady));
        }

        public void Show()
        {
            gameObject.SetActive(true);
            RestartAnimation();
        }

        public void Hide() => gameObject.SetActive(false);

        private void OnResultReady(ResultReady e)
        {
            _final = e.Final;
            _rank = e.Rank ?? string.Empty;
            if (gameObject.activeSelf) RestartAnimation();
        }

        private void RestartAnimation()
        {
            _animStartTime = Time.time;
            _rankShown = false;
            _rankLabel.gameObject.SetActive(false);
            _scoreLabel.text = "0";
            _statsLabel.text = _final == null ? string.Empty : BuildStats(_final);
        }

        private static string BuildStats(GameSnapshot s)
        {
            var rate = s.BallsThrown > 0 ? Mathf.RoundToInt(100f * s.Hits / s.BallsThrown) : 0;
            return $"命中 {s.Hits}/{s.BallsThrown}　命中率 {rate}%　最大コンボ ×{s.MaxCombo}";
        }

        private void Update()
        {
            if (_animStartTime < 0f || _final == null) return;
            var elapsed = Time.time - _animStartTime;

            // スコアカウントアップ (イーズアウト)
            var t = Mathf.Clamp01(elapsed / CountUpDurationSec);
            var eased = 1f - (1f - t) * (1f - t);
            _scoreLabel.text = Mathf.RoundToInt(_final.Score * eased).ToString("N0");

            // カウントアップ完了後にランク発表
            if (t >= 1f && !_rankShown)
            {
                _rankShown = true;
                _rankLabel.text = _rank;
                _rankLabel.color = ViewPalette.RankColor(_rank);
                _rankLabel.gameObject.SetActive(true);
                if (_rank == "S" && _confetti != null)
                {
                    _confetti.transform.localPosition =
                        ViewLayout.ToCenterLocal(new Vector2(ViewLayout.CanvasWidth / 2f, 200f));
                    _confetti.Emit(140); // 紙吹雪は S ランクのみ (docs/05 §5.4.5)
                }
            }
            if (_rankShown)
            {
                var pt = Mathf.Clamp01((elapsed - CountUpDurationSec) / RankPunchDurationSec);
                _rankLabel.transform.localScale = Vector3.one * Mathf.Lerp(1.6f, 1f, pt);
            }
        }

        /// <summary>紙吹雪 ParticleSystem をコード生成 (バイナリアセット禁止)。</summary>
        private void CreateConfetti()
        {
            try
            {
                var go = new GameObject("Confetti", typeof(ParticleSystem));
                go.transform.SetParent(transform, false);
                _confetti = go.GetComponent<ParticleSystem>();

                var main = _confetti.main;
                main.loop = false;
                main.playOnAwake = false;
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(80f, 260f);
                main.startSize = new ParticleSystem.MinMaxCurve(10f, 22f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.gravityModifier = 60f; // px スケールの落下
                main.startColor = new ParticleSystem.MinMaxGradient(ViewPalette.Bonus, ViewPalette.RankB);
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.maxParticles = 512;

                var emission = _confetti.emission;
                emission.enabled = false;

                var shape = _confetti.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 60f;
                shape.radius = 40f;
                shape.rotation = new Vector3(90f, 0f, 0f); // 下向きへ散布

                var renderer = go.GetComponent<ParticleSystemRenderer>();
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("UI/Default");
                if (shader != null) renderer.material = new Material(shader);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"ResultView: 紙吹雪生成に失敗 (演出なしで続行): {ex.Message}");
                _confetti = null;
            }
        }

        private void OnDestroy()
        {
            foreach (var s in _subscriptions) s?.Dispose();
            _subscriptions.Clear();
        }
    }
}
