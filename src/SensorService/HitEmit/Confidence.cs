using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.HitEmit;

/// <summary>
/// 命中確度 (confidence, 0–1) の決定的合成関数。
/// <para>
/// docs/03 §3.3.6 の指針「点数正規化・幅の的球らしさ |width−50mm|・dr強度 … の合成」の実装。
/// 受理閾値は docs/10 §10.4 の confidence_min = 0.30 (閾値比較は <see cref="HitEmitter"/> 側で行う)。
/// </para>
/// <para>
/// 【単位に注意】<see cref="Cluster.SpreadMm"/> は「重心からの最大距離」= <b>半径量</b>である
/// (Clusterer 定義)。docs/03 の width (差し渡し) の約 1/2 になるため、理想値・許容幅も半径基準で持つ。
/// φ50mm 球の点群は重心から最大 ~25mm、典型 5–15mm に散る。
/// </para>
/// <para>
/// confidence = SizeWeight·sizeScore + SpreadWeight·spreadScore + DrWeight·drScore
/// <list type="bullet">
///   <item>sizeScore   = min(Size / SizeSaturation, 1) — 点数が多いほど高確度 (近域の的球 ≈ 2–6 点)。</item>
///   <item>spreadScore = 1 − min(|SpreadMm − IdealSpreadRadiusMm| / SpreadToleranceMm, 1)。
///         ただし Size=1 のクラスタは Spread が定義上 0 (無情報) のため中立値 0.5 とする。</item>
///   <item>drScore     = min(MeanDrMm / DrSaturationMm, 1) — 背景より明確に手前 (dr 大) ほど高確度 (docs/10 §10.7)。</item>
/// </list>
/// MeanQ (ME 反射強度) は ME 未使用時に 0 のため既定合成には含めない (色別 q ゲートは P3 実測後に別途導入)。
/// </para>
/// </summary>
public static class Confidence
{
    /// <summary>点数スコアが飽和するクラスタ点数。</summary>
    public const float SizeSaturation = 4f;

    /// <summary>的球 (φ5cm PVC) の理想クラスタ広がり [mm] — 重心からの最大距離 (半径量)。</summary>
    public const float IdealSpreadRadiusMm = 15f;

    /// <summary>広がりズレがこの値 [mm] に達すると spreadScore = 0 (腕の半径量 ~75mm で 0 になる)。</summary>
    public const float SpreadToleranceMm = 60f;

    /// <summary>Size=1 (単点) の中立 spreadScore (単点の Spread は定義上 0 で無情報のため)。</summary>
    public const float SinglePointSpreadScore = 0.5f;

    /// <summary>背景差分量スコアが飽和する平均差分 [mm]。</summary>
    public const float DrSaturationMm = 300f;

    /// <summary>点数スコアの重み。</summary>
    public const float SizeWeight = 0.4f;

    /// <summary>幅スコアの重み。</summary>
    public const float SpreadWeight = 0.3f;

    /// <summary>背景差分スコアの重み。</summary>
    public const float DrWeight = 0.3f;

    /// <summary>
    /// クラスタから命中確度 0–1 を決定的に算出する。
    /// </summary>
    /// <param name="cluster">対象クラスタ。Size は 1 以上、SpreadMm/MeanDrMm は有限値であること。</param>
    /// <returns>命中確度 [0, 1]。</returns>
    /// <exception cref="ArgumentNullException">cluster が null。</exception>
    /// <exception cref="ArgumentOutOfRangeException">Size が 1 未満、または SpreadMm/MeanDrMm が非有限値。</exception>
    public static float Compute(Cluster cluster)
    {
        ArgumentNullException.ThrowIfNull(cluster);
        if (cluster.Size < 1)
            throw new ArgumentOutOfRangeException(nameof(cluster), cluster.Size, "クラスタ点数 Size は 1 以上が必要です。");
        if (!float.IsFinite(cluster.SpreadMm) || !float.IsFinite(cluster.MeanDrMm))
            throw new ArgumentOutOfRangeException(nameof(cluster), "SpreadMm/MeanDrMm は有限値が必要です。");

        // 物理的に負はあり得ないが、計測ノイズ由来の微小負値は 0 として扱う (安全側)
        var spreadMm = MathF.Max(cluster.SpreadMm, 0f);
        var meanDrMm = MathF.Max(cluster.MeanDrMm, 0f);

        var sizeScore = MathF.Min(cluster.Size / SizeSaturation, 1f);
        var spreadScore = cluster.Size == 1
            ? SinglePointSpreadScore
            : 1f - MathF.Min(MathF.Abs(spreadMm - IdealSpreadRadiusMm) / SpreadToleranceMm, 1f);
        var drScore = MathF.Min(meanDrMm / DrSaturationMm, 1f);

        var confidence = SizeWeight * sizeScore + SpreadWeight * spreadScore + DrWeight * drScore;
        return Math.Clamp(confidence, 0f, 1f);
    }
}
