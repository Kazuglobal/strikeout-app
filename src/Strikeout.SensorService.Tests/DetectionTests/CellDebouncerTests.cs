using Strikeout.SensorService.Debounce;
using Strikeout.Shared.Config;
using Xunit;

namespace Strikeout.SensorService.Tests.DetectionTests;

public class CellDebouncerTests
{
    [Fact]
    public void ShouldAccept_FirstHitOnCell_ReturnsTrue()
    {
        var debouncer = new CellDebouncer(new SensorDetectionConfig());

        Assert.True(debouncer.ShouldAccept(cellId: 4, timestampMs: 1000));
    }

    [Fact]
    public void ShouldAccept_SecondHitWithinDebounceWindow_ReturnsFalse()
    {
        var debouncer = new CellDebouncer(new SensorDetectionConfig { CellDebounceMs = 150 });

        Assert.True(debouncer.ShouldAccept(4, 1000));
        Assert.False(debouncer.ShouldAccept(4, 1100));
    }

    [Fact]
    public void ShouldAccept_SecondHitAfterDebounceWindow_ReturnsTrue()
    {
        var debouncer = new CellDebouncer(new SensorDetectionConfig { CellDebounceMs = 150 });

        Assert.True(debouncer.ShouldAccept(4, 1000));
        Assert.True(debouncer.ShouldAccept(4, 1151));
    }

    [Fact]
    public void ShouldAccept_ExactlyAtDebounceBoundary_ReturnsTrue()
    {
        var debouncer = new CellDebouncer(new SensorDetectionConfig { CellDebounceMs = 150 });

        Assert.True(debouncer.ShouldAccept(4, 1000));
        Assert.True(debouncer.ShouldAccept(4, 1150));
    }

    [Fact]
    public void ShouldAccept_DifferentCells_AreIndependent()
    {
        var debouncer = new CellDebouncer(new SensorDetectionConfig { CellDebounceMs = 150 });

        Assert.True(debouncer.ShouldAccept(1, 1000));
        Assert.True(debouncer.ShouldAccept(2, 1010));
    }

    [Fact]
    public void ShouldAccept_AcceptingAHit_ResetsTheWindowFromThatMoment()
    {
        var debouncer = new CellDebouncer(new SensorDetectionConfig { CellDebounceMs = 150 });

        Assert.True(debouncer.ShouldAccept(4, 1000));
        Assert.True(debouncer.ShouldAccept(4, 1150)); // exactly at boundary from t=1000, accepted
        Assert.False(debouncer.ShouldAccept(4, 1200)); // only 50ms after the reset window start
    }

    [Fact]
    public void ShouldAccept_UsesCanonicalDefaultDebounceOf150Ms_WhenConfigNotOverridden()
    {
        var debouncer = new CellDebouncer(new SensorDetectionConfig());

        Assert.True(debouncer.ShouldAccept(4, 0));
        Assert.False(debouncer.ShouldAccept(4, 149));
        Assert.True(debouncer.ShouldAccept(4, 150));
    }

    [Fact]
    public void ShouldAccept_OutOfOrderTimestampWithinWindow_IsStillSuppressed()
    {
        var debouncer = new CellDebouncer(new SensorDetectionConfig { CellDebounceMs = 150 });

        Assert.True(debouncer.ShouldAccept(4, 1000));
        Assert.False(debouncer.ShouldAccept(4, 900)); // 100ms earlier, still within the window
    }

    [Fact]
    public void Constructor_NullConfig_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new CellDebouncer(null!));
    }

    [Fact]
    public void Constructor_NegativeDebounceMs_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CellDebouncer(new SensorDetectionConfig { CellDebounceMs = -1 }));
    }
}
