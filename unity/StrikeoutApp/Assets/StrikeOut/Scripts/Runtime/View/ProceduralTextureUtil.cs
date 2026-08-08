using System;
using UnityEngine;

namespace StrikeOut.View
{
    /// <summary>
    /// 手続き生成テクスチャのユーティリティ (バイナリアセット禁止方針, docs/05 §5.4.7 形状二重符号化)。
    /// すべて新規 Texture2D を返す純関数 (呼出し側が破棄責務を持つ)。
    /// </summary>
    public static class ProceduralTextureUtil
    {
        /// <summary>ピクセル塗り関数: (x, y, サイズ) → 色。</summary>
        public delegate Color32 PixelFunc(int x, int y, int w, int h);

        /// <summary>汎用: ピクセル関数からテクスチャを生成する。</summary>
        public static Texture2D Generate(int width, int height, PixelFunc func, string name)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "テクスチャ寸法は正の値");
            if (func == null) throw new ArgumentNullException(nameof(func));
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color32[width * height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    // Texture2D は左下原点なので y を反転し「上=y小」の設計座標感覚で塗る
                    pixels[(height - 1 - y) * width + x] = func(x, y, width, height);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static readonly Color32 Clear = new Color32(0, 0, 0, 0);

        private static float Dist(int x, int y, float cx, float cy)
        {
            var dx = x - cx;
            var dy = y - cy;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>ACTIVE 的: 実線円+同心リング+中央ボールアイコン (白ディスク)。</summary>
        public static Texture2D CircleWithRings(int size, Color fill)
        {
            var f = (Color32)fill;
            var rim = (Color32)(fill * 0.65f + Color.white * 0.35f);
            var white = new Color32(255, 255, 255, 255);
            return Generate(size, size, (x, y, w, h) =>
            {
                var r = w * 0.48f;
                var d = Dist(x, y, w / 2f, h / 2f);
                if (d > r) return Clear;
                if (d > r - w * 0.035f) return rim;                       // 外周実線
                if (Mathf.Abs(d - r * 0.72f) < w * 0.018f) return rim;     // 同心リング1
                if (Mathf.Abs(d - r * 0.48f) < w * 0.015f) return rim;     // 同心リング2
                if (d < r * 0.18f) return white;                           // ボールアイコン
                return f;
            }, "tgt_active");
        }

        /// <summary>DESIGNATED 的: 二重輪郭+薄い塗り (番号は TMP で重畳)。</summary>
        public static Texture2D DoubleOutlineCircle(int size, Color color)
        {
            var line = (Color32)color;
            var fill = (Color32)new Color(color.r, color.g, color.b, 0.30f);
            return Generate(size, size, (x, y, w, h) =>
            {
                var r = w * 0.48f;
                var d = Dist(x, y, w / 2f, h / 2f);
                if (d > r) return Clear;
                if (d > r - w * 0.035f) return line;                       // 外輪郭
                if (Mathf.Abs(d - r * 0.82f) < w * 0.02f) return line;     // 内輪郭 (二重)
                return fill;
            }, "tgt_designated");
        }

        /// <summary>EXTINGUISHED 的: 灰ハッチング+×。半透明化は Image 側の色で行う。</summary>
        public static Texture2D HatchedCircle(int size, Color color)
        {
            var baseCol = (Color32)color;
            var dark = (Color32)(color * 0.55f);
            return Generate(size, size, (x, y, w, h) =>
            {
                var r = w * 0.46f;
                var cx = w / 2f;
                var cy = h / 2f;
                var d = Dist(x, y, cx, cy);
                if (d > r) return Clear;
                var dx = x - cx;
                var dy = y - cy;
                // × 印 (対角2本, 太さ ~7% サイズ)
                if (Mathf.Abs(Mathf.Abs(dx) - Mathf.Abs(dy)) < w * 0.035f && d < r * 0.9f) return dark;
                // 斜めハッチング
                if (((x + y) % 24) < 6) return dark;
                return baseCol;
            }, "tgt_extinguished");
        }

        /// <summary>BONUS 的: 星型縁取り (縁の半径をスパイク変調) の金円。</summary>
        public static Texture2D StarRimCircle(int size, Color fill)
        {
            var f = (Color32)fill;
            var rim = (Color32)(fill * 0.7f + Color.white * 0.3f);
            var white = new Color32(255, 255, 255, 255);
            const int spikes = 10;
            return Generate(size, size, (x, y, w, h) =>
            {
                var cx = w / 2f;
                var cy = h / 2f;
                var dx = x - cx;
                var dy = y - cy;
                var d = Mathf.Sqrt(dx * dx + dy * dy);
                var ang = Mathf.Atan2(dy, dx);
                var rOuter = w * (0.42f + 0.055f * Mathf.Cos(spikes * ang)); // 星型縁
                if (d > rOuter) return Clear;
                if (d > rOuter - w * 0.04f) return rim;
                if (d < w * 0.10f) return white;                             // 中央キラ
                return f;
            }, "tgt_bonus");
        }

        /// <summary>柔らかい放射ディスク (波紋/インク/フラッシュ用)。中心不透明→縁で透過。</summary>
        public static Texture2D SoftDisc(int size)
        {
            return Generate(size, size, (x, y, w, h) =>
            {
                var r = w * 0.5f;
                var d = Dist(x, y, w / 2f, h / 2f);
                if (d >= r) return Clear;
                var a = Mathf.Clamp01(1f - d / r);
                a = a * a * (3f - 2f * a); // smoothstep
                return new Color32(255, 255, 255, (byte)(a * 255f));
            }, "fx_softdisc");
        }

        /// <summary>中抜きリング (命中リング拡散用)。白で生成し Image の色で着色する。</summary>
        public static Texture2D Ring(int size, float thicknessRatio)
        {
            var t = Mathf.Clamp(thicknessRatio, 0.02f, 0.5f);
            return Generate(size, size, (x, y, w, h) =>
            {
                var rOut = w * 0.48f;
                var rIn = rOut * (1f - t);
                var d = Dist(x, y, w / 2f, h / 2f);
                if (d > rOut || d < rIn) return Clear;
                var mid = (rOut + rIn) / 2f;
                var half = (rOut - rIn) / 2f;
                var a = Mathf.Clamp01(1f - Mathf.Abs(d - mid) / half);
                return new Color32(255, 255, 255, (byte)(a * 255f));
            }, "fx_ring");
        }

        /// <summary>モード5 シャッタータイル: 縁取り+斜め光沢の矩形。白ベースで生成し着色は Image 側。</summary>
        public static Texture2D ShutterTile(int width, int height)
        {
            return Generate(width, height, (x, y, w, h) =>
            {
                const int border = 4;
                if (x < border || y < border || x >= w - border || y >= h - border)
                    return new Color32(255, 255, 255, 255);          // 縁
                var sheen = ((x + y) % 64) < 10 ? (byte)235 : (byte)210; // 斜め光沢
                return new Color32(sheen, sheen, sheen, 255);
            }, "reveal_tile");
        }

        /// <summary>単色 4×4 (パネル/帯用)。</summary>
        public static Texture2D Solid(Color color)
        {
            var c = (Color32)color;
            return Generate(4, 4, (x, y, w, h) => c, "solid");
        }

        /// <summary>縦グラデーション (アトラクト背景等)。top=上端色, bottom=下端色。</summary>
        public static Texture2D VerticalGradient(int width, int height, Color top, Color bottom)
        {
            return Generate(width, height, (x, y, w, h) =>
            {
                var t = h <= 1 ? 0f : (float)y / (h - 1);
                return (Color32)Color.Lerp(top, bottom, t);
            }, "gradient");
        }

        /// <summary>Texture2D → 等倍 Sprite (100px/unit, 中央 pivot)。</summary>
        public static Sprite ToSprite(Texture2D tex)
        {
            if (tex == null) throw new ArgumentNullException(nameof(tex));
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
