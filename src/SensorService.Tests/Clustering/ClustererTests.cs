using StrikeOut.SensorService.Clustering;
using StrikeOut.SensorService.Contracts;
using Xunit;

namespace StrikeOut.SensorService.Tests.Clustering;

/// <summary>
/// Clusterer の仕様テスト (docs/03 §3.3.4–3.3.6, docs/10 §10.4)。
/// パラメータ実値は config/sensor.json と同値
/// (epsMm=60, minPoints near=2/far=1/farRangeM=4.0, maxSpreadMm=200, maxClusterSize=12)。
/// </summary>
public class ClustererTests
{
    /// <summary>UST-10LX の角度分解能 0.25° [rad]。近接ステップ点の生成に使用。</summary>
    private const double StepRad = 0.25 * Math.PI / 180.0;

    /// <summary>sensor.json 実値を既定とする注入用コンフィグを生成する。</summary>
    private static SensorTuningConfig MakeConfig(
        int epsMm = 60,
        int near = 2,
        int far = 1,
        double farRangeM = 4.0,
        int maxSpreadMm = 200,
        int maxClusterSize = 12)
        => new(
            new LightCurtainConfig(50, new[] { 50, 80 }),
            new BackgroundConfig(200, 0.002, 300),
            new ClusteringConfig(epsMm, new MinPointsConfig(near, far, farRangeM), maxSpreadMm),
            new BallConfig(50, maxClusterSize),
            new HitConfig(150, 0.30, 40));

    private static ForegroundPoint Pt(
        float rMm, double thetaRad, float drMm = 500f, float q = 3000f, int step = 0)
        => new(step, rMm, (float)thetaRad, drMm, q);

    private static ForegroundPoints Frame(params ForegroundPoint[] points)
        => new(TMs: 1000L, Points: points);

    // ---- 基本ケース ----

    [Fact]
    public void SingleBall_ThreeAdjacentNearPoints_FormsOneCluster()
    {
        // r=2000mm・隣接3ステップ (弧長 ≈ 8.7mm 間隔 << eps 60mm) = 単一ボール相当
        var sut = new Clusterer(MakeConfig());
        var input = Frame(
            Pt(2000f, -StepRad, drMm: 400f, q: 2000f, step: 539),
            Pt(2000f, 0.0, drMm: 500f, q: 3000f, step: 540),
            Pt(2000f, +StepRad, drMm: 600f, q: 4000f, step: 541));

        var result = sut.Cluster(input);

        var c = Assert.Single(result);
        Assert.Equal(3, c.Size);
        // 重心は 3点の直交平均 → 極座標に戻すと r ≈ 2000 (弦の内側で僅かに小)・θ ≈ 0
        Assert.Equal(2000.0, c.RMm, 1.0);
        Assert.Equal(0.0, c.ThetaRad, 1e-3);
        Assert.InRange(c.SpreadMm, 0f, 15f);
        Assert.Equal(500.0, c.MeanDrMm, 1e-2);
        Assert.Equal(3000.0, c.MeanQ, 1e-2);
    }

    [Fact]
    public void TwoGroupsSeparatedBeyondEps_FormTwoClusters()
    {
        // 群A: θ≈0、群B: θ=0.1rad (r=2000mm で弧長 ≈ 200mm > eps 60mm) → 連結しない
        var sut = new Clusterer(MakeConfig());
        var input = Frame(
            Pt(2000f, -StepRad),
            Pt(2000f, 0.0),
            Pt(2000f, +StepRad),
            Pt(2000f, 0.1),
            Pt(2000f, 0.1 + StepRad));

        var result = sut.Cluster(input);

        Assert.Equal(2, result.Count);
        var ordered = result.OrderBy(c => c.ThetaRad).ToArray();
        Assert.Equal(3, ordered[0].Size);
        Assert.Equal(0.0, ordered[0].ThetaRad, 1e-3);
        Assert.Equal(2, ordered[1].Size);
        Assert.Equal(0.1 + StepRad / 2.0, ordered[1].ThetaRad, 1e-3);
    }

    // ---- 距離依存 minPoints (docs/10 §10.4: near=2 / far=1 / 境界 4000mm) ----

    [Fact]
    public void SingleFarPoint_BeyondFarRange_IsAcceptedAsCluster()
    {
        // 重心 r=4500mm > farRangeM 4.0m → minPoints=far=1 → 単点でも採用
        var sut = new Clusterer(MakeConfig());

        var result = sut.Cluster(Frame(Pt(4500f, 0.2, drMm: 800f, q: 1500f)));

        var c = Assert.Single(result);
        Assert.Equal(1, c.Size);
        Assert.Equal(4500.0, c.RMm, 0.5);
        Assert.Equal(0.2, c.ThetaRad, 1e-4);
        Assert.Equal(0f, c.SpreadMm);
        Assert.Equal(800.0, c.MeanDrMm, 1e-2);
        Assert.Equal(1500.0, c.MeanQ, 1e-2);
    }

