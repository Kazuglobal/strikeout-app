using System.Collections.Concurrent;
using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.HitEmit;
using Xunit;

namespace StrikeOut.SensorService.Tests.HitEmit;

public class HitEmitterTests
{
    private static ProjPx Center3x3(int cell) => HitEmitTestData.Resolver3x3().CellCenters[cell];
    private static ProjPx Center5x5(int cell) => HitEmitTestData.Resolver5x5().CellCenters[cell];

    // ---- HitEventOut 生成 (ICD 9引数。docs/10 §10.1) ----

    [Fact]
    public void HitAtCellCenter_EmitsEventWithIcdFields()
    {
        var emitter = HitEmitTestData.Emitter();
        var wall = new WallPointMm(2700.4f, 1500.6f);

        var e = emitter.Process(HitEmitTestData.GoodCluster(size: 4), wall, Center3x3(4), tCaptureMs: 123_456_789L);

        Assert.NotNull(e);
        Assert.Equal(0, e.Seq);                    // Seq は 0 起点
        Assert.Equal(123_456_789L, e.TCaptureMs);  // 透過
        Assert.Equal(960, e.U);                    // px 丸め int
        Assert.Equal(600, e.V);
        Assert.Equal(2700, e.XWallMm);             // wall 丸め int
        Assert.Equal(1501, e.YWallMm);
        Assert.Equal(4, e.Cell);
        Assert.Equal(4, e.ClusterSize);
        Assert.InRange(e.Confidence, 0.30f, 1.0f);
    }

    // ---- デバウンス (同一セル 150ms) ----

