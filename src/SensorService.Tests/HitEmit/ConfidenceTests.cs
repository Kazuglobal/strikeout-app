using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.HitEmit;
using Xunit;

namespace StrikeOut.SensorService.Tests.HitEmit;

public class ConfidenceTests
{
    private const float ConfidenceMin = 0.30f; // docs/10 §10.4 confidence_min

    private static Cluster Make(int size, float spreadMm, float meanDrMm) =>
        new(RMm: 4000f, ThetaRad: 0.1f, Size: size, SpreadMm: spreadMm, MeanDrMm: meanDrMm, MeanQ: 0f);

    [Fact]
    public void IdealBallCluster_ScoresMaximum()
    {
        // 点数飽和 (4)・理想幅 (50mm)・dr 飽和 (400mm ≥ 300mm) → 1.0
        var confidence = Confidence.Compute(Make(4, 50f, 400f));

        Assert.Equal(1.0f, confidence, 3);
    }

    [Fact]
    public void WeakSinglePointCluster_FallsBelowAcceptThreshold()
    {
        // Size=1, Spread=0, dr=0 → 0.4×0.25 + 0.3×0.5 + 0 = 0.25 < 0.30
        var confidence = Confidence.Compute(Make(1, 0f, 0f));

        Assert.True(confidence < ConfidenceMin, $"confidence={confidence} は {ConfidenceMin} 未満のはず");
    }

    [Fact]
    public void FarRangeSinglePoint_WithStrongDr_IsAcceptable()
    {
        // 遠域 min_pts=1 (docs/10 §10.4) の的球: dr が明確なら受理閾を超える
        var confidence = Confidence.Compute(Make(1, 0f, 500f));

        Assert.True(confidence >= ConfidenceMin, $"confidence={confidence} は {ConfidenceMin} 以上のはず");
    }

    [Fact]
    public void Compute_IsDeterministic()
    {
        var cluster = Make(3, 42f, 250f);

        Assert.Equal(Confidence.Compute(cluster), Confidence.Compute(cluster));
    }

    [Theory]
    [InlineData(1, 0f, 0f)]
    [InlineData(4, 50f, 400f)]
    [InlineData(100, 5000f, 100000f)] // 極端値でも [0,1] にクランプ
    [InlineData(2, 0f, 0f)]
    [InlineData(1, 300f, 50f)]
    public void Compute_AlwaysWithinUnitRange(int size, float spreadMm, float meanDrMm)
    {
        var confidence = Confidence.Compute(Make(size, spreadMm, meanDrMm));

        Assert.InRange(confidence, 0f, 1f);
    }

    [Fact]
    public void MoreClusterPoints_NeverLowerConfidence()
    {
        var small = Confidence.Compute(Make(1, 50f, 200f));
        var large = Confidence.Compute(Make(4, 50f, 200f));

        Assert.True(large > small);
    }

    [Fact]
    public void BallLikeSpread_ScoresHigherThanArmLikeSpread()
    {
        // φ5cm 球らしい幅 (50mm) は腕らしい幅 (150mm) より高確度
        var ball = Confidence.Compute(Make(3, 50f, 200f));
        var arm = Confidence.Compute(Make(3, 150f, 200f));

        Assert.True(ball > arm);
    }

    [Fact]
    public void InvalidCluster_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => Confidence.Compute(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => Confidence.Compute(Make(0, 50f, 200f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Confidence.Compute(Make(3, float.NaN, 200f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Confidence.Compute(Make(3, 50f, float.PositiveInfinity)));
    }

    [Fact]
    public void SlightlyNegativeMeasurementNoise_IsTreatedAsZero()
    {
        // 計測ノイズ由来の微小負値は 0 と同値 (例外にしない)
        Assert.Equal(
            Confidence.Compute(Make(2, 0f, 0f)),
            Confidence.Compute(Make(2, -0.5f, -0.5f)));
    }
}
