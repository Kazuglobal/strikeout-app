using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.Transform;
using Xunit;

namespace StrikeOut.SensorService.Tests.Transform;

/// <summary>
/// CoordinateMapper (極座標 → 壁面mm → 投影px) のテスト。
/// 座標系規約: theta=0 がセンサー正面 (bottom 取付では壁面上方向)、theta 正 = 正面に向かって右。
/// 壁面フレームは「センサー正面線と壁下辺の交点」原点、x+ 右 / y+ 上、単位 mm。
/// </summary>
public class CoordinateMapperTests
{
    private const double TolMm = 0.01;

    private static double[][] IdentityH()
        => new[] { new[] { 1.0, 0, 0 }, new[] { 0.0, 1, 0 }, new[] { 0.0, 0, 1 } };

    private static CalibrationConfig MakeConfig(
        double[][]? homography = null,
        string mountEdge = "bottom-center",
        double heightM = 0.0,
        double yawDeg = 0.0)
        => new(
            Version: 1,
            CreatedAt: "2026-01-01T00:00:00+09:00",
            Homography: homography ?? IdentityH(),
            SensorPose: new SensorPoseConfig(mountEdge, heightM, yawDeg),
            ReferencePoints: Array.Empty<ReferencePointConfig>(),
            ResidualRmsPx: 0.0,
            Projector: new ProjectorConfig(1920, 1200, new ActiveRegionConfig(0, 60, 1920, 1080), "epson-builtin"));

    private static Cluster ClusterAt(float rMm, float thetaRad)
        => new(rMm, thetaRad, Size: 3, SpreadMm: 40f, MeanDrMm: 1000f, MeanQ: 2500f);

    // ---- 極座標 → 壁面 mm ----

    [Fact]
    public void ToWall_ThetaZero_MapsStraightAhead()
    {
        // theta=0 は正面 = 壁面上方向 (+y)
        var mapper = new CoordinateMapper(MakeConfig());

        var w = mapper.ToWall(ClusterAt(1000f, 0f));

        Assert.Equal(0.0, w.XMm, TolMm);
        Assert.Equal(1000.0, w.YMm, TolMm);
    }

    [Fact]
    public void ToWall_KnownAngle_MapsToExpectedPoint()
    {
        // theta=+30°, r=2000 → x = 2000·sin30° = 1000 (右), y = 2000·cos30° = 1732.05
        var mapper = new CoordinateMapper(MakeConfig());

        var w = mapper.ToWall(ClusterAt(2000f, (float)(Math.PI / 6.0)));

        Assert.Equal(1000.0, w.XMm, 0.1);
        Assert.Equal(1732.0508075688772, w.YMm, 0.1);
    }

    [Fact]
    public void ToWall_NegativeTheta_MapsLeft()
    {
        // theta=-90° は真横左
        var mapper = new CoordinateMapper(MakeConfig());

        var w = mapper.ToWall(ClusterAt(1500f, (float)(-Math.PI / 2.0)));

        Assert.Equal(-1500.0, w.XMm, 0.1);
        Assert.Equal(0.0, w.YMm, 0.1);
    }

    [Fact]
    public void ToWall_HeightOffset_AddsToY()
    {
        // heightM=0.10 → センサー光学中心が壁面原点より 100mm 上 → y へ加算
        var mapper = new CoordinateMapper(MakeConfig(heightM: 0.10));

        var w = mapper.ToWall(ClusterAt(1000f, 0f));

        Assert.Equal(0.0, w.XMm, TolMm);
        Assert.Equal(1100.0, w.YMm, TolMm);
    }

    [Fact]
    public void ToWall_Yaw90Ccw_RotatesFrontToLeft()
    {
        // 壁正面視で反時計回り +90° → 正面 (+y) が左 (-x) を向く
        var mapper = new CoordinateMapper(MakeConfig(yawDeg: 90.0));

        var w = mapper.ToWall(ClusterAt(1000f, 0f));

        Assert.Equal(-1000.0, w.XMm, 0.1);
        Assert.Equal(0.0, w.YMm, 0.1);
    }

    [Fact]
    public void ToWall_SmallYaw_RotatesSlightly()
    {
        // yaw=+10°: x = -1000·sin10° = -173.648, y = 1000·cos10° = 984.808 (机上検証値)
        var mapper = new CoordinateMapper(MakeConfig(yawDeg: 10.0));

        var w = mapper.ToWall(ClusterAt(1000f, 0f));

        Assert.Equal(-173.64817766693034, w.XMm, 0.1);
        Assert.Equal(984.807753012208, w.YMm, 0.1);
    }

    // ---- 壁面 mm → 投影 px ----

    [Fact]
    public void ToProjectorPx_ConvertsMmToMetersBeforeApplyingHomography()
    {
        // 【単位契約】homography は「壁面メートル→px」。500mm は 0.5m として射影されること
        // (mm をそのまま渡すと 500 になり単位混同を検出できる)
        var mapper = new CoordinateMapper(MakeConfig());

        var px = mapper.ToProjectorPx(new WallPointMm(500f, 0f));

        Assert.Equal(0.5, px.U, 1e-6);
        Assert.Equal(0.0, px.V, 1e-6);
    }

