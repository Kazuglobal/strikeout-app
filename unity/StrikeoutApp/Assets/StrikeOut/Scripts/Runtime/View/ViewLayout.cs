using System;
using UnityEngine;

namespace StrikeOut.View
{
    /// <summary>
    /// 投影キャンバス 1920×1200 のレイアウト正典 (docs/05 §5.2)。
    /// 設計座標は左上原点・y 下向き (投影ピクセルと同一)。Canvas 配置時は ToAnchored で変換する。
    /// 純粋な静的計算のみ (EditMode テスト対象)。
    /// </summary>
    public static class ViewLayout
    {
        public const float CanvasWidth = 1920f;
        public const float CanvasHeight = 1200f;

        // ---- 帯割付 (docs/05 §5.2.1) ----
        public const float TopLetterboxHeight = 60f;    // y:0–60 黒帯
        public const float TopHudTop = 60f;             // y:60–200 上部HUD帯
        public const float TopHudBottom = 200f;
        public const float PlayfieldTop = 200f;         // y:200–1040 プレイフィールド
        public const float PlayfieldBottom = 1040f;
        public const float BottomHudTop = 1040f;        // y:1040–1140 下部HUD帯
        public const float BottomHudBottom = 1140f;
        public const float BottomLetterboxTop = 1140f;  // y:1140–1200 黒帯

        public static Rect TopLetterboxRect => new Rect(0f, 0f, CanvasWidth, TopLetterboxHeight);
        public static Rect TopHudRect => new Rect(0f, TopHudTop, CanvasWidth, TopHudBottom - TopHudTop);
        public static Rect PlayfieldRect => new Rect(0f, PlayfieldTop, CanvasWidth, PlayfieldBottom - PlayfieldTop);
        public static Rect BottomHudRect => new Rect(0f, BottomHudTop, CanvasWidth, BottomHudBottom - BottomHudTop);
        public static Rect BottomLetterboxRect => new Rect(0f, BottomLetterboxTop, CanvasWidth, CanvasHeight - BottomLetterboxTop);

        // ---- 3×3 グリッド (docs/05 §5.2.2, モード1–4) ----
        public const int Grid3Cols = 3;
        public const int Grid3Rows = 3;
        public const float Grid3FieldX = 540f;          // フィールド左上原点 (水平中央寄せ)
        public const float Grid3FieldY = 200f;
        public const float Grid3CellSize = 280f;        // 840/3
        public const float Grid3DrawRadius = 100f;      // Normal=100% の描画半径
        public const float Grid3HitRadius = 120f;       // 判定半径 (描画+20px)

        // ---- 5×5 グリッド (docs/05 §5.2.3, モード5) ----
        public const int Grid5Cols = 5;
        public const int Grid5Rows = 5;
        public const float Grid5OriginX = 160f;         // (1920−1600)/2
        public const float Grid5OriginY = 150f;
        public const float Grid5CellW = 320f;           // 1600/5
        public const float Grid5CellH = 180f;           // 900/5
        public const float Grid5DrawRadius = 75f;       // 的直径(視覚)150px
        public const float Grid5FieldW = 1600f;
        public const float Grid5FieldH = 900f;

        /// <summary>3×3 的中心 (id=1..9, 左上=1〜右下=9)。→ x∈{680,960,1240}, y∈{340,620,900}</summary>
        public static Vector2 Grid3Center(int id)
        {
            if (id < 1 || id > Grid3Cols * Grid3Rows)
                throw new ArgumentOutOfRangeException(nameof(id), id, "3×3 の的番号は 1..9");
            var index = id - 1;
            var col = index % Grid3Cols;
            var row = index / Grid3Cols;
            return new Vector2(
                Grid3FieldX + Grid3CellSize / 2f + col * Grid3CellSize,
                Grid3FieldY + Grid3CellSize / 2f + row * Grid3CellSize);
        }

        /// <summary>5×5 的中心 (id=1..25, 左上=1〜右下=25)。</summary>
        public static Vector2 Grid5Center(int id)
        {
            if (id < 1 || id > Grid5Cols * Grid5Rows)
                throw new ArgumentOutOfRangeException(nameof(id), id, "5×5 の的番号は 1..25");
            var index = id - 1;
            var col = index % Grid5Cols;
            var row = index / Grid5Cols;
            return new Vector2(
                Grid5OriginX + Grid5CellW / 2f + col * Grid5CellW,
                Grid5OriginY + Grid5CellH / 2f + row * Grid5CellH);
        }

        /// <summary>
        /// 5×5 タイル矩形 (id=1..25)。設計px の左上座標+サイズ。
        /// タイルは (160,150) 起点で 320×180 を空隙なく敷き詰める (docs/05 §5.2.3)。
        /// </summary>
        public static Rect Grid5TileRect(int id)
        {
            if (id < 1 || id > Grid5Cols * Grid5Rows)
                throw new ArgumentOutOfRangeException(nameof(id), id, "5×5 の的番号は 1..25");
            var index = id - 1;
            var col = index % Grid5Cols;
            var row = index / Grid5Cols;
            return new Rect(
                Grid5OriginX + col * Grid5CellW,
                Grid5OriginY + row * Grid5CellH,
                Grid5CellW,
                Grid5CellH);
        }

        /// <summary>
        /// タイル内包判定 (半開区間 [x, x+w) × [y, y+h))。空隙なし・重複なしの被覆をテストで保証する。
        /// </summary>
        public static bool TileContains(Rect tile, Vector2 designPx)
        {
            return designPx.x >= tile.x && designPx.x < tile.x + tile.width
                && designPx.y >= tile.y && designPx.y < tile.y + tile.height;
        }

        /// <summary>
        /// 設計座標 (左上原点・y下向き) → RectTransform.anchoredPosition (アンカー左上・pivot 任意) 変換。
        /// 親を左上アンカーにした場合、anchoredPosition = (x, −y)。
        /// </summary>
        public static Vector2 ToAnchored(Vector2 designPx)
        {
            return new Vector2(designPx.x, -designPx.y);
        }

        /// <summary>設計座標 → キャンバス中心原点のローカル座標 (ParticleSystem 等 Transform 配置用)。</summary>
        public static Vector2 ToCenterLocal(Vector2 designPx)
        {
            return new Vector2(designPx.x - CanvasWidth / 2f, CanvasHeight / 2f - designPx.y);
        }
    }
}
