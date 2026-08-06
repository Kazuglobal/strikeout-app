using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.HitEmit;

namespace StrikeOut.SensorService.Tests.HitEmit;

/// <summary>
/// HitEmit モジュールのテスト共通データ。
/// 値は実 config と一致させる:
/// config/targets.json (3x3 hitRadiusPx=130, 5x5 hitRadiusPx=78) /
/// config/calibration.json projector.activeRegionPx (0, 60, 1920, 1080) /
/// docs/10 §10.4 (cellDebounceMs=150, confidenceMin=0.30) / docs/04 (gridOutlierRejectPx=40)。
/// </summary>
internal static class HitEmitTestData
{
    public static readonly ActiveRegionConfig ActiveRegion = new(X: 0, Y: 60, W: 1920, H: 1080);

    public static readonly LayoutConfig Layout3x3 =
        new(Cols: 3, Rows: 3, MarginPct: 0.08, GapPct: 0.04, Shape: "circle", HitRadiusPx: 130);

    public static readonly LayoutConfig Layout5x5 =
        new(Cols: 5, Rows: 5, MarginPct: 0.05, GapPct: 0.02, Shape: "circle", HitRadiusPx: 78);

    public static readonly HitConfig Hit =
        new(CellDebounceMs: 150, ConfidenceMin: 0.30, GridOutlierRejectPx: 40);

    public static TargetsConfig Targets() => new(
        new Dictionary<string, LayoutConfig>
        {
            ["3x3"] = Layout3x3,
            ["5x5"] = Layout5x5,
        });

    public static CellResolver Resolver3x3(float targetSizePct = 1f) =>
        new(Layout3x3, ActiveRegion, Hit.GridOutlierRejectPx, targetSizePct);

    public static CellResolver Resolver5x5(float targetSizePct = 1f) =>
        new(Layout5x5, ActiveRegion, Hit.GridOutlierRejectPx, targetSizePct);

    public static HitEmitter Emitter(string layoutId = "3x3", float targetSizePct = 1f) =>
        new(Targets(), Hit, ActiveRegion, layoutId, targetSizePct);

    /// <summary>確度が高い的球らしいクラスタ (Confidence = 1.0)。</summary>
    public static Cluster GoodCluster(int size = 4) =>
        new(RMm: 4000f, ThetaRad: 0.1f, Size: size, SpreadMm: 50f, MeanDrMm: 400f, MeanQ: 0f);

    /// <summary>確度が confidenceMin (0.30) を下回るクラスタ (Confidence = 0.25)。</summary>
    public static Cluster WeakCluster() =>
        new(RMm: 4000f, ThetaRad: 0.1f, Size: 1, SpreadMm: 0f, MeanDrMm: 0f, MeanQ: 0f);

    public static readonly WallPointMm Wall = new(XMm: 2700f, YMm: 1500f);
}
