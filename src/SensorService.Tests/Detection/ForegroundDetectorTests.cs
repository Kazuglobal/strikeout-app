using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.Detection;
using Xunit;

namespace StrikeOut.SensorService.Tests.Detection;

/// <summary>
/// ForegroundDetector (docs/03 §3.3.3 前景抽出) の単体テスト。
/// 合成フレームで「背景学習 → 静止壁は前景ゼロ → ボール抽出 → 無効値除外 → Relearn」を検証する。
/// </summary>
public class ForegroundDetectorTests
{
    private const int Steps = 9;
    private const int DefaultStartStep = 540; // 正面 (θ=0) 始まりで角度検証を単純化

    /// <summary>テスト用 SensorTuningConfig (config/sensor.json の形。学習フレーム数のみ短縮)。</summary>
    private static SensorTuningConfig CreateConfig(
        int learnFrames = 3, double updateRate = 0.0, int offsetFromWallMm = 50)
        => new(
            new LightCurtainConfig(offsetFromWallMm, new[] { 50, 80 }),
            new BackgroundConfig(learnFrames, updateRate, RelearnOnIdleSec: 300),
            new ClusteringConfig(60, new MinPointsConfig(2, 1, 4.0), 200),
            new BallConfig(50, 12),
            new HitConfig(150, 0.30, 40));

    private static ScanFrame Frame(
        long tMs, ushort[] distanceMm, ushort[]? intensityQ = null, int startStep = DefaultStartStep)
        => new(tMs, startStep, startStep + distanceMm.Length - 1, distanceMm, intensityQ);

    private static ushort[] Wall(ushort valueMm, int steps = Steps)
    {
        var d = new ushort[steps];
        Array.Fill(d, valueMm);
        return d;
    }

    /// <summary>learnFrames 分の静止壁フレームを食わせて学習を完了させる。</summary>
    private static ForegroundDetector CreateLearnedDetector(
        SensorTuningConfig config, ushort wallMm = 3000, int steps = Steps)
    {
        var detector = new ForegroundDetector(config);
        int learnFrames = config.Background.LearnFrames;
        for (int i = 0; i < learnFrames; i++)
        {
            detector.Extract(Frame(i, Wall(wallMm, steps)));
        }
        Assert.True(detector.IsLearned);
        return detector;
    }

    // ---- コンストラクタ検証 ----

