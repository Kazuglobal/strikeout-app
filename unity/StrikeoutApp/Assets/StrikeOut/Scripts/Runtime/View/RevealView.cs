using System;
using System.Collections.Generic;
using StrikeOut.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StrikeOut.View
{
    /// <summary>
    /// モード5: 隠しイラスト+25 タイルシャッター (docs/05 §5.2.3 / §5.5.5)。
    /// タイルは (160,150) 起点 320×180 の 5×5 を空隙なく敷く。
    /// TargetChanged(Extinguished/HitAnim) で当該タイルをディゾルブし背後の絵を出す。
    /// 的の円 (視覚) は GridView が重畳描画する — 本ビューは背景とシャッターのみを担う。
    /// </summary>
    public sealed class RevealView : MonoBehaviour
    {
        private const float DissolveDurationSec = 0.4f;
        private const int TileCount = 25;

        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();
        private readonly Image[] _tiles = new Image[TileCount];
        private readonly float[] _dissolveStart = new float[TileCount]; // <0 = 非ディゾルブ中

        private readonly Dictionary<string, Sprite> _artSprites = new Dictionary<string, Sprite>();
        private IRevealArtProvider _artProvider;
        private IMessageCatalog _catalog;
        private Image _artImage;
        private TextMeshProUGUI _progressLabel;
        private string _currentSetId = string.Empty;

        /// <summary>ViewFactory から一度だけ呼ぶ。25 シャッターはここで構築する。</summary>
        public void Initialize(EventBus bus, IMessageCatalog catalog, IRevealArtProvider artProvider,
                               ViewSprites sprites)
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            if (artProvider == null) throw new ArgumentNullException(nameof(artProvider));
            if (sprites == null) throw new ArgumentNullException(nameof(sprites));
            _artProvider = artProvider;
            _catalog = catalog;

            // 背景イラスト (1600×900, 有効帯中央寄せ)。ShowSet まではスプライト無し=背景色で塗る
            _artImage = UiBuilder.CreatePanel(transform, "RevealArt",
                new Rect(ViewLayout.Grid5OriginX, ViewLayout.Grid5OriginY,
                         ViewLayout.Grid5FieldW, ViewLayout.Grid5FieldH),
                ViewPalette.Background);

            // 25 シャッタータイル (空隙なし)
            for (var id = 1; id <= TileCount; id++)
            {
                var rect = ViewLayout.Grid5TileRect(id);
                var tile = UiBuilder.CreatePanel(transform, $"Shutter_{id}", rect,
                    new Color(0.16f, 0.20f, 0.32f, 1f));
                tile.sprite = sprites.Tile;
                tile.type = Image.Type.Simple;
                _tiles[id - 1] = tile;
                _dissolveStart[id - 1] = -1f;
            }

            // 進捗表示 (上部HUD帯右側, docs/05 §5.5.5 リビール率 n/25)
            _progressLabel = UiBuilder.CreateText(transform, "RevealProgress",
                new Rect(1380f, 70f, 480f, 80f), string.Empty, 52f,
                ViewPalette.TextPrimary, TextAlignmentOptions.MidlineRight);

            _subscriptions.Add(bus.Subscribe<TargetChanged>(OnTargetChanged));
            _subscriptions.Add(bus.Subscribe<RevealProgress>(OnRevealProgress));
        }

        /// <summary>タイル配列 (テスト検証用の読み取り専用アクセス)。index = 的番号-1。</summary>
        public IReadOnlyList<Image> Tiles => _tiles;

        /// <summary>セット切替: 背景イラストをロードし全シャッターを閉じる。</summary>
        public void ShowSet(string setId)
        {
            _currentSetId = setId ?? string.Empty;
            try
            {
                if (!_artSprites.TryGetValue(_currentSetId, out var sprite) || sprite == null)
                {
                    var tex = _artProvider.GetArt(_currentSetId,
                        (int)ViewLayout.Grid5FieldW, (int)ViewLayout.Grid5FieldH);
                    sprite = ProceduralTextureUtil.ToSprite(tex);
                    _artSprites[_currentSetId] = sprite;
                }
                _artImage.sprite = sprite;
                _artImage.color = Color.white;
            }
            catch (Exception ex)
            {
                // イラスト供給失敗でもゲームは続行 (シャッターのみで進行可能)
                Debug.LogError($"RevealView: イラスト取得に失敗 setId={_currentSetId}: {ex.Message}");
                _artImage.sprite = null;
                _artImage.color = ViewPalette.Background;
            }
            ResetShutters();
        }

        /// <summary>全シャッターを閉じ直す (次イラスト遷移時)。</summary>
        public void ResetShutters()
        {
            for (var i = 0; i < TileCount; i++)
            {
                _dissolveStart[i] = -1f;
                var tile = _tiles[i];
                if (tile == null) continue;
                tile.gameObject.SetActive(true);
                var c = tile.color;
                tile.color = new Color(c.r, c.g, c.b, 1f);
            }
        }

        public void Show() => gameObject.SetActive(true);
        public void Hide() => gameObject.SetActive(false);

        private void OnTargetChanged(TargetChanged e)
        {
            if (e.TargetId < 1 || e.TargetId > TileCount) return;
            var i = e.TargetId - 1;
            switch (e.State)
            {
                case TargetState.HitAnim:
                case TargetState.Extinguished:
                    if (_dissolveStart[i] < 0f && _tiles[i] != null && _tiles[i].gameObject.activeSelf)
                        _dissolveStart[i] = Time.time;
                    break;
                case TargetState.Active:
                case TargetState.Spawning:
                case TargetState.Respawning:
                    _dissolveStart[i] = -1f;
                    if (_tiles[i] != null)
                    {
                        _tiles[i].gameObject.SetActive(true);
                        var c = _tiles[i].color;
                        _tiles[i].color = new Color(c.r, c.g, c.b, 1f);
                    }
                    break;
            }
        }

        private void OnRevealProgress(RevealProgress e)
        {
            if (_progressLabel == null) return;
            if (!string.IsNullOrEmpty(e.SetId) && e.SetId != _currentSetId) ShowSet(e.SetId);
            var remaining = e.Total - e.Removed;
            var text = $"{e.Removed}/{e.Total}";
            if (remaining > 0 && remaining <= 3)
                text = $"{_catalog.Get("mode5.almost")}  {text}"; // 「あと少し！」煽り
            _progressLabel.text = text;
        }

        private void Update()
        {
            for (var i = 0; i < TileCount; i++)
            {
                if (_dissolveStart[i] < 0f) continue;
                var tile = _tiles[i];
                if (tile == null) { _dissolveStart[i] = -1f; continue; }
                var t = (Time.time - _dissolveStart[i]) / DissolveDurationSec;
                if (t >= 1f)
                {
                    tile.gameObject.SetActive(false);
                    _dissolveStart[i] = -1f;
                    continue;
                }
                var c = tile.color;
                tile.color = new Color(c.r, c.g, c.b, 1f - Mathf.Clamp01(t));
            }
        }

        private void OnDestroy()
        {
            foreach (var s in _subscriptions) s?.Dispose();
            _subscriptions.Clear();
            foreach (var sprite in _artSprites.Values)
            {
                if (sprite == null) continue;
                if (Application.isPlaying) Destroy(sprite);
                else DestroyImmediate(sprite);
            }
            _artSprites.Clear();
            // 供給元の寿命は本ビューに紐づく契約 (外部注入時も View 破棄で解放される)
            (_artProvider as IDisposable)?.Dispose();
        }
    }
}
