using StrikeOut.SensorService.Transform;
using Xunit;

namespace StrikeOut.SensorService.Tests.Transform;

/// <summary>
/// Homography (3x3 平面射影) の射影適用・DLT 最小二乗フィット・残差 RMS のテスト。
/// 期待値は独立実装 (Python) で机上検証済み。
/// </summary>
public class HomographyTests
{
    private const double Tol = 1e-9;

    private static double[][] Matrix(
        double h11, double h12, double h13,
        double h21, double h22, double h23,
        double h31, double h32, double h33)
        => new[]
        {
            new[] { h11, h12, h13 },
            new[] { h21, h22, h23 },
            new[] { h31, h32, h33 },
        };

    /// <summary>既知行列 h から対応点 (src → h(src)) を生成する。</summary>
    private static PointCorrespondence Corr(Homography h, double x, double y)
    {
        var (dstX, dstY) = h.Apply(x, y);
        return new PointCorrespondence(x, y, dstX, dstY);
    }

    // ---- 射影適用 ----

    [Fact]
    public void Apply_Identity_ReturnsSamePoint()
    {
        var h = new Homography(Matrix(1, 0, 0, 0, 1, 0, 0, 0, 1));

        var (x, y) = h.Apply(3.5, -2.25);

        Assert.Equal(3.5, x, Tol);
        Assert.Equal(-2.25, y, Tol);
    }

    [Fact]
    public void Apply_Translation_OffsetsPoint()
    {
        var h = new Homography(Matrix(1, 0, 5, 0, 1, -3, 0, 0, 1));

        var (x, y) = h.Apply(2.0, 2.0);

        Assert.Equal(7.0, x, Tol);
        Assert.Equal(-1.0, y, Tol);
    }

    [Fact]
    public void Apply_Scale_MultipliesAxes()
    {
        var h = new Homography(Matrix(2, 0, 0, 0, 3, 0, 0, 0, 1));

        var (x, y) = h.Apply(1.5, 2.0);

        Assert.Equal(3.0, x, Tol);
        Assert.Equal(6.0, y, Tol);
    }

    [Fact]
    public void Apply_ProjectiveComponent_DividesByW()
    {
        // w = 0.1*2 + 1 = 1.2 → (2/1.2, 4/1.2)
        var h = new Homography(Matrix(1, 0, 0, 0, 1, 0, 0.1, 0, 1));

        var (x, y) = h.Apply(2.0, 4.0);

        Assert.Equal(2.0 / 1.2, x, Tol);
        Assert.Equal(4.0 / 1.2, y, Tol);
    }

    [Fact]
    public void Apply_WNearZero_Throws()
    {
        // w = -x + 1 → x=1 で w=0
        var h = new Homography(Matrix(1, 0, 0, 0, 1, 0, -1, 0, 1));

        Assert.Throws<InvalidOperationException>(() => h.Apply(1.0, 0.0));
    }

    [Fact]
    public void Apply_NonFiniteInput_Throws()
    {
        var h = new Homography(Matrix(1, 0, 0, 0, 1, 0, 0, 0, 1));

        Assert.Throws<ArgumentException>(() => h.Apply(double.NaN, 0.0));
        Assert.Throws<ArgumentException>(() => h.Apply(0.0, double.PositiveInfinity));
    }

    // ---- コンストラクタ検証 ----