    [Fact]
    public void SameCellWithinDebounceWindow_ReturnsNull()
    {
        var emitter = HitEmitTestData.Emitter();
        var px = Center3x3(4);

        var first = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, px, 1_000);
        var second = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, px, 1_100);
        var third = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, px, 1_151);

        Assert.NotNull(first);
        Assert.Null(second);
        Assert.NotNull(third);
        Assert.Equal(0, first.Seq);
        Assert.Equal(1, third.Seq); // 棄却は Seq を消費しない
    }

    [Fact]
    public void DifferentCells_AreNotDebouncedAgainstEachOther()
    {
        var emitter = HitEmitTestData.Emitter();

        var e0 = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3(0), 1_000);
        var e1 = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3(1), 1_010);

        Assert.NotNull(e0);
        Assert.NotNull(e1);
        Assert.Equal(0, e0.Cell);
        Assert.Equal(1, e1.Cell);
        Assert.Equal(0, e0.Seq);
        Assert.Equal(1, e1.Seq);
    }

    // ---- confidence しきい値破棄 ----

    [Fact]
    public void LowConfidence_IsDiscarded_WithoutConsumingSeqOrDebounce()
    {
        var emitter = HitEmitTestData.Emitter();
        var px = Center3x3(4);

        var weak = emitter.Process(HitEmitTestData.WeakCluster(), HitEmitTestData.Wall, px, 1_000);
        // 直後 (窓内時刻) でも受理される = 低確度イベントはデバウンス窓を張らない
        var good = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, px, 1_001);

        Assert.Null(weak);
        Assert.NotNull(good);
        Assert.Equal(0, good.Seq); // Seq も未消費
    }

    // ---- ガター (-1) ----

    [Fact]
    public void GutterHit_IsEmittedWithCellMinusOne_AndDebounced()
    {
        var emitter = HitEmitTestData.Emitter();
        var c0 = Center3x3(0);
        var c1 = Center3x3(1);
        var gutterPx = new ProjPx((c0.U + c1.U) / 2f, c0.V); // セル間の空隙

        var first = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, gutterPx, 1_000);
        var second = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, gutterPx, 1_100);
        var third = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, gutterPx, 1_151);

        Assert.NotNull(first);
        Assert.Equal(-1, first.Cell);
        Assert.Null(second);   // ガターもデバウンス対象
        Assert.NotNull(third);
        Assert.Equal(-1, third.Cell);
    }

    // ---- activeRegion 大外れ → null ----

    [Fact]
    public void FarOutsideActiveRegion_ReturnsNull_WithoutConsumingSeq()
    {
        var emitter = HitEmitTestData.Emitter();

        var outlier = emitter.Process(
            HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, new ProjPx(960f, 10f), 1_000);
        var hit = emitter.Process(
            HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3(4), 1_010);

        Assert.Null(outlier);
        Assert.NotNull(hit);
        Assert.Equal(0, hit.Seq);
    }

    // ---- SetLayout (レイアウト切替 / 難易度) ----

    [Fact]
    public void SetLayout5x5_ResolvesAllCells0To24()
    {
        var emitter = HitEmitTestData.Emitter();
        emitter.SetLayout("5x5", 1.0f);

        for (var cell = 0; cell < 25; cell++)
        {
            var e = emitter.Process(
                HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center5x5(cell), tCaptureMs: 1_000 + cell);

            Assert.NotNull(e);
            Assert.Equal(cell, e.Cell);
            Assert.Equal(cell, e.Seq); // 逐次受理で Seq も 0..24
        }
    }

    [Fact]
    public void SetLayoutHardSize_ShrinksHitRadius()
    {
        var emitter = HitEmitTestData.Emitter();
        var c4 = Center3x3(4);
        var probe = new ProjPx(c4.U + 100f, c4.V); // 100px: 130 以内 / 91 超

        var normal = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, probe, 1_000);
        emitter.SetLayout("3x3", 0.70f);
        var hard = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, probe, 10_000);

        Assert.NotNull(normal);
        Assert.Equal(4, normal.Cell);
        Assert.NotNull(hard);
        Assert.Equal(-1, hard.Cell); // 縮小半径の外 → ガター
    }

    [Fact]
    public void SetLayout_ResetsDebounce_ButKeepsSeqMonotonic()
    {
        var emitter = HitEmitTestData.Emitter();
        var px = Center3x3(4);

        var before = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, px, 1_000);
        emitter.SetLayout("3x3", 1.0f); // 同一レイアウトでも切替でデバウンス履歴は破棄
        var after = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, px, 1_010);

        Assert.NotNull(before);
        Assert.NotNull(after);
        Assert.Equal(0, before.Seq);
        Assert.Equal(1, after.Seq); // Seq はリセットされない
    }

    [Fact]
    public void UnknownLayoutId_Throws_AndKeepsCurrentLayout()
    {
        var emitter = HitEmitTestData.Emitter();

        Assert.Throws<ArgumentException>(() => emitter.SetLayout("9x9", 1.0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => emitter.SetLayout("3x3", 0f));

        // 失敗後も現行 3x3 のまま動作
        var e = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3(8), 1_000);
        Assert.NotNull(e);
        Assert.Equal(8, e.Cell);
    }

    // ---- Seq 単調増加 / スレッド安全 ----

    [Fact]
    public void Seq_IsMonotonicAcrossCellsAndLayoutSwitch()
    {
        var emitter = HitEmitTestData.Emitter();

        var e0 = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3(0), 1_000);
        var e1 = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3(4), 1_001);
        emitter.SetLayout("5x5", 1.0f);
        var e2 = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center5x5(24), 1_002);

        Assert.NotNull(e0);
        Assert.NotNull(e1);
        Assert.NotNull(e2);
        Assert.Equal(0, e0.Seq);
        Assert.Equal(1, e1.Seq);
        Assert.Equal(2, e2.Seq);
    }

    [Fact]
    public void ParallelHitsOnDistinctCells_GetUniqueContiguousSeqs()
    {
        var emitter = HitEmitTestData.Emitter("5x5", 1.0f);
        var centers = HitEmitTestData.Resolver5x5().CellCenters;
        var events = new ConcurrentBag<HitEventOut>();

        Parallel.For(0, 25, cell =>
        {
            var e = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, centers[cell], 1_000);
            if (e is not null)
            {
                events.Add(e);
            }
        });

        // 25 セルすべて別セル → 全件受理。Seq は重複なく 0..24 を埋める
        Assert.Equal(25, events.Count);
        var seqs = events.Select(e => e.Seq).OrderBy(s => s).ToArray();
        Assert.Equal(Enumerable.Range(0, 25).ToArray(), seqs);
        Assert.Equal(25, events.Select(e => e.Cell).Distinct().Count());
    }

    // ---- 入力検証 ----

    [Fact]
    public void NonFiniteInputs_Throw()
    {
        var emitter = HitEmitTestData.Emitter();

        Assert.Throws<ArgumentNullException>(() =>
            emitter.Process(null!, HitEmitTestData.Wall, Center3x3(4), 1_000));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            emitter.Process(HitEmitTestData.GoodCluster(), new WallPointMm(float.NaN, 0f), Center3x3(4), 1_000));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, new ProjPx(float.NaN, 0f), 1_000));
    }
}
