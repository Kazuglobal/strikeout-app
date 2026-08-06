using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.HitEmit;

/// <summary>
/// 投影ピクセル座標 → セル番号の解決器 (docs/04 §4.6 半径基準帰属, docs/10 §10.1 cell 規約)。
/// <para>
/// セル番号は左上原点・行優先 (row-major): 3x3 は 0–8、5x5 は 0–24。
/// どの的中心からも判定半径 (hitRadiusPx × targetSizePct) 以内に入らない点はガター (cell = -1)。
/// activeRegionPx の外へ gridOutlierRejectPx を超えて外れる点はイベント自体を破棄 (null)。
/// </para>
/// <para>
/// セル中心の算出式 (各軸独立、margin/gap は当該軸の activeRegion 寸法に対する比率):
/// <code>
///   margin   = 軸長 × marginPct            (両端)
///   gap      = 軸長 × gapPct               (セル間、n-1 箇所)
///   cellSize = (軸長 − 2·margin − (n−1)·gap) / n
///   center_i = 原点 + margin + cellSize/2 + i·(cellSize + gap)
/// </code>
/// </para>
/// 本クラスは構築後イミュータブルでスレッド安全。レイアウト/難易度の切替は新インスタンス生成で行う。
/// </summary>
public sealed class CellResolver
{
    /// <summary>どの的にも入らなかった場合のセル値 (ガター)。ICD (docs/10 §10.1) の cell = -1。</summary>
    public const int GutterCell = -1;

    private readonly ProjPx[] _centers;
    private readonly float _left;
    private readonly float _right;
    private readonly float _top;
    private readonly float _bottom;

    /// <summary>実効判定半径 [px] = hitRadiusPx × targetSizePct。</summary>
    public float HitRadiusPx { get; }

    /// <summary>セル総数 (Cols × Rows)。</summary>
    public int CellCount => _centers.Length;

    /// <summary>各セルの中心投影ピクセル。インデックス = セル番号 (行優先)。</summary>
    public IReadOnlyList<ProjPx> CellCenters => _centers;

    /// <param name="layout">的レイアウト (targets.json の 1 エントリ)。</param>
    /// <param name="region">有効表示帯 (calibration.json projector.activeRegionPx。レターボックス)。</param>
    /// <param name="gridOutlierRejectPx">有効表示帯からこの距離 [px] を超えて外れた点を破棄する閾値。</param>
    /// <param name="targetSizePct">難易度による的サイズ倍率 (docs/10 §10.4: Hard = 0.70)。判定半径に比例適用。</param>
    /// <exception cref="ArgumentNullException">layout / region が null。</exception>
    /// <exception cref="ArgumentException">レイアウト値が不正 (セル寸法が正にならない等)。</exception>
    /// <exception cref="ArgumentOutOfRangeException">数値パラメータが範囲外。</exception>
    public CellResolver(
        LayoutConfig layout,
        ActiveRegionConfig region,
        int gridOutlierRejectPx,
        float targetSizePct)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(region);

        if (layout.Cols < 1 || layout.Rows < 1)
            throw new ArgumentException($"cols/rows は 1 以上が必要です (cols={layout.Cols}, rows={layout.Rows})。", nameof(layout));
        if (layout.MarginPct is < 0 or >= 0.5)
            throw new ArgumentException($"marginPct は [0, 0.5) が必要です (marginPct={layout.MarginPct})。", nameof(layout));
        if (layout.GapPct < 0)
            throw new ArgumentException($"gapPct は 0 以上が必要です (gapPct={layout.GapPct})。", nameof(layout));
        if (layout.HitRadiusPx <= 0)
            throw new ArgumentException($"hitRadiusPx は正が必要です (hitRadiusPx={layout.HitRadiusPx})。", nameof(layout));
        if (region.W <= 0 || region.H <= 0)
            throw new ArgumentException($"activeRegionPx の幅/高さは正が必要です (w={region.W}, h={region.H})。", nameof(region));
        if (gridOutlierRejectPx < 0)
            throw new ArgumentOutOfRangeException(nameof(gridOutlierRejectPx), gridOutlierRejectPx, "gridOutlierRejectPx は 0 以上が必要です。");
        if (!float.IsFinite(targetSizePct) || targetSizePct <= 0f)
            throw new ArgumentOutOfRangeException(nameof(targetSizePct), targetSizePct, "targetSizePct は正の有限値が必要です。");

        HitRadiusPx = (float)(layout.HitRadiusPx * (double)targetSizePct);

        var (centersX, cellW) = ComputeAxisCenters(region.X, region.W, layout.Cols, layout.MarginPct, layout.GapPct);
        var (centersY, cellH) = ComputeAxisCenters(region.Y, region.H, layout.Rows, layout.MarginPct, layout.GapPct);
        if (cellW <= 0 || cellH <= 0)
            throw new ArgumentException(
                $"marginPct/gapPct が大きすぎ、セル寸法が正になりません (cellW={cellW:F1}, cellH={cellH:F1})。", nameof(layout));

        var centers = new ProjPx[layout.Rows * layout.Cols];
        for (var row = 0; row < layout.Rows; row++)
        {
            for (var col = 0; col < layout.Cols; col++)
            {
                centers[row * layout.Cols + col] = new ProjPx(centersX[col], centersY[row]);
            }
        }

        _centers = centers;
        _left = region.X - gridOutlierRejectPx;
        _right = region.X + region.W + gridOutlierRejectPx;
        _top = region.Y - gridOutlierRejectPx;
        _bottom = region.Y + region.H + gridOutlierRejectPx;
    }

    /// <summary>
    /// 投影ピクセル座標をセル番号へ解決する。
    /// </summary>
    /// <returns>
    /// 命中セル番号 (0..CellCount-1) / ガターは <see cref="GutterCell"/> (-1) /
    /// 有効表示帯から gridOutlierRejectPx を超えて外れた点は null (イベント破棄)。
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">座標が有限値でない (NaN/Infinity)。</exception>
    public int? Resolve(ProjPx px)
    {
        if (!float.IsFinite(px.U) || !float.IsFinite(px.V))
            throw new ArgumentOutOfRangeException(nameof(px), px, "投影ピクセル座標が有限値ではありません。");

        if (px.U < _left || px.U > _right || px.V < _top || px.V > _bottom)
            return null;

        // 最近傍的中心を線形探索 (最大 25 セル。docs/04 §4.6「最近傍的中心から hitRadiusPx 円内」)
        var bestCell = GutterCell;
        var bestDistSq = float.MaxValue;
        for (var i = 0; i < _centers.Length; i++)
        {
            var dx = px.U - _centers[i].U;
            var dy = px.V - _centers[i].V;
            var distSq = dx * dx + dy * dy;
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestCell = i;
            }
        }

        // 「hitRadiusPx × targetSizePct 以内」= 境界含む
        return bestDistSq <= HitRadiusPx * HitRadiusPx ? bestCell : GutterCell;
    }

    /// <summary>1 軸ぶんのセル中心列とセル寸法を算出する (double で計算し丸め誤差を抑える)。</summary>
    private static (float[] Centers, double CellSize) ComputeAxisCenters(
        int origin, int length, int count, double marginPct, double gapPct)
    {
        var margin = length * marginPct;
        var gap = length * gapPct;
        var cellSize = (length - 2.0 * margin - (count - 1) * gap) / count;

        var centers = new float[count];
        for (var i = 0; i < count; i++)
        {
            centers[i] = (float)(origin + margin + cellSize / 2.0 + i * (cellSize + gap));
        }
        return (centers, cellSize);
    }
}
