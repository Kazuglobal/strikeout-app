using Strikeout.SensorService.Detection;
using Strikeout.SensorService.Model;
using Xunit;

namespace Strikeout.SensorService.Tests.DetectionTests;

public class BackgroundModelTests
{
    private static ScanFrame Frame(long timestampMs, params ScanPoint[] points) => new(timestampMs, points);

    [Fact]
    public void IsLearned_BeforeEnoughScans_IsFalse()
    {
        var model = new BackgroundModel(requiredLearnScans: 3);

        model.Learn(Frame(0, new ScanPoint(0.0, 5000, 100)));
        model.Learn(Frame(25, new ScanPoint(0.0, 5000, 100)));

        Assert.False(model.IsLearned);
        Assert.Equal(2, model.FramesLearned);
    }

    [Fact]
    public void IsLearned_AfterEnoughScans_IsTrue()
    {
        var model = new BackgroundModel(requiredLearnScans: 3);

        for (var i = 0; i < 3; i++)
        {
            model.Learn(Frame(i * 25, new ScanPoint(0.0, 5000, 100)));
        }

        Assert.True(model.IsLearned);
    }

    [Fact]
    public void GetForegroundMask_BeforeAnyLearning_AllFalse()
    {
        var model = new BackgroundModel();

        var mask = model.GetForegroundMask(Frame(0, new ScanPoint(0.0, 3000, 100), new ScanPoint(0.25, 3000, 100)));

        Assert.Equal(2, mask.Length);
        Assert.All(mask, Assert.False);
    }

    [Fact]
    public void GetBackgroundDistanceMm_BeforeLearningThatStep_ReturnsNull()
    {
        var model = new BackgroundModel(requiredLearnScans: 1);
        model.Learn(Frame(0, new ScanPoint(0.0, 5000, 100)));

        Assert.Null(model.GetBackgroundDistanceMm(45.0));
    }

    [Fact]
    public void GetBackgroundDistanceMm_UsesMedianOfLearnedSamples()
    {
        var model = new BackgroundModel(requiredLearnScans: 1);
        model.Learn(Frame(0, new ScanPoint(0.0, 5000, 100)));
        model.Learn(Frame(25, new ScanPoint(0.0, 5010, 100)));
        model.Learn(Frame(50, new ScanPoint(0.0, 4990, 100)));

        Assert.Equal(5000.0, model.GetBackgroundDistanceMm(0.0));
    }

    [Fact]
    public void GetForegroundMask_PointSignificantlyCloserThanBackground_IsForeground()
    {
        var model = new BackgroundModel(requiredLearnScans: 1, foregroundMarginMm: 60.0);
        model.Learn(Frame(0, new ScanPoint(0.0, 5000, 100)));

        var mask = model.GetForegroundMask(Frame(25, new ScanPoint(0.0, 4200, 150)));

        Assert.True(mask[0]);
    }

    [Fact]
    public void GetForegroundMask_PointWithinMarginOfBackground_IsNotForeground()
    {
        var model = new BackgroundModel(requiredLearnScans: 1, foregroundMarginMm: 60.0);
        model.Learn(Frame(0, new ScanPoint(0.0, 5000, 100)));

        var mask = model.GetForegroundMask(Frame(25, new ScanPoint(0.0, 4970, 100)));

        Assert.False(mask[0]);
    }

    [Fact]
    public void GetForegroundMask_ArbitrarilyLargeDrIsNeverRejectedByAnUpperBound()
    {
        // 10.7: parallel light-curtain geometry means a valid hit can return from *very* far
        // in front of its background -- there must be no fixed upper dr ceiling.
        var model = new BackgroundModel(requiredLearnScans: 1, foregroundMarginMm: 60.0);
        model.Learn(Frame(0, new ScanPoint(0.0, 20000, 100)));

        var mask = model.GetForegroundMask(Frame(25, new ScanPoint(0.0, 500, 100)));

        Assert.True(mask[0]);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-10.0)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NaN)]
    public void GetForegroundMask_InvalidReturn_IsNeverForeground(double invalidDistanceMm)
    {
        var model = new BackgroundModel(requiredLearnScans: 1);
        model.Learn(Frame(0, new ScanPoint(0.0, 5000, 100)));

        var mask = model.GetForegroundMask(Frame(25, new ScanPoint(0.0, invalidDistanceMm, 100)));

        Assert.False(mask[0]);
    }

    [Fact]
    public void Learn_NoReturnBeams_TreatedAsVeryLargeBackground_SoAnyRealReturnIsForeground()
    {
        var model = new BackgroundModel(requiredLearnScans: 1, foregroundMarginMm: 60.0);
        // A beam that never returns anything (no-return / beyond max range) during background learning.
        model.Learn(Frame(0, new ScanPoint(0.0, 0.0, 0)));

        var mask = model.GetForegroundMask(Frame(25, new ScanPoint(0.0, 4500, 120)));

        Assert.True(mask[0]);
    }

    [Fact]
    public void GetForegroundMask_MismatchedStep_HasNoBaseline_IsNotForeground()
    {
        var model = new BackgroundModel(requiredLearnScans: 1);
        model.Learn(Frame(0, new ScanPoint(0.0, 5000, 100)));

        var mask = model.GetForegroundMask(Frame(25, new ScanPoint(45.0, 1000, 100)));

        Assert.False(mask[0]);
    }

    [Fact]
    public void Learn_RollsOffOldSamples_TrackingABackgroundShiftBeyondMaxSamplesPerStep()
    {
        var model = new BackgroundModel(requiredLearnScans: 1, maxSamplesPerStep: 3);

        // A stable background at 5000mm...
        for (var i = 0; i < 3; i++)
        {
            model.Learn(Frame(i * 25, new ScanPoint(0.0, 5000, 100)));
        }

        // ...then the background genuinely shifts closer (e.g. furniture moved into view).
        // Old samples must eventually roll off so the model tracks the new background.
        for (var i = 0; i < 3; i++)
        {
            model.Learn(Frame(100 + i * 25, new ScanPoint(0.0, 2000, 100)));
        }

        Assert.Equal(2000.0, model.GetBackgroundDistanceMm(0.0));
    }

    [Fact]
    public void Constructor_NonPositiveAngleStep_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BackgroundModel(angleStepDeg: 0.0));
    }

    [Fact]
    public void Constructor_NonPositiveRequiredLearnScans_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BackgroundModel(requiredLearnScans: 0));
    }

    [Fact]
    public void Constructor_NegativeForegroundMargin_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BackgroundModel(foregroundMarginMm: -1.0));
    }
}