    [Fact]
    public void ToProjectorPx_AppliesScaleAndOffset()
    {
        // H = [320 px/m, 0, 100; 0, -320, 1180; 0 0 1] (y上向き壁面 → v下向きpx)
        // wall(1000mm, 2000mm) = (1m, 2m) → u = 320+100 = 420, v = 1180-640 = 540
        var h = new[]
        {
            new[] { 320.0, 0, 100 },
            new[] { 0.0, -320, 1180 },
            new[] { 0.0, 0, 1 },
        };
        var mapper = new CoordinateMapper(MakeConfig(homography: h));

        var px = mapper.ToProjectorPx(new WallPointMm(1000f, 2000f));

        Assert.Equal(420.0, px.U, 1e-3);
        Assert.Equal(540.0, px.V, 1e-3);
    }

    [Fact]
    public void ToProjectorPx_NonFiniteWallPoint_Throws()
    {
        var mapper = new CoordinateMapper(MakeConfig());

        Assert.Throws<ArgumentException>(
            () => mapper.ToProjectorPx(new WallPointMm(float.NaN, 0f)));
    }

    // ---- LoadCalibration (差し替え) ----

    [Fact]
    public void LoadCalibration_ReplacesStateForSubsequentCalls()
    {
        var mapper = new CoordinateMapper(MakeConfig());
        var before = mapper.ToProjectorPx(new WallPointMm(500f, 0f));
        Assert.Equal(0.5, before.U, 1e-6);

        // 平行移動 H へ差し替え → 同じ入力の写像が変わる
        var translated = new[]
        {
            new[] { 1.0, 0, 10 },
            new[] { 0.0, 1, 5 },
            new[] { 0.0, 0, 1 },
        };
        mapper.LoadCalibration(MakeConfig(homography: translated));

        var after = mapper.ToProjectorPx(new WallPointMm(500f, 0f));
        Assert.Equal(10.5, after.U, 1e-6);
        Assert.Equal(5.0, after.V, 1e-6);
    }

    [Fact]
    public void LoadCalibration_ReplacesPoseToo()
    {
        var mapper = new CoordinateMapper(MakeConfig(heightM: 0.0));
        Assert.Equal(1000.0, mapper.ToWall(ClusterAt(1000f, 0f)).YMm, TolMm);

        mapper.LoadCalibration(MakeConfig(heightM: 0.25));

        Assert.Equal(1250.0, mapper.ToWall(ClusterAt(1000f, 0f)).YMm, TolMm);
    }

    // ---- エラー処理 ----

    [Fact]
    public void Methods_BeforeLoadCalibration_Throw()
    {
        var mapper = new CoordinateMapper();

        Assert.Throws<InvalidOperationException>(() => mapper.ToWall(ClusterAt(1000f, 0f)));
        Assert.Throws<InvalidOperationException>(() => mapper.ToProjectorPx(new WallPointMm(0f, 0f)));
    }

    [Fact]
    public void LoadCalibration_NullConfig_Throws()
    {
        var mapper = new CoordinateMapper();

        Assert.Throws<ArgumentNullException>(() => mapper.LoadCalibration(null!));
    }

    [Fact]
    public void LoadCalibration_UnsupportedMountEdge_Throws()
    {
        // 現行設計は下辺取付 (bottom-*) のみ対応 (docs/03 §3.7.1 第一推奨)
        var mapper = new CoordinateMapper();

        Assert.Throws<NotSupportedException>(
            () => mapper.LoadCalibration(MakeConfig(mountEdge: "top-center")));
    }

    [Fact]
    public void LoadCalibration_InvalidHomographyShape_Throws()
    {
        var invalid = new[] { new[] { 1.0, 0 }, new[] { 0.0, 1 } };
        var mapper = new CoordinateMapper();

        Assert.Throws<ArgumentException>(
            () => mapper.LoadCalibration(MakeConfig(homography: invalid)));
    }

    [Fact]
    public void LoadCalibration_FailedLoad_DoesNotClobberPreviousState()
    {
        // 差し替えは検証完了後の参照スワップのみ → 失敗時は旧状態を維持する
        var mapper = new CoordinateMapper(MakeConfig());

        Assert.Throws<NotSupportedException>(
            () => mapper.LoadCalibration(MakeConfig(mountEdge: "left-center")));

        var px = mapper.ToProjectorPx(new WallPointMm(500f, 0f));
        Assert.Equal(0.5, px.U, 1e-6);
    }

    [Fact]
    public void ToWall_NullCluster_Throws()
    {
        var mapper = new CoordinateMapper(MakeConfig());

        Assert.Throws<ArgumentNullException>(() => mapper.ToWall(null!));
    }

    [Fact]
    public void ToWall_NegativeRange_Throws()
    {
        var mapper = new CoordinateMapper(MakeConfig());

        Assert.Throws<ArgumentOutOfRangeException>(() => mapper.ToWall(ClusterAt(-5f, 0f)));
    }

    [Fact]
    public void ToWall_NonFiniteTheta_Throws()
    {
        var mapper = new CoordinateMapper(MakeConfig());

        Assert.Throws<ArgumentOutOfRangeException>(() => mapper.ToWall(ClusterAt(1000f, float.NaN)));
    }
}