    [Fact]
    public void SingleNearPoint_WithinFarRange_IsRejected()
    {
        // 重心 r=2000mm ≤ farRangeM 4.0m → minPoints=near=2 → 単点スパイクは棄却
        var sut = new Clusterer(MakeConfig());

        var result = sut.Cluster(Frame(Pt(2000f, 0.0)));

        Assert.Empty(result);
    }

    // ---- 大きすぎる物体の棄却 ----

    [Fact]
    public void ClusterWithSpreadOverMaxSpread_IsRejected()
    {
        // θ=0 で r=3000..3500mm を 50mm 刻みで連結 (各隣接 50mm ≤ eps 60mm) の 11点。
        // 重心 r=3250mm・重心からの最大距離 250mm > maxSpreadMm 200 → 人体・腕相当として棄却。
        // Size=11 ≤ maxClusterSize 12 なので棄却理由はスプレッド超過のみ。
        var sut = new Clusterer(MakeConfig());
        var points = Enumerable.Range(0, 11)
            .Select(i => Pt(3000f + 50f * i, 0.0, step: i))
            .ToArray();

        var result = sut.Cluster(Frame(points));

        Assert.Empty(result);
    }

    [Fact]
    public void ClusterWithSizeOverMaxClusterSize_IsRejected()
    {
        // θ=0 で r=3000..3120mm を 10mm 刻みの 13点。スプレッド 60mm ≤ 200 だが
        // Size=13 > maxClusterSize 12 → 棄却 (棄却理由は点数超過のみ)。
        var sut = new Clusterer(MakeConfig());
        var points = Enumerable.Range(0, 13)
            .Select(i => Pt(3000f + 10f * i, 0.0, step: i))
            .ToArray();

        var result = sut.Cluster(Frame(points));

        Assert.Empty(result);
    }

    // ---- 空入力・引数検証 ----

    [Fact]
    public void EmptyInput_ReturnsEmptyList()
    {
        var sut = new Clusterer(MakeConfig());

        var result = sut.Cluster(Frame());

        Assert.NotNull(result);
        Assert.Empty(result);
    }

    [Fact]
    public void NullForegroundPoints_ThrowsArgumentNullException()
    {
        var sut = new Clusterer(MakeConfig());

        Assert.Throws<ArgumentNullException>(() => sut.Cluster(null!));
    }

    [Fact]
    public void NullConfig_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new Clusterer(null!));
    }

    [Theory]
    [InlineData(0, 2, 1, 4.0, 200, 12)]   // epsMm ≤ 0
    [InlineData(60, 0, 1, 4.0, 200, 12)]  // near < 1
    [InlineData(60, 2, 0, 4.0, 200, 12)]  // far < 1
    [InlineData(60, 2, 1, 0.0, 200, 12)]  // farRangeM ≤ 0
    [InlineData(60, 2, 1, 4.0, 0, 12)]    // maxSpreadMm ≤ 0
    [InlineData(60, 2, 1, 4.0, 200, 0)]   // maxClusterSize < 1
    public void InvalidConfigValues_ThrowArgumentOutOfRangeException(
        int epsMm, int near, int far, double farRangeM, int maxSpreadMm, int maxClusterSize)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new Clusterer(MakeConfig(epsMm, near, far, farRangeM, maxSpreadMm, maxClusterSize)));
    }

    // ---- パラメータ注入 (ハードコード禁止) の確認 ----

    [Fact]
    public void EpsIsTakenFromConfig_NotHardcoded()
    {
        // 同一入力 (隣接弧長 ≈ 8.7mm) が eps=10mm では 1 クラスタ、eps=5mm では
        // 3 つの近距離単点に分裂して全棄却となる → eps が注入値で効いている証拠
        var input = Frame(
            Pt(2000f, -StepRad, step: 539),
            Pt(2000f, 0.0, step: 540),
            Pt(2000f, +StepRad, step: 541));

        var wide = new Clusterer(MakeConfig(epsMm: 10)).Cluster(input);
        var narrow = new Clusterer(MakeConfig(epsMm: 5)).Cluster(input);

        Assert.Single(wide);
        Assert.Empty(narrow);
    }

    [Fact]
    public void FarRangeBoundary_CentroidExactlyAtBoundary_UsesNearMinPoints()
    {
        // 仕様: 重心距離が farRangeM 以下なら near 値。r=4000mm ちょうど → near=2 → 単点棄却
        var sut = new Clusterer(MakeConfig());

        var result = sut.Cluster(Frame(Pt(4000f, 0.0)));

        Assert.Empty(result);
    }
}
