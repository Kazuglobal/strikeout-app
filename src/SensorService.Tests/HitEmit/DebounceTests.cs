using StrikeOut.SensorService.HitEmit;
using Xunit;

namespace StrikeOut.SensorService.Tests.HitEmit;

public class DebounceTests
{
    private const int WindowMs = 150; // docs/10 §10.4 cellDebounceMs

    [Fact]
    public void FirstHit_IsAccepted()
    {
        var debounce = new Debounce(WindowMs);

        Assert.True(debounce.TryAccept(cell: 4, tMs: 1_000));
    }

    [Fact]
    public void SecondHit_WithinWindow_IsRejected()
    {
        var debounce = new Debounce(WindowMs);

        Assert.True(debounce.TryAccept(4, 1_000));
        Assert.False(debounce.TryAccept(4, 1_100));
    }

    [Fact]
    public void SecondHit_JustInsideWindow_IsRejected()
    {
        // docs/03 §3.3.6: 除去条件は「直前ヒットから T_debounce 未満」→ 149ms は棄却
        var debounce = new Debounce(WindowMs);

        Assert.True(debounce.TryAccept(4, 1_000));
        Assert.False(debounce.TryAccept(4, 1_149));
    }

    [Fact]
    public void SecondHit_AtExactWindowBoundary_IsAccepted()
    {
        // ちょうど 150ms 経過 = クールダウン明け (Unity 側 Judge と同一境界。docs/98 low 指摘の修正)
        var debounce = new Debounce(WindowMs);

        Assert.True(debounce.TryAccept(4, 1_000));
        Assert.True(debounce.TryAccept(4, 1_150));
    }

    [Fact]
    public void SecondHit_AfterWindow_IsAccepted()
    {
        var debounce = new Debounce(WindowMs);

        Assert.True(debounce.TryAccept(4, 1_000));
        Assert.True(debounce.TryAccept(4, 1_151));
    }

    [Fact]
    public void RejectedHit_DoesNotExtendWindow()
    {
        var debounce = new Debounce(WindowMs);

        Assert.True(debounce.TryAccept(4, 1_000));
        Assert.False(debounce.TryAccept(4, 1_100)); // 棄却。窓は 1000 起点のまま
        Assert.True(debounce.TryAccept(4, 1_151));  // 1000 から 151ms → 受理
    }

    [Fact]
    public void DifferentCells_AreIndependent()
    {
        var debounce = new Debounce(WindowMs);

        Assert.True(debounce.TryAccept(0, 1_000));
        Assert.True(debounce.TryAccept(1, 1_010));
        Assert.True(debounce.TryAccept(8, 1_020));
        Assert.False(debounce.TryAccept(0, 1_030)); // cell 0 のみ窓内
    }

    [Fact]
    public void GutterCell_IsAlsoDebounced()
    {
        // 連続ガター (-1) スパム防止
        var debounce = new Debounce(WindowMs);

        Assert.True(debounce.TryAccept(CellResolver.GutterCell, 1_000));
        Assert.False(debounce.TryAccept(CellResolver.GutterCell, 1_100));
        Assert.True(debounce.TryAccept(CellResolver.GutterCell, 1_151));
    }

    [Fact]
    public void TimeGoingBackwards_IsRejected()
    {
        // 順序入れ替わりは安全側 (棄却) に倒す
        var debounce = new Debounce(WindowMs);

        Assert.True(debounce.TryAccept(4, 1_000));
        Assert.False(debounce.TryAccept(4, 500));
    }

    [Fact]
    public void ZeroWindow_DisablesDebounce()
    {
        // 「未満で棄却」境界では windowMs=0 は診断用の無効化 (すべて受理) を意味する。
        // 同一走査内の同一セル重複は既定運用 (150ms) では diff=0 < 150 で棄却される。
        var debounce = new Debounce(0);

        Assert.True(debounce.TryAccept(4, 1_000));
        Assert.True(debounce.TryAccept(4, 1_000));
        Assert.True(debounce.TryAccept(4, 1_001));
    }

    [Fact]
    public void NegativeWindow_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Debounce(-1));
    }
}
