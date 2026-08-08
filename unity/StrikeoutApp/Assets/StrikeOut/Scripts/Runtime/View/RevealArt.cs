using System;
using System.Collections.Generic;
using UnityEngine;

namespace StrikeOut.View
{
    /// <summary>
    /// モード5 隠しイラストの供給抽象 (docs/05 §5.5.5)。
    /// 後日 1600×900 PNG 実素材へ差替える際は、この interface の実装を
    /// ファイル読込版 (Texture2D.LoadImage) に置換するだけでよい。
    /// </summary>
    public interface IRevealArtProvider
    {
        /// <summary>setId (dinosaur/monster/meteor/volcano/robot) のイラストを返す。未知IDでも null を返さない契約。</summary>
        Texture2D GetArt(string setId, int width, int height);
    }

    /// <summary>
    /// 手続き生成プレースホルダ実装。セット毎に色調グラデ+シルエット風図形で 5 種を区別する。
    /// 生成結果はサイズ×setId でキャッシュし、Dispose で解放する。
    /// </summary>
    public sealed class ProceduralRevealArtProvider : IRevealArtProvider, IDisposable
    {
        /// <summary>正準セットキー (docs/05 §5.5.5, 全章統一)。</summary>
        public static readonly IReadOnlyList<string> CanonicalSetIds =
            new[] { "dinosaur", "monster", "meteor", "volcano", "robot" };

        private readonly Dictionary<string, Texture2D> _cache = new Dictionary<string, Texture2D>();

        public Texture2D GetArt(string setId, int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "イラスト寸法は正の値");
            var key = $"{setId}:{width}x{height}";
            if (_cache.TryGetValue(key, out var cached) && cached != null) return cached;
            var tex = Generate(setId ?? string.Empty, width, height);
            _cache[key] = tex;
            return tex;
        }

