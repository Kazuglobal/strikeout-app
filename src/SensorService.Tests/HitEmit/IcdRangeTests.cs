using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.HitEmit;
using Xunit;

namespace StrikeOut.SensorService.Tests.HitEmit;

/// <summary>
/// ICD (docs/10 §10.1) の値域保証に関する回帰テスト。
/// 敵対的レビュー (docs/98_implementation_review.md) で「u/v が範囲外で送出され得る」と
/// 確認された欠陥の再発防止。
/// </summary>
public sealed class IcdRangeTests
{
    private const int ProjectorW = 1920;
    private const int ProjectorH = 1200;

    private static TargetsConfig Targets() => new(new Dictionary<string, LayoutConfig>
    {
        ["3x3"] = new LayoutConfig(3, 3, 0.08, 0.04, "circle", 130),
    });

    // gridOutlierRejectPx=40 なので activeRegion の 40px 外まで受理される。
    private static HitConfig Hit() => new(CellDebounceMs: 150, ConfidenceMin: 0.0, GridOutlierRejectPx: 40);

    private static ActiveRegionConfig Region() => new(X: 0, Y: 60, W: 1920, H: 1080);

    private static HitEmitter NewEmitter() => new(Targets(), Hit(), Region());

    private static Cluster BallCluster() => new(RMm: 3000f, ThetaRad: 0f, Size: 3, SpreadMm: 5f, MeanDrMm: 70f, MeanQ: 0f);

    [Theory]
    // activeRegion の左上外側 (u,v とも負になり得る座標)
    [InlineData(-35f, 25f)]
    // activeRegion の右下外側 (u,v とも上限を超え得る座標)
    [InlineData(1955f, 1175f)]
    // 受理境界ちょうど
    [InlineData(-40f, 20f)]
    public void Process_WhenPxIsOutsideActiveRegionButAccepted_ClampsUvIntoIcdRange(float u, float v)
    {
        var emitter = NewEmitter();

        var hit = emitter.Process(BallCluster(), new WallPointMm(0f, 0f), new ProjPx(u, v), tCaptureMs: 1000);

        // 受理された場合は必ず ICD 値域に収まっていること (破棄されたなら検証対象外)。
        if (hit is null) return;
        Assert.InRange(hit.U, 0, ProjectorW - 1);
        Assert.InRange(hit.V, 0, ProjectorH - 1);
    }

    [Fact]
    public void Process_WhenPxIsInsideRegion_LeavesUvUnchanged()
    {
        var emitter = NewEmitter();

        // 3x3 中央セルの中心 (960, 600) は素通りするべき (クランプで歪めない)。
        var hit = emitter.Process(BallCluster(), new WallPointMm(0f, 0f), new ProjPx(960f, 600f), tCaptureMs: 1000);

        Assert.NotNull(hit);
        Assert.Equal(960, hit!.U);
        Assert.Equal(600, hit.V);
    }

    [Fact]
    public void SetActiveRegion_RebuildsCellBoundaries()
    {
        var emitter = NewEmitter();

        // 既定領域では (960,600) は中央セル (cell=4)。
        var before = emitter.Process(BallCluster(), new WallPointMm(0f, 0f), new ProjPx(960f, 600f), 1000);
        Assert.NotNull(before);
        Assert.Equal(4, before!.Cell);

        // 領域を左半分へ縮めると、同じ px は中央セルではなくなる (境界が作り直された証拠)。
        emitter.SetActiveRegion(new ActiveRegionConfig(X: 0, Y: 60, W: 960, H: 1080));
        var after = emitter.Process(BallCluster(), new WallPointMm(0f, 0f), new ProjPx(960f, 600f), 5000);

        Assert.True(after is null || after.Cell != 4,
            "activeRegion 変更後も cell=4 のままなら、セル境界が再構築されていない");
    }

    [Fact]
    public void SetActiveRegion_WhenNull_Throws()
    {
        var emitter = NewEmitter();
        Assert.Throws<ArgumentNullException>(() => emitter.SetActiveRegion(null!));
    }
}
