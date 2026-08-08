using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.HitEmit;
using Xunit;

namespace StrikeOut.SensorService.Tests.HitEmit;

public class CellResolverTests
{
    // ---- 3x3: セル番号規約 (左上origin・行優先 0-8。docs/10 §10.1) ----

    [Fact]
    public void ThreeByThree_AllNineCenters_ResolveToRowMajorCells()
    {
        var resolver = HitEmitTestData.Resolver3x3();

        Assert.Equal(9, resolver.CellCount);
        for (var cell = 0; cell < 9; cell++)
        {
            Assert.Equal(cell, resolver.Resolve(resolver.CellCenters[cell]));
        }
    }

    [Fact]
    public void ThreeByThree_CellCenters_AreRowMajorFromTopLeft()
    {
        var resolver = HitEmitTestData.Resolver3x3();
        var c = resolver.CellCenters;

        // 行内 (0→1→2): U が増加、V は同一
        Assert.True(c[0].U < c[1].U && c[1].U < c[2].U);
        Assert.Equal(c[0].V, c[1].V, 3);
        Assert.Equal(c[1].V, c[2].V, 3);

        // 列内 (0→3→6): V が増加 (y下+)、U は同一
        Assert.True(c[0].V < c[3].V && c[3].V < c[6].V);
        Assert.Equal(c[0].U, c[3].U, 3);
        Assert.Equal(c[3].U, c[6].U, 3);

        // 左上原点: cell 0 が最小 U・最小 V、cell 8 が最大 U・最大 V
        Assert.True(c[0].U < c[8].U && c[0].V < c[8].V);
    }

    [Fact]
    public void ThreeByThree_CenterCell_IsAtActiveRegionCenter()
    {
        // activeRegion (0,60,1920,1080) の中心 = (960, 600)。margin/gap は対称なので cell 4 は領域中心
        var resolver = HitEmitTestData.Resolver3x3();
        var center = resolver.CellCenters[4];

        Assert.Equal(960f, center.U, 2);
        Assert.Equal(600f, center.V, 2);
    }

    // ---- 半径ベース判定 (hitRadiusPx=130) ----

    [Fact]
    public void PointJustInsideRadius_Hits()
    {
        var resolver = HitEmitTestData.Resolver3x3();
        var c4 = resolver.CellCenters[4];

        Assert.Equal(4, resolver.Resolve(new ProjPx(c4.U + 129f, c4.V)));
    }

    [Fact]
    public void PointJustOutsideRadius_IsGutter()
    {
        var resolver = HitEmitTestData.Resolver3x3();
        var c4 = resolver.CellCenters[4];

        // 130.5px > 130px。隣接セル中心へも届かない位置 → ガター
        Assert.Equal(CellResolver.GutterCell, resolver.Resolve(new ProjPx(c4.U, c4.V + 130.5f)));
    }

    [Fact]
    public void MidpointBetweenAdjacentCells_IsGutter()
    {
        var resolver = HitEmitTestData.Resolver3x3();
        var c0 = resolver.CellCenters[0];
        var c1 = resolver.CellCenters[1];
        var mid = new ProjPx((c0.U + c1.U) / 2f, c0.V);

        Assert.Equal(CellResolver.GutterCell, resolver.Resolve(mid));
    }

    // ---- activeRegion 大外れ → null (gridOutlierRejectPx=40) ----

    [Fact]
    public void PointBeyondRejectMargin_ReturnsNull()
    {
        var resolver = HitEmitTestData.Resolver3x3();

        // 上端 y=60、許容 60-40=20。v=19 は 41px 外 → 破棄
        Assert.Null(resolver.Resolve(new ProjPx(960f, 19f)));
        // 左端 x=0。u=-41 → 破棄
        Assert.Null(resolver.Resolve(new ProjPx(-41f, 600f)));
        // 下端 y=1140。v=1181 → 破棄
        Assert.Null(resolver.Resolve(new ProjPx(960f, 1181f)));
    }