    [Fact]
    public void Ctor_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new Homography(null!));
    }

    [Fact]
    public void Ctor_WrongShape_Throws()
    {
        var twoRows = new[] { new[] { 1.0, 0, 0 }, new[] { 0.0, 1, 0 } };
        var shortRow = new[] { new[] { 1.0, 0, 0 }, new[] { 0.0, 1 }, new[] { 0.0, 0, 1 } };

        Assert.Throws<ArgumentException>(() => new Homography(twoRows));
        Assert.Throws<ArgumentException>(() => new Homography(shortRow));
    }

    [Fact]
    public void Ctor_NonFiniteEntry_Throws()
    {
        var withNan = Matrix(1, 0, 0, 0, double.NaN, 0, 0, 0, 1);

        Assert.Throws<ArgumentException>(() => new Homography(withNan));
    }

    [Fact]
    public void Ctor_AllZeroBottomRow_Throws()
    {
        // 第3行が全て 0 だと w が常に 0 で射影不能
        var degenerate = Matrix(1, 0, 0, 0, 1, 0, 0, 0, 0);

        Assert.Throws<ArgumentException>(() => new Homography(degenerate));
    }

    [Fact]
    public void ToMatrix_ReturnsCopyNotInternalState()
    {
        var h = new Homography(Matrix(2, 0, 0, 0, 3, 0, 0, 0, 1));

        var m = h.ToMatrix();
        m[0][0] = 999.0; // コピーの変更が内部状態へ波及しないこと (不変性)

        var (x, _) = h.Apply(1.0, 1.0);
        Assert.Equal(2.0, x, Tol);
    }

    // ---- DLT 最小二乗フィット ----

    [Fact]
    public void Fit_FourExactPoints_RecoversProjectionExactly()
    {
        // 射影成分 (h31/h32 ≠ 0) を含む真値行列。4点対応は厳密解
        var hTrue = new Homography(Matrix(1.2, 0.1, 30, -0.05, 0.9, 60, 0.0004, -0.0002, 1));
        var corr = new[]
        {
            Corr(hTrue, 0, 0),
            Corr(hTrue, 100, 0),
            Corr(hTrue, 100, 50),
            Corr(hTrue, 0, 50),
        };

        var fitted = Homography.Fit(corr);

        // 対応点以外の検証点でも真値行列と一致すること (机上検証: 偏差 ~1e-14)
        var (trueX, trueY) = hTrue.Apply(37.0, 21.0);
        var (fitX, fitY) = fitted.Apply(37.0, 21.0);
        Assert.Equal(trueX, fitX, 1e-6);
        Assert.Equal(trueY, fitY, 1e-6);
        Assert.True(fitted.ResidualRms(corr) < 1e-6,
            $"4点厳密フィットの残差が大きすぎます: {fitted.ResidualRms(corr)}");
    }

    [Fact]
    public void Fit_NoisyEightPoints_ResidualBoundedByNoise()
    {
        // 壁面(m)→px を模した真値 (320 px/m + オフセット) に決定的ノイズ (±0.5px) を加える。
        // 机上検証: 残差 RMS = 0.433、検証点偏差 = 0.111 px
        var hTrue = new Homography(Matrix(320, 0, 96, 0, -320, 1140, 0, 0, 1));
        var src = new[]
        {
            (0.0, 0.0), (6.0, 0.0), (6.0, 3.375), (0.0, 3.375),
            (3.0, 1.6875), (1.5, 0.8), (4.5, 2.5), (2.0, 3.0),
        };
        var noise = new[]
        {
            (0.4, -0.3), (-0.5, 0.2), (0.3, 0.4), (-0.2, -0.5),
            (0.5, -0.4), (-0.3, 0.3), (0.2, -0.2), (-0.4, 0.5),
        };
        var corr = new PointCorrespondence[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            var (x, y) = src[i];
            var (dstX, dstY) = hTrue.Apply(x, y);
            corr[i] = new PointCorrespondence(x, y, dstX + noise[i].Item1, dstY + noise[i].Item2);
        }

        var fitted = Homography.Fit(corr);
        double residual = fitted.ResidualRms(corr);

        // 最小二乗解の残差はノイズ RMS (≈0.52px) 以下、かつノイズがある以上ゼロにはならない
        Assert.InRange(residual, 0.05, 0.6);

        // フィット結果は真値射影の近傍 (ノイズ平均化により 1px 未満)
        var (trueX, trueY) = hTrue.Apply(3.2, 1.2);
        var (fitX, fitY) = fitted.Apply(3.2, 1.2);
        double dev = Math.Sqrt((fitX - trueX) * (fitX - trueX) + (fitY - trueY) * (fitY - trueY));
        Assert.True(dev < 1.0, $"フィット射影の真値からの偏差が大きすぎます: {dev} px");
    }

    [Fact]
    public void Fit_FewerThanFourPoints_Throws()
    {
        var corr = new[]
        {
            new PointCorrespondence(0, 0, 0, 0),
            new PointCorrespondence(1, 0, 1, 0),
            new PointCorrespondence(0, 1, 0, 1),
        };

        Assert.Throws<ArgumentException>(() => Homography.Fit(corr));
    }

    [Fact]
    public void Fit_CollinearPoints_Throws()
    {
        // 4点全てが同一直線上 → 退化系
        var corr = new[]
        {
            new PointCorrespondence(0, 0, 0, 0),
            new PointCorrespondence(1, 1, 2, 2),
            new PointCorrespondence(2, 2, 4, 4),
            new PointCorrespondence(3, 3, 6, 6),
        };

        Assert.Throws<InvalidOperationException>(() => Homography.Fit(corr));
    }

    [Fact]
    public void Fit_NonFiniteCorrespondence_Throws()
    {
        var corr = new[]
        {
            new PointCorrespondence(0, 0, 0, 0),
            new PointCorrespondence(1, 0, 1, 0),
            new PointCorrespondence(0, 1, 0, 1),
            new PointCorrespondence(1, 1, double.NaN, 1),
        };

        Assert.Throws<ArgumentException>(() => Homography.Fit(corr));
    }

    // ---- 残差 RMS ----

    [Fact]
    public void ResidualRms_KnownOffsets_ComputesExactValue()
    {
        // 恒等行列に対し (0,0)→(3,4) は距離5、(1,1)→(1,1) は距離0
        // RMS = sqrt((25+0)/2) = 3.5355339059327378
        var h = new Homography(Matrix(1, 0, 0, 0, 1, 0, 0, 0, 1));
        var corr = new[]
        {
            new PointCorrespondence(0, 0, 3, 4),
            new PointCorrespondence(1, 1, 1, 1),
        };

        Assert.Equal(3.5355339059327378, h.ResidualRms(corr), Tol);
    }

    [Fact]
    public void ResidualRms_EmptyCorrespondences_Throws()
    {
        var h = new Homography(Matrix(1, 0, 0, 0, 1, 0, 0, 0, 1));

        Assert.Throws<ArgumentException>(() => h.ResidualRms(Array.Empty<PointCorrespondence>()));
    }
}
