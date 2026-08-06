using StrikeOut.SensorService.Detection;
using Xunit;

namespace StrikeOut.SensorService.Tests.Detection;

/// <summary>BackgroundModel (docs/03 §3.3.2 背景プロファイル学習) の単体テスト。</summary>
public class BackgroundModelTests
{
    private const int Steps = 5;

    /// <summary>全ステップ同一値のフレームを生成する。</summary>
    private static ushort[] Uniform(ushort valueMm, int steps = Steps)
    {
        var frame = new ushort[steps];
        Array.Fill(frame, valueMm);
        return frame;
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(-1, 5)]
    [InlineData(5, 0)]
    [InlineData(5, -1)]
    public void Ctor_RejectsNonPositiveArguments(int stepCount, int learnFrames)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BackgroundModel(stepCount, learnFrames));
    }

    [Fact]
    public void IsLearned_BecomesTrueExactlyAtTargetFrameCount()
    {
        var model = new BackgroundModel(Steps, learnFrames: 3);

        Assert.False(model.IsLearned);
        Assert.False(model.AddLearningFrame(Uniform(3000)));
        Assert.False(model.AddLearningFrame(Uniform(3000)));
        Assert.False(model.IsLearned);
        Assert.True(model.AddLearningFrame(Uniform(3000)));
        Assert.True(model.IsLearned);
    }

    [Fact]
    public void Learning_UsesPerStepMedian_RobustToTransientOutlier()
    {
        var model = new BackgroundModel(Steps, learnFrames: 5);
        // 4 フレームは壁 3000mm、1 フレームだけ学習中にボールが横切った想定 (600mm)。
        for (int i = 0; i < 4; i++)
        {
            model.AddLearningFrame(Uniform(3000));
        }
        model.AddLearningFrame(Uniform(600));

        Assert.Equal(3000f, model.BackgroundMm(0));
    }

    [Fact]
    public void Learning_EvenSampleCount_UsesMeanOfMiddleTwo()
    {
        var model = new BackgroundModel(1, learnFrames: 4);
        model.AddLearningFrame(new ushort[] { 2900 });
        model.AddLearningFrame(new ushort[] { 3000 });
        model.AddLearningFrame(new ushort[] { 3100 });
        model.AddLearningFrame(new ushort[] { 3200 });

        Assert.Equal(3050f, model.BackgroundMm(0));
    }

    [Fact]
    public void Learning_ExcludesInvalidSamplesFromMedian()
    {
        var model = new BackgroundModel(1, learnFrames: 5);
        // 有効 3 / 無効 2 (0 と SCIP エラーコード 20)。中央値は有効サンプルのみから算出。
        model.AddLearningFrame(new ushort[] { 0 });
        model.AddLearningFrame(new ushort[] { 3000 });
        model.AddLearningFrame(new ushort[] { 20 });
        model.AddLearningFrame(new ushort[] { 3000 });
        model.AddLearningFrame(new ushort[] { 3000 });

        Assert.Equal(3000f, model.BackgroundMm(0));
    }

    [Fact]
    public void Learning_MajorityInvalidBeam_CollapsesToMaxPlus()
    {
        var model = new BackgroundModel(1, learnFrames: 5);
        // 有効 2 / 無効 3 (過半数未満) → 無反射ビームとして r_bg = max+ (10000mm)、r_sd = 0。
        model.AddLearningFrame(new ushort[] { 0 });
        model.AddLearningFrame(new ushort[] { 3000 });
        model.AddLearningFrame(new ushort[] { 0 });
        model.AddLearningFrame(new ushort[] { 3000 });
        model.AddLearningFrame(new ushort[] { 65535 }); // 測距範囲上限超え → 無効

        Assert.Equal((float)BackgroundModel.MaxValidDistanceMm, model.BackgroundMm(0));
        Assert.Equal(0f, model.SigmaMm(0));
    }

    [Fact]
    public void Learning_ComputesSigmaFromMad()
    {
        var model = new BackgroundModel(1, learnFrames: 5);
        // 中央値 3000、|偏差| = {20,10,0,10,20} → MAD = 10 → r_sd = 14.826。
        model.AddLearningFrame(new ushort[] { 2980 });
        model.AddLearningFrame(new ushort[] { 2990 });
        model.AddLearningFrame(new ushort[] { 3000 });
        model.AddLearningFrame(new ushort[] { 3010 });
        model.AddLearningFrame(new ushort[] { 3020 });

        Assert.Equal(3000f, model.BackgroundMm(0));
        Assert.Equal(14.826f, model.SigmaMm(0), precision: 3);
    }

    [Fact]
    public void AddLearningFrame_AfterLearned_Throws()
    {
        var model = new BackgroundModel(Steps, learnFrames: 1);
        model.AddLearningFrame(Uniform(3000));

        Assert.Throws<InvalidOperationException>(() => model.AddLearningFrame(Uniform(3000)));
    }

    [Fact]
    public void AddLearningFrame_WrongLength_Throws()
    {
        var model = new BackgroundModel(Steps, learnFrames: 2);

        Assert.Throws<ArgumentException>(() => model.AddLearningFrame(new ushort[Steps + 1]));
    }

    [Fact]
    public void ProfileAccess_BeforeLearned_Throws()
    {
        var model = new BackgroundModel(Steps, learnFrames: 2);

        Assert.Throws<InvalidOperationException>(() => model.BackgroundMm(0));
        Assert.Throws<InvalidOperationException>(() => model.SigmaMm(0));
    }

    [Fact]
    public void ProfileAccess_IndexOutOfRange_Throws()
    {
        var model = new BackgroundModel(Steps, learnFrames: 1);
        model.AddLearningFrame(Uniform(3000));

        Assert.Throws<ArgumentOutOfRangeException>(() => model.BackgroundMm(Steps));
        Assert.Throws<ArgumentOutOfRangeException>(() => model.SigmaMm(-1));
    }

    [Fact]
    public void BeginRelearn_DiscardsProfileAndRelearnsWithNewFrames()
    {
        var model = new BackgroundModel(Steps, learnFrames: 3);
        for (int i = 0; i < 3; i++)
        {
            model.AddLearningFrame(Uniform(3000));
        }
        Assert.True(model.IsLearned);

        // 壁位置が変わった想定で 2 フレームの部分再学習。
        model.BeginRelearn(2);
        Assert.False(model.IsLearned);
        Assert.Equal(2, model.TargetFrames);

        model.AddLearningFrame(Uniform(2500));
        model.AddLearningFrame(Uniform(2500));
        Assert.True(model.IsLearned);
        Assert.Equal(2500f, model.BackgroundMm(0));
    }

    [Fact]
    public void BeginRelearn_NonPositiveFrames_Throws()
    {
        var model = new BackgroundModel(Steps, learnFrames: 2);

        Assert.Throws<ArgumentOutOfRangeException>(() => model.BeginRelearn(0));
    }

    [Fact]
    public void ApplyEma_MovesBackgroundTowardObservation()
    {
        var model = new BackgroundModel(1, learnFrames: 1);
        model.AddLearningFrame(new ushort[] { 3000 });

        model.ApplyEma(0, rMm: 2980f, alpha: 0.5);

        Assert.Equal(2990f, model.BackgroundMm(0));
    }

    [Fact]
    public void ApplyEma_BeforeLearned_Throws()
    {
        var model = new BackgroundModel(1, learnFrames: 2);

        Assert.Throws<InvalidOperationException>(() => model.ApplyEma(0, 3000f, 0.5));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    [InlineData(-0.1)]
    public void ApplyEma_AlphaOutOfRange_Throws(double alpha)
    {
        var model = new BackgroundModel(1, learnFrames: 1);
        model.AddLearningFrame(new ushort[] { 3000 });

        Assert.Throws<ArgumentOutOfRangeException>(() => model.ApplyEma(0, 3000f, alpha));
    }

    [Theory]
    [InlineData(59, false)]    // 下限未満 (0.06m 未満)
    [InlineData(60, true)]     // 下限ちょうど
    [InlineData(10000, true)]  // 上限ちょうど
    [InlineData(10001, false)] // 上限超え
    [InlineData(0, false)]     // 無効値 0
    [InlineData(20, false)]    // SCIP エラーコード域
    public void IsValidDistance_EnforcesSensorRange(int distanceMm, bool expected)
    {
        Assert.Equal(expected, BackgroundModel.IsValidDistance((ushort)distanceMm));
    }
}
