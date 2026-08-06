using System;
using System.Collections.Generic;
using StrikeOut.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StrikeOut.View
{
    /// <summary>
    /// 命中フィードバック演出 (docs/05 §5.4.4 の表どおり)。HitJudged を購読し (u,v) に発火する。
    /// Hit=リング拡散+スコアポップ / PERFECT(acc≥0.8)=金フラッシュ追加 / HitDead=淡い波紋 /
    /// MissWall=小さなインク跡 / MissOut・Debounced=演出なし。
    /// パーティクル (スパーク) はコード生成の ParticleSystem。
    /// </summary>
    public sealed class EffectsView : MonoBehaviour
    {
        private enum FxKind { Ring, Flash, Ripple, Ink, TextPop }

        private sealed class FxItem
        {
            public RectTransform Rt;
            public Image Image;          // Ring/Flash/Ripple/Ink 用 (TextPop では null)
            public TextMeshProUGUI Text; // TextPop 用
            public FxKind Kind;
            public float StartTime;
            public float Duration;
            public Vector2 Origin;       // 設計px
            public Color BaseColor;
            public float BaseSize;
            public bool Active;
        }

        private const int PoolSize = 24;

        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();
        private readonly List<FxItem> _pool = new List<FxItem>(PoolSize);
        private IMessageCatalog _catalog;
        private ViewSprites _sprites;
        private ParticleSystem _sparks;

        /// <summary>ViewFactory から一度だけ呼ぶ。</summary>
        public void Initialize(EventBus bus, IMessageCatalog catalog, ViewSprites sprites)
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            if (sprites == null) throw new ArgumentNullException(nameof(sprites));
            _catalog = catalog;
            _sprites = sprites;
            CreateSparkSystem();
            _subscriptions.Add(bus.Subscribe<HitJudged>(OnHitJudged));
        }

        public void Show() => gameObject.SetActive(true);
        public void Hide() => gameObject.SetActive(false);

        private void OnHitJudged(HitJudged e)
        {
            var p = new Vector2(e.Raw.U, e.Raw.V);
            switch (e.Result.Kind)
            {
                case HitJudgeKind.Hit:
                    Spawn(FxKind.Ring, p, ViewPalette.Active, 200f, 0.4f);
                    SpawnText(p + new Vector2(0f, -60f), _catalog.Get("common.hit"),
                        ViewPalette.TextPrimary, 0.4f);
                    EmitSparks(p, 24);
                    if (e.Result.CenterAccuracy >= ViewPalette.PerfectAccuracy)
                    {
                        // PERFECT: 追加の金フラッシュ+表示 (持続 500ms)
                        Spawn(FxKind.Flash, p, ViewPalette.Bonus, 420f, 0.5f);
                        SpawnText(p + new Vector2(0f, -140f), _catalog.Get("common.perfect"),
                            ViewPalette.Bonus, 0.5f);
                        EmitSparks(p, 16);
                    }
                    break;
                case HitJudgeKind.HitDead:
                    Spawn(FxKind.Ripple, p, ViewPalette.RippleFaint, 160f, 0.2f);
                    break;
                case HitJudgeKind.MissWall:
                    Spawn(FxKind.Ink, p, ViewPalette.InkMark, 90f, 0.3f);
                    break;
                case HitJudgeKind.MissOut:
                case HitJudgeKind.Debounced:
                default:
                    break; // 演出なし (誤検知を演出化しない)
            }
        }

        private void Spawn(FxKind kind, Vector2 designPos, Color color, float sizePx, float durationSec)
        {
            var item = Acquire(kind != FxKind.TextPop);
            item.Kind = kind;
            item.StartTime = Time.time;
            item.Duration = durationSec;
            item.Origin = designPos;
            item.BaseColor = color;
            item.BaseSize = sizePx;
            item.Active = true;

            UiBuilder.SetCentered(item.Rt, designPos, new Vector2(sizePx, sizePx));
            item.Rt.gameObject.SetActive(true);
            if (item.Image != null)
            {
                item.Image.sprite = kind == FxKind.Ring ? _sprites.Ring : _sprites.SoftDisc;
                item.Image.color = color;
            }
        }

        private void SpawnText(Vector2 designPos, string text, Color color, float durationSec)
        {
            var item = Acquire(false);
            item.Kind = FxKind.TextPop;
            item.StartTime = Time.time;
            item.Duration = durationSec;
            item.Origin = designPos;
            item.BaseColor = color;
            item.BaseSize = 260f;
            item.Active = true;

            UiBuilder.SetCentered(item.Rt, designPos, new Vector2(420f, 120f));
            item.Rt.gameObject.SetActive(true);
            if (item.Text != null)
            {
                item.Text.text = text;
                item.Text.color = color;
            }
        }

        /// <summary>プールから取得。不足時は最古の稼働アイテムを回収する。</summary>
        private FxItem Acquire(bool wantsImage)
        {
            FxItem oldest = null;
            foreach (var it in _pool)
            {
                var matches = wantsImage ? it.Image != null : it.Text != null;
                if (!matches) continue;
                if (!it.Active) return it;
                if (oldest == null || it.StartTime < oldest.StartTime) oldest = it;
            }
            if (_pool.Count < PoolSize || oldest == null) return CreateItem(wantsImage);
            return oldest;
        }

        private FxItem CreateItem(bool withImage)
        {
            var item = new FxItem();
            if (withImage)
            {
                var img = UiBuilder.CreateImageAt(transform, "Fx", Vector2.zero,
                    new Vector2(64f, 64f), _sprites.SoftDisc, Color.clear);
                item.Image = img;
                item.Rt = (RectTransform)img.transform;
            }
            else
            {
                var txt = UiBuilder.CreateTextAt(transform, "FxText", Vector2.zero,
                    new Vector2(420f, 120f), string.Empty, 64f, Color.clear);
                item.Text = txt;
                item.Rt = (RectTransform)txt.transform;
            }
            item.Rt.gameObject.SetActive(false);
            _pool.Add(item);
            return item;
        }

        private void Update()
        {
            foreach (var it in _pool)
            {
                if (!it.Active) continue;
                var t = (Time.time - it.StartTime) / it.Duration;
                if (t >= 1f)
                {
                    it.Active = false;
                    it.Rt.gameObject.SetActive(false);
                    continue;
                }
                Animate(it, Mathf.Clamp01(t));
            }
        }

        private static void Animate(FxItem it, float t)
        {
            var fade = 1f - t;
            switch (it.Kind)
            {
                case FxKind.Ring:      // リング拡散: 0.4→2.2倍へ拡大しつつ消える
                    it.Rt.localScale = Vector3.one * Mathf.Lerp(0.4f, 2.2f, t);
                    SetAlpha(it, it.BaseColor.a * fade);
                    break;
                case FxKind.Flash:     // 金フラッシュ: 明→拡大しつつ減衰
                    it.Rt.localScale = Vector3.one * Mathf.Lerp(1f, 1.5f, t);
                    SetAlpha(it, 0.85f * fade);
                    break;
                case FxKind.Ripple:    // 淡い波紋
                    it.Rt.localScale = Vector3.one * Mathf.Lerp(0.5f, 1.4f, t);
                    SetAlpha(it, it.BaseColor.a * fade);
                    break;
                case FxKind.Ink:       // インク跡: 静止したままフェード
                    it.Rt.localScale = Vector3.one * Mathf.Lerp(0.9f, 1.05f, t);
                    SetAlpha(it, it.BaseColor.a * fade);
                    break;
                case FxKind.TextPop:   // 上方 80px へ浮上しつつ消える
                    it.Rt.anchoredPosition = ViewLayout.ToAnchored(it.Origin) + new Vector2(0f, 80f * t);
                    if (it.Text != null)
                        it.Text.color = new Color(it.BaseColor.r, it.BaseColor.g, it.BaseColor.b, fade);
                    break;
            }
        }

        private static void SetAlpha(FxItem it, float a)
        {
            if (it.Image == null) return;
            var c = it.BaseColor;
            it.Image.color = new Color(c.r, c.g, c.b, Mathf.Clamp01(a));
        }

        /// <summary>スパーク用 ParticleSystem をコード生成する (バイナリアセット禁止)。</summary>
        private void CreateSparkSystem()
        {
            try
            {
                var go = new GameObject("Sparks", typeof(ParticleSystem));
                go.transform.SetParent(transform, false);
                _sparks = go.GetComponent<ParticleSystem>();

                var main = _sparks.main;
                main.loop = false;
                main.playOnAwake = false;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(120f, 320f);
                main.startSize = new ParticleSystem.MinMaxCurve(6f, 14f);
                main.startColor = new ParticleSystem.MinMaxGradient(ViewPalette.Active, ViewPalette.Bonus);
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.maxParticles = 256;

                var emission = _sparks.emission;
                emission.enabled = false; // Emit() でのみ発火

                var shape = _sparks.shape;
                shape.shapeType = ParticleSystemShapeType.Circle;
                shape.radius = 4f;

                var renderer = go.GetComponent<ParticleSystemRenderer>();
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("UI/Default");
                if (shader != null) renderer.material = new Material(shader);
            }
            catch (Exception ex)
            {
                // パーティクル生成失敗は致命でない (UI 演出のみで続行)
                Debug.LogWarning($"EffectsView: スパーク生成に失敗 (UI演出のみで続行): {ex.Message}");
                _sparks = null;
            }
        }

        private void EmitSparks(Vector2 designPos, int count)
        {
            if (_sparks == null) return;
            _sparks.transform.localPosition = ViewLayout.ToCenterLocal(designPos);
            _sparks.Emit(count);
        }

        private void OnDisable()
        {
            foreach (var it in _pool)
            {
                it.Active = false;
                if (it.Rt != null) it.Rt.gameObject.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            foreach (var s in _subscriptions) s?.Dispose();
            _subscriptions.Clear();
        }
    }
}
