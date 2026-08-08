using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.HitEmit;
using Xunit;

namespace StrikeOut.SensorService.Tests.HitEmit;

/// <summary>
/// 時間方向ゲート (docs/10 §10.7) の回帰テスト。
/// 敵対的レビューで確定した「走査面内に留まる静止物が 150ms ごとに恒久的に /hit を吐き続ける」
/// 欠陥 (docs/98 high) の再発防止。
/// </summary>
public sealed class PresenceGateTests
{
    // ---------------------------------------------------------------
    // PresenceGate 単体
    // ---------------------------------------------------------------

    [Fact]
    public void FirstObservation_StartsNewEpisode()
    {
        var gate = new PresenceGate();
        Assert.Equal(1_000, gate.Observe(4, 1_000));
    }

    [Fact]
    public void ConsecutiveScans_ContinueSameEpisode()
    {
        // 40Hz 走査 (25ms 間隔) の連続観測は 1 エピソード
        var gate = new PresenceGate();
        Assert.Equal(1_000, gate.Observe(4, 1_000));
        Assert.Equal(1_000, gate.Observe(4, 1_025));
        Assert.Equal(1_000, gate.Observe(4, 1_050));
        Assert.Equal(1_000, gate.Observe(4, 1_075));
    }

    [Fact]
    public void GapBeyondChain_StartsNewEpisode()
    {
        // 61ms (既定連鎖間隔 60ms 超) 空けば別エピソード = 別の物体/別のバウンド
        var gate = new PresenceGate();
        Assert.Equal(1_000, gate.Observe(4, 1_000));
        Assert.Equal(1_061, gate.Observe(4, 1_061));
    }

    [Fact]
    public void DifferentCells_AreIndependent()
    {
        var gate = new PresenceGate();
        Assert.Equal(1_000, gate.Observe(0, 1_000));
        Assert.Equal(1_010, gate.Observe(1, 1_010));
        Assert.Equal(1_000, gate.Observe(0, 1_020));
    }

    [Fact]
    public void TimeGoingBackwards_KeepsEpisode()
    {
        // 逆行観測は安全側 (エピソード維持 = 抑止方向)
        var gate = new PresenceGate();
        Assert.Equal(1_000, gate.Observe(4, 1_000));
        Assert.Equal(1_000, gate.Observe(4, 500));
    }

    [Fact]
    public void InvalidChainGap_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PresenceGate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PresenceGate(-1));
    }

    // ---------------------------------------------------------------
    // HitEmitter 統合: 静止物の抑止とボールの非影響
    // ---------------------------------------------------------------

    private static ProjPx Center3x3Cell4 => new(960f, 600f);

    [Fact]
    public void StaticObject_EmitsOnlyOnce_NotEvery150ms()
    {
        // 走査面内に留まる静止物 (毎走査 25ms 間隔で観測) は、最初の 1 発だけ /hit を出し、
        // デバウンス窓 (150ms) が何度明けても再送出しない。
        var emitter = HitEmitTestData.Emitter();
        int emitted = 0;

        for (long t = 1_000; t <= 3_000; t += 25)   // 2 秒間 = 従来は 150ms 毎に ~13 発出ていた
        {
            var hit = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3Cell4, t);
            if (hit is not null) emitted++;
        }

        Assert.Equal(1, emitted);
    }

    [Fact]
    public void StaticObject_AfterLeaving_NewArrivalEmitsAgain()
    {
        var emitter = HitEmitTestData.Emitter();

        // 滞留 (1000..1500ms, 25ms 刻み) → 最初の 1 発のみ
        int first = 0;
        for (long t = 1_000; t <= 1_500; t += 25)
        {
            if (emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3Cell4, t) is not null)
                first++;
        }
        Assert.Equal(1, first);

        // 500ms 不在の後の再来 (新しい物体/投球) は再び受理される
        var back = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3Cell4, 2_000);
        Assert.NotNull(back);
    }

    [Fact]
    public void BallCrossing_TwoScans_EmitsOnce()
    {
        // ボールの横断は 1〜2 走査。2 走査目は同一エピソード (かつデバウンス窓内) で抑止される。
        var emitter = HitEmitTestData.Emitter();

        var s1 = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3Cell4, 1_000);
        var s2 = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3Cell4, 1_025);

        Assert.NotNull(s1);
        Assert.Null(s2);
    }

    [Fact]
    public void SeparateThrows_ToSameCell_BothEmit()
    {
        // 200ms 空けた別投球 (観測が途切れる = 新エピソード) は通常どおり受理される
        var emitter = HitEmitTestData.Emitter();

        var throw1 = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3Cell4, 1_000);
        var throw2 = emitter.Process(HitEmitTestData.GoodCluster(), HitEmitTestData.Wall, Center3x3Cell4, 1_200);

        Assert.NotNull(throw1);
        Assert.NotNull(throw2);
        Assert.Equal(throw1!.Seq + 1, throw2!.Seq);
    }
}
