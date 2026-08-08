using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StrikeOut.View
{
    /// <summary>
    /// コードからの UI 構築ヘルパ (シーン/プレハブ依存禁止方針)。
    /// 設計座標 (左上原点・y下向き, 1920×1200) を左上アンカーの RectTransform に写像する。
    /// </summary>
    internal static class UiBuilder
    {
        /// <summary>フルストレッチの空コンテナ (レイヤ用)。</summary>
        public static RectTransform CreateLayer(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }

        /// <summary>設計矩形 (左上座標+サイズ) に置く矩形パネル (Image)。pivot は左上。</summary>
        public static Image CreatePanel(Transform parent, string name, Rect designRect, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            SetTopLeftRect(rt, designRect);
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>設計座標 center を中心に size で置くスプライト Image。pivot は中央。</summary>
        public static Image CreateImageAt(Transform parent, string name, Vector2 designCenter, Vector2 size,
                                          Sprite sprite, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            SetCentered(rt, designCenter, size);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>設計矩形に置くテキスト (TMP, 既定フォント)。</summary>
        public static TextMeshProUGUI CreateText(Transform parent, string name, Rect designRect, string text,
                                                 float fontSize, Color color, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            SetTopLeftRect(rt, designRect);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = text ?? string.Empty;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            return tmp;
        }

        /// <summary>設計座標 center を中心に置くテキスト (演出ポップ等)。</summary>
        public static TextMeshProUGUI CreateTextAt(Transform parent, string name, Vector2 designCenter, Vector2 size,
                                                   string text, float fontSize, Color color)
        {
            var tmp = CreateText(parent, name,
                new Rect(designCenter.x - size.x / 2f, designCenter.y - size.y / 2f, size.x, size.y),
                text, fontSize, color, TextAlignmentOptions.Center);
            return tmp;
        }

        /// <summary>RectTransform を「左上アンカー・左上 pivot・設計矩形」に設定する。</summary>
        public static void SetTopLeftRect(RectTransform rt, Rect designRect)
        {
            if (rt == null) throw new ArgumentNullException(nameof(rt));
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(designRect.width, designRect.height);
            rt.anchoredPosition = ViewLayout.ToAnchored(new Vector2(designRect.x, designRect.y));
        }

        /// <summary>RectTransform を「左上アンカー・中央 pivot・設計中心座標」に設定する。</summary>
        public static void SetCentered(RectTransform rt, Vector2 designCenter, Vector2 size)
        {
            if (rt == null) throw new ArgumentNullException(nameof(rt));
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.anchoredPosition = ViewLayout.ToAnchored(designCenter);
        }

        /// <summary>Editor/Player 両対応の GameObject 破棄。</summary>
        public static void SafeDestroy(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(go);
            else UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
