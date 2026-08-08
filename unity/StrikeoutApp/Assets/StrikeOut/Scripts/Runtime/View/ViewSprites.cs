using System;
using System.Collections.Generic;
using UnityEngine;

namespace StrikeOut.View
{
    /// <summary>的の視覚スタイル (docs/05 §5.4.7)。TargetState とは別軸の「見た目」区分。</summary>
    public enum TargetVisualStyle
    {
        Active,        // 青 実線円+同心リング
        Designated,    // 橙 二重輪郭+番号
        Extinguished,  // 灰 ハッチング+×
        Bonus,         // 金 星型縁取り
    }

    /// <summary>
    /// View 全体で共有する手続き生成スプライトのライブラリ。
    /// ViewFactory が 1 個生成し、ViewRoot の破棄時に Destroy() でテクスチャごと解放する。
    /// </summary>
    public sealed class ViewSprites
    {
        private const int TargetTexSize = 256;
        private const int FxTexSize = 128;

        private readonly List<Texture2D> _ownedTextures = new List<Texture2D>();
        private readonly Dictionary<TargetVisualStyle, Sprite> _targetSprites =
            new Dictionary<TargetVisualStyle, Sprite>();

        public Sprite SoftDisc { get; private set; }
        public Sprite Ring { get; private set; }
        public Sprite Tile { get; private set; }
        public Sprite Solid { get; private set; }

        private bool _built;

        /// <summary>全スプライトを生成する。二重呼出しは無視 (冪等)。</summary>
        public void Build()
        {
            if (_built) return;
            _targetSprites[TargetVisualStyle.Active] =
                Own(ProceduralTextureUtil.CircleWithRings(TargetTexSize, ViewPalette.Active));
            _targetSprites[TargetVisualStyle.Designated] =
                Own(ProceduralTextureUtil.DoubleOutlineCircle(TargetTexSize, ViewPalette.Designated));
            _targetSprites[TargetVisualStyle.Extinguished] =
                Own(ProceduralTextureUtil.HatchedCircle(TargetTexSize, ViewPalette.Extinguished));
            _targetSprites[TargetVisualStyle.Bonus] =
                Own(ProceduralTextureUtil.StarRimCircle(TargetTexSize, ViewPalette.Bonus));

            SoftDisc = Own(ProceduralTextureUtil.SoftDisc(FxTexSize));
            Ring = Own(ProceduralTextureUtil.Ring(FxTexSize, 0.16f));
            Tile = Own(ProceduralTextureUtil.ShutterTile(160, 90)); // 320×180 の 1/2 スケール (拡大描画)
            Solid = Own(ProceduralTextureUtil.Solid(Color.white));
            _built = true;
        }

        /// <summary>スタイル別の的スプライト。未ビルド時は例外 (Factory 経由でのみ使う契約)。</summary>
        public Sprite Target(TargetVisualStyle style)
        {
            if (!_built) throw new InvalidOperationException("ViewSprites.Build() 前に Target() が呼ばれた");
            return _targetSprites[style];
        }

        private Sprite Own(Texture2D tex)
        {
            _ownedTextures.Add(tex);
            return ProceduralTextureUtil.ToSprite(tex);
        }

        /// <summary>生成テクスチャを破棄する (Editor/Player 両対応)。</summary>
        public void Destroy()
        {
            foreach (var tex in _ownedTextures)
            {
                if (tex == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(tex);
                else UnityEngine.Object.DestroyImmediate(tex);
            }
            _ownedTextures.Clear();
            _targetSprites.Clear();
            _built = false;
        }
    }
}