        public void Dispose()
        {
            foreach (var tex in _cache.Values)
            {
                if (tex == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(tex);
                else UnityEngine.Object.DestroyImmediate(tex);
            }
            _cache.Clear();
        }

        private static Texture2D Generate(string setId, int w, int h)
        {
            switch (setId)
            {
                case "dinosaur":
                    return Silhouette(setId, w, h,
                        ViewPalette.FromHex("#DFF3D8"), ViewPalette.FromHex("#5A8F4E"),
                        ViewPalette.FromHex("#2E4A28"), DinosaurShape);
                case "monster":
                    return Silhouette(setId, w, h,
                        ViewPalette.FromHex("#E8DDF5"), ViewPalette.FromHex("#7E5FA8"),
                        ViewPalette.FromHex("#3A2A55"), CastleShape);
                case "meteor":
                    return Silhouette(setId, w, h,
                        ViewPalette.FromHex("#0E1B3A"), ViewPalette.FromHex("#28407A"),
                        ViewPalette.FromHex("#F2C037"), MeteorShape);
                case "volcano":
                    return Silhouette(setId, w, h,
                        ViewPalette.FromHex("#FCE3C8"), ViewPalette.FromHex("#D96C2C"),
                        ViewPalette.FromHex("#5A2116"), VolcanoShape);
                case "robot":
                    return Silhouette(setId, w, h,
                        ViewPalette.FromHex("#D9EEF2"), ViewPalette.FromHex("#4E8C99"),
                        ViewPalette.FromHex("#233B44"), RobotShape);
                default:
                    // 未知セット: 中立グラデのみ (落とさない)
                    return ProceduralTextureUtil.VerticalGradient(w, h,
                        ViewPalette.FromHex("#39415C"), ViewPalette.FromHex("#141A2E"));
            }
        }

        /// <summary>正規化座標 (u∈[0,1] 左→右, v∈[0,1] 上→下) でシルエット内なら true。</summary>
        private delegate bool ShapeFunc(float u, float v);

        private static Texture2D Silhouette(string name, int w, int h, Color top, Color bottom, Color shape,
                                            ShapeFunc inShape)
        {
            var shapeCol = (Color32)shape;
            return ProceduralTextureUtil.Generate(w, h, (x, y, tw, th) =>
            {
                var u = tw <= 1 ? 0f : (float)x / (tw - 1);
                var v = th <= 1 ? 0f : (float)y / (th - 1);
                if (inShape(u, v)) return shapeCol;
                return (Color32)Color.Lerp(top, bottom, v);
            }, $"reveal_{name}");
        }

        private static bool InEllipse(float u, float v, float cx, float cy, float rx, float ry)
        {
            var du = (u - cx) / rx;
            var dv = (v - cy) / ry;
            return du * du + dv * dv <= 1f;
        }

        private static bool InRect(float u, float v, float x, float y, float w, float h)
        {
            return u >= x && u <= x + w && v >= y && v <= y + h;
        }

        /// <summary>上向き三角形 (頂点 (cx, topV), 底辺 v=baseV, 半幅 halfW)。</summary>
        private static bool InTriangle(float u, float v, float cx, float topV, float baseV, float halfW)
        {
            if (v < topV || v > baseV) return false;
            var t = (v - topV) / Mathf.Max(baseV - topV, 1e-4f);
            return Mathf.Abs(u - cx) <= halfW * t;
        }

        // ---- 各セットのシルエット (簡易・区別可能であることが目的のプレースホルダ) ----

        private static bool DinosaurShape(float u, float v)
        {
            // 胴体+首+頭+背中の板状突起
            if (InEllipse(u, v, 0.52f, 0.72f, 0.22f, 0.14f)) return true;              // 胴体
            if (InRect(u, v, 0.30f, 0.38f, 0.07f, 0.36f)) return true;                 // 首
            if (InEllipse(u, v, 0.31f, 0.34f, 0.08f, 0.06f)) return true;              // 頭
            for (var i = 0; i < 4; i++)                                                // 背板
            {
                if (InTriangle(u, v, 0.44f + i * 0.08f, 0.48f, 0.60f, 0.03f)) return true;
            }
            if (InRect(u, v, 0.68f, 0.70f, 0.18f, 0.05f)) return true;                 // 尾
            return false;
        }

        private static bool CastleShape(float u, float v)
        {
            // モンスター城: 塔2本+城壁+狭間
            if (InRect(u, v, 0.30f, 0.30f, 0.10f, 0.55f)) return true;                 // 左塔
            if (InRect(u, v, 0.60f, 0.24f, 0.10f, 0.61f)) return true;                 // 右塔
            if (InRect(u, v, 0.36f, 0.60f, 0.28f, 0.25f)) return true;                 // 城壁
            if (InTriangle(u, v, 0.35f, 0.20f, 0.30f, 0.07f)) return true;             // 左塔屋根
            if (InTriangle(u, v, 0.65f, 0.14f, 0.24f, 0.07f)) return true;             // 右塔屋根
            for (var i = 0; i < 4; i++)                                                // 狭間 (城壁上端)
            {
                if (InRect(u, v, 0.37f + i * 0.07f, 0.55f, 0.035f, 0.05f)) return true;
            }
            return false;
        }

        private static bool MeteorShape(float u, float v)
        {
            if (InEllipse(u, v, 0.62f, 0.42f, 0.13f, 0.20f)) return true;              // 隕石本体
            for (var i = 0; i < 3; i++)                                                // 尾を引く軌跡線
            {
                var offset = (i - 1) * 0.06f;
                var du = u - 0.10f;
                var lineV = 0.14f + offset + du * 0.42f;
                if (u < 0.60f && u > 0.05f && Mathf.Abs(v - lineV) < 0.015f) return true;
            }
            if (InEllipse(u, v, 0.20f, 0.75f, 0.05f, 0.08f)) return true;              // 小隕石
            return false;
        }

        private static bool VolcanoShape(float u, float v)
        {
            // 台形の山体 (頂上に火口の切欠き) + 噴煙
            if (InTriangle(u, v, 0.50f, 0.28f, 0.88f, 0.34f)
                && !InRect(u, v, 0.44f, 0.28f, 0.12f, 0.08f)) return true;             // 山体−火口
            if (InEllipse(u, v, 0.50f, 0.16f, 0.10f, 0.07f)) return true;              // 噴煙
            if (InEllipse(u, v, 0.60f, 0.10f, 0.06f, 0.05f)) return true;              // 噴煙2
            return false;
        }

        private static bool RobotShape(float u, float v)
        {
            if (InRect(u, v, 0.40f, 0.20f, 0.20f, 0.16f)) return true;                 // 頭
            if (InRect(u, v, 0.34f, 0.40f, 0.32f, 0.32f)) return true;                 // 胴体
            if (InRect(u, v, 0.24f, 0.42f, 0.08f, 0.24f)) return true;                 // 左腕
            if (InRect(u, v, 0.68f, 0.42f, 0.08f, 0.24f)) return true;                 // 右腕
            if (InRect(u, v, 0.38f, 0.74f, 0.09f, 0.16f)) return true;                 // 左脚
            if (InRect(u, v, 0.53f, 0.74f, 0.09f, 0.16f)) return true;                 // 右脚
            if (InRect(u, v, 0.49f, 0.10f, 0.02f, 0.10f)) return true;                 // アンテナ
            return false;
        }
    }
}