    [Fact]
    public void PointWithinRejectMargin_OutsideRegion_IsKeptAsGutter()
    {
        var resolver = HitEmitTestData.Resolver3x3();

        // v=21 は上端の 39px 外 (≤40) → 破棄せずガター判定 (最寄り的まで届かない)
        Assert.Equal(CellResolver.GutterCell, resolver.Resolve(new ProjPx(960f, 21f)));
    }

    // ---- targetSizePct による半径縮小 (Hard=0.70。docs/10 §10.4) ----

    [Fact]
    public void TargetSizePct070_ShrinksEffectiveRadius()
    {
        var normal = HitEmitTestData.Resolver3x3(targetSizePct: 1.0f);
        var hard = HitEmitTestData.Resolver3x3(targetSizePct: 0.70f);
        var c4 = normal.CellCenters[4];
        var probe = new ProjPx(c4.U + 100f, c4.V); // 100px: 130 以内 / 91 (=130×0.70) 超

        Assert.Equal(91f, hard.HitRadiusPx, 3);
        Assert.Equal(4, normal.Resolve(probe));
        Assert.Equal(CellResolver.GutterCell, hard.Resolve(probe));
    }

    [Fact]
    public void TargetSizePct070_StillHitsInsideShrunkRadius()
    {
        var hard = HitEmitTestData.Resolver3x3(targetSizePct: 0.70f);
        var c4 = hard.CellCenters[4];

        Assert.Equal(4, hard.Resolve(new ProjPx(c4.U + 90f, c4.V)));
    }

    // ---- 5x5: cell 0-24 (行優先) ----

    [Fact]
    public void FiveByFive_AllTwentyFiveCenters_ResolveToRowMajorCells()
    {
        var resolver = HitEmitTestData.Resolver5x5();

        Assert.Equal(25, resolver.CellCount);
        for (var cell = 0; cell < 25; cell++)
        {
            Assert.Equal(cell, resolver.Resolve(resolver.CellCenters[cell]));
        }
    }

    [Fact]
    public void FiveByFive_IndexFollowsRowTimesColsPlusCol()
    {
        var resolver = HitEmitTestData.Resolver5x5();
        var c = resolver.CellCenters;

        // cell 13 = row2 × 5 + col3: 同行の cell 10 と V 一致、同列の cell 3 と U 一致
        Assert.Equal(c[10].V, c[13].V, 3);
        Assert.Equal(c[3].U, c[13].U, 3);

        // 行優先: 各行の左端 (5の倍数) は前行の右端より下
        Assert.True(c[4].V < c[5].V);
        Assert.True(c[5].U < c[4].U);
    }

    // ---- 入力検証 ----

    [Fact]
    public void InvalidLayoutValues_Throw()
    {
        var region = HitEmitTestData.ActiveRegion;

        Assert.Throws<ArgumentException>(() => new CellResolver(
            HitEmitTestData.Layout3x3 with { Cols = 0 }, region, 40, 1f));
        Assert.Throws<ArgumentException>(() => new CellResolver(
            HitEmitTestData.Layout3x3 with { MarginPct = 0.5 }, region, 40, 1f));
        Assert.Throws<ArgumentException>(() => new CellResolver(
            HitEmitTestData.Layout3x3 with { HitRadiusPx = 0 }, region, 40, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CellResolver(
            HitEmitTestData.Layout3x3, region, -1, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CellResolver(
            HitEmitTestData.Layout3x3, region, 40, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CellResolver(
            HitEmitTestData.Layout3x3, region, 40, float.NaN));
    }

    [Fact]
    public void NonFinitePixel_Throws()
    {
        var resolver = HitEmitTestData.Resolver3x3();

        Assert.Throws<ArgumentOutOfRangeException>(() => resolver.Resolve(new ProjPx(float.NaN, 600f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => resolver.Resolve(new ProjPx(960f, float.PositiveInfinity)));
    }
}