    [Fact]
    public void Ctor_NullConfig_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new ForegroundDetector(null!));
    }

    [Theory]
    [InlineData(0, 0.0, 50)]    // learnFrames 不正
    [InlineData(3, 1.0, 50)]    // updateRate 上限超え
    [InlineData(3, -0.1, 50)]   // updateRate 負
    [InlineData(3, 0.0, 0)]     // offsetFromWallMm 不正
    public void Ctor_InvalidConfigValues_Throw(int learnFrames, double updateRate, int offsetMm)
    {
        Assert.Throws<ArgumentException>(
            () => new ForegroundDetector(CreateConfig(learnFrames, updateRate, offsetMm)));
    }

    // ---- 背景学習フェーズ ----

    [Fact]
    public void Extract_DuringLearning_ReturnsEmptyAndCompletesAtLearnFrames()
    {
        var detector = new ForegroundDetector(CreateConfig(learnFrames: 3));

        for (int i = 0; i < 3; i++)
        {
            Assert.False(detector.IsLearned);
            ForegroundPoints result = detector.Extract(Frame(i, Wall(3000)));
            Assert.Empty(result.Points);
            Assert.Equal((long)i, result.TMs);
        }

        Assert.True(detector.IsLearned);
    }

    // ---- 静止壁 = 前景ゼロ ----

    [Fact]
    public void Extract_StaticWall_YieldsNoForeground()
    {
        var detector = CreateLearnedDetector(CreateConfig());

        ForegroundPoints result = detector.Extract(Frame(100, Wall(3000)));

        Assert.Empty(result.Points);
        Assert.Equal(100L, result.TMs);
    }

    // ---- ボール相当の手前点群の抽出 ----

    [Fact]
    public void Extract_BallInFrontOfWall_YieldsForegroundPoints()
    {
        var detector = CreateLearnedDetector(CreateConfig(), wallMm: 3000);

        // ステップ index 3..5 にボール (壁より 500mm 手前)。
        ushort[] d = Wall(3000);
        d[3] = 2500;
        d[4] = 2500;
        d[5] = 2500;

        ForegroundPoints result = detector.Extract(Frame(200, d));

        Assert.Equal(3, result.Points.Count);
        Assert.Equal(200L, result.TMs);
        for (int i = 0; i < 3; i++)
        {
            ForegroundPoint p = result.Points[i];
            Assert.Equal(DefaultStartStep + 3 + i, p.Step);
            Assert.Equal(2500f, p.RMm);
            Assert.Equal(500f, p.DrMm);      // DrMm = 背景との差
            Assert.Equal(0f, p.Q);           // 強度なし → 0
        }
    }

    [Fact]
    public void Extract_ThetaFollowsUst10LxStepConvention()
    {
        // docs/03 §3.3.1 の例: step 180 → θ = -π/2。正面 step 540 → θ = 0。
        var config = CreateConfig();
        var detector = new ForegroundDetector(config);
        for (int i = 0; i < config.Background.LearnFrames; i++)
        {
            detector.Extract(Frame(i, Wall(3000, steps: 361), startStep: 180)); // step 180..540
        }

        ushort[] d = Wall(3000, steps: 361);
        d[0] = 2000;   // step 180
        d[360] = 2000; // step 540
        ForegroundPoints result = detector.Extract(Frame(10, d, startStep: 180));

        Assert.Equal(2, result.Points.Count);
        Assert.Equal(-MathF.PI / 2f, result.Points[0].ThetaRad, precision: 4);
        Assert.Equal(0f, result.Points[1].ThetaRad, precision: 4);
    }

    [Fact]
    public void Extract_WithIntensity_SetsQFromIntensity()
    {
        var detector = CreateLearnedDetector(CreateConfig(), wallMm: 3000);

        ushort[] d = Wall(3000);
        d[2] = 2400;
        var q = new ushort[Steps];
        q[2] = 3100;

        ForegroundPoints result = detector.Extract(Frame(300, d, q));

        ForegroundPoint p = Assert.Single(result.Points);
        Assert.Equal(3100f, p.Q);
    }

    // ---- しきい値境界 (dr ≥ threshold。静止壁は r_sd = 0 のため基準値のみ有効) ----

    [Fact]
    public void Extract_DrBelowThreshold_IsNotForeground_AtThresholdIsForeground()
    {
        var detector = CreateLearnedDetector(CreateConfig(offsetFromWallMm: 50), wallMm: 3000);

        ushort[] below = Wall(3000);
        below[4] = 2951; // dr = 49 < 50
        Assert.Empty(detector.Extract(Frame(400, below)).Points);

        ushort[] at = Wall(3000);
        at[4] = 2950; // dr = 50 ≥ 50
        ForegroundPoint p = Assert.Single(detector.Extract(Frame(401, at)).Points);
        Assert.Equal(50f, p.DrMm);
    }

    [Fact]
    public void Extract_NoisyBackground_RaisesThresholdBy4Sigma()
    {
        // 学習値 {2980,2990,3000,3010,3020} → 中央値 3000, r_sd = 14.826
        // → しきい値 = max(50, 4·14.826) ≈ 59.3mm。
        var config = CreateConfig(learnFrames: 5);
        var detector = new ForegroundDetector(config);
        ushort[] jitter = { 2980, 2990, 3000, 3010, 3020 };
        foreach (ushort r in jitter)
        {
            detector.Extract(Frame(0, Wall(r)));
        }
        Assert.True(detector.IsLearned);

        ushort[] withinJitter = Wall(3000);
        withinJitter[4] = 2945; // dr = 55 ≥ 50 だが 4σ(≈59.3) 未満 → 棄却
        Assert.Empty(detector.Extract(Frame(500, withinJitter)).Points);

        ushort[] ball = Wall(3000);
        ball[4] = 2900; // dr = 100 > 4σ → 前景
        Assert.Single(detector.Extract(Frame(501, ball)).Points);
    }

    // ---- 無効測距値の除外 ----

    [Fact]
    public void Extract_InvalidValues_AreExcludedFromForeground()
    {
        var detector = CreateLearnedDetector(CreateConfig(), wallMm: 3000);

        ushort[] d = Wall(3000);
        d[1] = 0;     // 無効: 数値上は背景より遥かに手前だが除外されること
        d[2] = 20;    // 無効: SCIP エラーコード域
        d[3] = 59;    // 無効: 測距下限 60mm 未満
        d[4] = 10500; // 無効: 測距上限 10000mm 超え

        ForegroundPoints result = detector.Extract(Frame(600, d));

        Assert.Empty(result.Points);
    }

    [Fact]
    public void Extract_NonReflectiveBeamDuringLearning_TreatsValidReturnAsForeground()
    {
        // 学習中ずっと無反射 (0) だったビームは r_bg = max+ (10000mm)。
        var config = CreateConfig(learnFrames: 3);
        var detector = new ForegroundDetector(config);
        for (int i = 0; i < 3; i++)
        {
            ushort[] learn = Wall(3000);
            learn[6] = 0; // 無反射ビーム
            detector.Extract(Frame(i, learn));
        }
        Assert.True(detector.IsLearned);

        ushort[] d = Wall(3000);
        d[6] = 4000; // 無反射ビームに現れた有効な返り → 前景 (dr = 10000 - 4000)
        ForegroundPoint p = Assert.Single(detector.Extract(Frame(700, d)).Points);
        Assert.Equal(DefaultStartStep + 6, p.Step);
        Assert.Equal(6000f, p.DrMm);
    }

    // ---- Relearn ----

    [Fact]
    public void Relearn_RebuildsBackgroundFromSubsequentFrames()
    {
        var detector = CreateLearnedDetector(CreateConfig(learnFrames: 3), wallMm: 3000);

        detector.Relearn(2); // 部分再学習 (既定 3 フレームより短い)
        Assert.False(detector.IsLearned);

        // 壁が 2600mm へ変わった想定。再学習中は前景ゼロ。
        Assert.Empty(detector.Extract(Frame(800, Wall(2600))).Points);
        Assert.Empty(detector.Extract(Frame(801, Wall(2600))).Points);
        Assert.True(detector.IsLearned);

        // 新背景 2600mm: 静止壁は前景ゼロ、ボール 2100mm は dr=500 で前景。
        Assert.Empty(detector.Extract(Frame(802, Wall(2600))).Points);

        ushort[] ball = Wall(2600);
        ball[4] = 2100;
        ForegroundPoint p = Assert.Single(detector.Extract(Frame(803, ball)).Points);
        Assert.Equal(500f, p.DrMm);

        // 旧背景 3000mm 相当の返りは新背景より奥 → 前景ではない。
        ushort[] old = Wall(2600);
        old[4] = 3000;
        Assert.Empty(detector.Extract(Frame(804, old)).Points);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Relearn_NonPositiveFrames_Throws(int frames)
    {
        var detector = new ForegroundDetector(CreateConfig());

        Assert.Throws<ArgumentOutOfRangeException>(() => detector.Relearn(frames));
    }

    [Fact]
    public void Relearn_BeforeFirstFrame_OverridesInitialLearnFrames()
    {
        var detector = new ForegroundDetector(CreateConfig(learnFrames: 5));

        detector.Relearn(2); // 初回フレーム前 → 初期学習フレーム数の上書き
        detector.Extract(Frame(0, Wall(3000)));
        detector.Extract(Frame(1, Wall(3000)));

        Assert.True(detector.IsLearned);
    }

    // ---- 背景の緩やか追従 (EMA) ----

    [Fact]
    public void Extract_NonForegroundValidPoints_UpdateBackgroundByEma()
    {
        // updateRate = 0.5 (テスト用に大きく)。学習背景 3000mm。
        var detector = CreateLearnedDetector(CreateConfig(learnFrames: 2, updateRate: 0.5), wallMm: 3000);

        // dr = 20 < 50 → 非前景 → EMA で背景が 2990mm へ追従。
        Assert.Empty(detector.Extract(Frame(900, Wall(2980))).Points);

        // 2945mm: 旧背景なら dr = 55 ≥ 50 で前景だが、追従後 (2990) は dr = 45 → 非前景。
        Assert.Empty(detector.Extract(Frame(901, Wall(2945))).Points);
    }

    [Fact]
    public void Extract_WithoutEma_SamePointStaysForeground()
    {
        // updateRate = 0 (追従なし) の対照実験: 同一シーケンスで 2945mm は前景のまま。
        var detector = CreateLearnedDetector(CreateConfig(learnFrames: 2, updateRate: 0.0), wallMm: 3000);

        Assert.Empty(detector.Extract(Frame(900, Wall(2980))).Points);

        ForegroundPoints result = detector.Extract(Frame(901, Wall(2945)));
        Assert.Equal(Steps, result.Points.Count); // 全ステップ dr = 55 ≥ 50
    }

    // ---- フレーム構造検証 ----

    [Fact]
    public void Extract_NullFrame_Throws()
    {
        var detector = new ForegroundDetector(CreateConfig());

        Assert.Throws<ArgumentNullException>(() => detector.Extract(null!));
    }

    [Fact]
    public void Extract_LengthMismatch_Throws()
    {
        var detector = new ForegroundDetector(CreateConfig());
        var bad = new ScanFrame(0, StartStep: 540, EndStep: 548, DistanceMm: new ushort[5]);

        Assert.Throws<ArgumentException>(() => detector.Extract(bad));
    }

    [Fact]
    public void Extract_IntensityLengthMismatch_Throws()
    {
        var detector = new ForegroundDetector(CreateConfig());
        var bad = new ScanFrame(0, StartStep: 540, EndStep: 548,
            DistanceMm: new ushort[9], IntensityQ: new ushort[5]);

        Assert.Throws<ArgumentException>(() => detector.Extract(bad));
    }

    [Fact]
    public void Extract_InvalidStepRange_Throws()
    {
        var detector = new ForegroundDetector(CreateConfig());
        var bad = new ScanFrame(0, StartStep: 600, EndStep: 540, DistanceMm: new ushort[1]);

        Assert.Throws<ArgumentException>(() => detector.Extract(bad));
    }

    [Fact]
    public void Extract_StepRangeChangedAfterFirstFrame_Throws()
    {
        var detector = new ForegroundDetector(CreateConfig());
        detector.Extract(Frame(0, Wall(3000)));

        Assert.Throws<InvalidOperationException>(
            () => detector.Extract(Frame(1, Wall(3000), startStep: 180)));
    }
}
