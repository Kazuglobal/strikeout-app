using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.Detection;
using Xunit;

namespace StrikeOut.SensorService.Tests.Detection;

/// <summary>
/// 無反射集約ビーム (r_bg = max+) の自己回復の回帰テスト。
/// 敵対的レビュー (docs/98 high) で確定した「回復経路がなく、単発の有効測距が
/// そのまま恒久的な偽陽性 /hit になる」欠陥の再発防止。
/// </summary>
public sealed class NoReflectionRecoveryTests
{
    private const int Steps = 5;
    private const int CollapsedStep = 2;   // 学習中ずっと無効測距 → 無反射集約されるビーム

    /// <summary>step 2 だけ無効測距 (0) で学習を完了させたモデルを作る。</summary>
    private static BackgroundModel LearnedModelWithCollapsedBeam(int learnFrames = 4)
    {
        var model = new BackgroundModel(Steps, learnFrames);
        for (int f = 0; f < learnFrames; f++)
        {
            var frame = new ushort[Steps];
            for (int i = 0; i < Steps; i++) frame[i] = (ushort)(i == CollapsedStep ? 0 : 3000);
            model.AddLearningFrame(frame);
        }
        Assert.True(model.IsLearned);
        Assert.Equal(BackgroundModel.MaxValidDistanceMm, model.BackgroundMm(CollapsedStep));
        Assert.Equal(0f, model.SigmaMm(CollapsedStep));
        return model;
    }

    // ---------------------------------------------------------------
    // BackgroundModel 単体
    // ---------------------------------------------------------------

    [Fact]
    public void StableObservations_RecoverBackground_AtThreshold()
    {
        var model = LearnedModelWithCollapsedBeam();

        for (int n = 1; n < BackgroundModel.NoReflectionRecoveryFrames; n++)
        {
            Assert.False(model.ObserveNoReflectionRecovery(CollapsedStep, 3000), $"{n} 回目ではまだ回復しない");
        }
        Assert.True(model.ObserveNoReflectionRecovery(CollapsedStep, 3000),
            $"{BackgroundModel.NoReflectionRecoveryFrames} 回目の安定観測で回復する");

        Assert.Equal(3000f, model.BackgroundMm(CollapsedStep), 0);
        Assert.Equal(BackgroundModel.RecoveredSigmaMm, model.SigmaMm(CollapsedStep));
    }

    [Fact]
    public void TransientOutOfBandObservation_RestartsCounting()
    {
        var model = LearnedModelWithCollapsedBeam();

        for (int n = 0; n < 10; n++) model.ObserveNoReflectionRecovery(CollapsedStep, 3000);
        // 安定帯 (±100mm) を外れた観測 = 別の物体 → 数え直し
        Assert.False(model.ObserveNoReflectionRecovery(CollapsedStep, 5000));

        // 3000 に戻っても再び 40 回必要 (39 回では回復しない)
        for (int n = 1; n < BackgroundModel.NoReflectionRecoveryFrames; n++)
        {
            Assert.False(model.ObserveNoReflectionRecovery(CollapsedStep, 3000));
        }
        Assert.True(model.ObserveNoReflectionRecovery(CollapsedStep, 3000));
    }

    [Fact]
    public void NonCollapsedBeam_IsNotAffected()
    {
        var model = LearnedModelWithCollapsedBeam();

        Assert.False(model.ObserveNoReflectionRecovery(0, 2000));
        Assert.Equal(3000f, model.BackgroundMm(0), 0);   // 通常ビームの背景は変わらない
    }

    [Fact]
    public void ResetBreaksTheStreak()
    {
        var model = LearnedModelWithCollapsedBeam();

        for (int n = 0; n < BackgroundModel.NoReflectionRecoveryFrames - 1; n++)
        {
            model.ObserveNoReflectionRecovery(CollapsedStep, 3000);
        }
        model.ResetNoReflectionRecovery(CollapsedStep);   // 無効測距が戻った想定

        Assert.False(model.ObserveNoReflectionRecovery(CollapsedStep, 3000),
            "リセット後の 1 回目で回復してはならない (連続性が要件)");
    }

    // ---------------------------------------------------------------
    // ForegroundDetector 統合: 恒久出現物が前景であり続けない
    // ---------------------------------------------------------------

    private static SensorTuningConfig Config(int learnFrames = 4) => new(
        new LightCurtainConfig(50, new[] { 50, 80 }),
        new BackgroundConfig(learnFrames, 0.0, 300),
        new ClusteringConfig(60, new MinPointsConfig(2, 1, 4.0), 200),
        new BallConfig(50, 12),
        new HitConfig(150, 0.30, 40));

    private static ScanFrame Frame(long tMs, ushort collapsedValue)
    {
        var d = new ushort[Steps];
        for (int i = 0; i < Steps; i++) d[i] = (ushort)(i == CollapsedStep ? collapsedValue : 3000);
        return new ScanFrame(tMs, 100, 100 + Steps - 1, d);
    }

    [Fact]
    public void PermanentAppearance_StopsBeingForeground_AfterRecoveryWindow()
    {
        var detector = new ForegroundDetector(Config());

        // 学習 (4 フレーム): step2 は無効 → 無反射集約
        for (int f = 0; f < 4; f++) detector.Extract(Frame(f * 25, 0));
        Assert.True(detector.IsLearned);

        // 恒久的に現れた物体 (幕・置かれた荷物・可視化した壁 など): 3000mm を返し続ける
        int foregroundFrames = 0;
        for (int f = 0; f < BackgroundModel.NoReflectionRecoveryFrames + 10; f++)
        {
            var points = detector.Extract(Frame(1000 + f * 25, 3000));
            if (points.Points.Any(p => p.Step == 100 + CollapsedStep)) foregroundFrames++;
        }

        // 回復窓 (40 フレーム = 1 秒) の間だけ前景で、その後は背景に取り込まれて止まる
        Assert.InRange(foregroundFrames, 1, BackgroundModel.NoReflectionRecoveryFrames);

        // 回復後は前景ゼロ (従来はここで永久に前景であり続けた)
        var after = detector.Extract(Frame(9_999, 3000));
        Assert.DoesNotContain(after.Points, p => p.Step == 100 + CollapsedStep);
    }

    [Fact]
    public void TransientBall_ThroughDarkBeam_StaysForeground()
    {
        var detector = new ForegroundDetector(Config());
        for (int f = 0; f < 4; f++) detector.Extract(Frame(f * 25, 0));

        // ボールの横断 (2 フレームだけ有効測距) → 従来どおり前景として検出される
        var s1 = detector.Extract(Frame(1000, 2500));
        var s2 = detector.Extract(Frame(1025, 2500));
        Assert.Contains(s1.Points, p => p.Step == 100 + CollapsedStep);
        Assert.Contains(s2.Points, p => p.Step == 100 + CollapsedStep);

        // 通過後は無効測距に戻る → 回復カウンタはリセットされ、背景は max+ のまま
        detector.Extract(Frame(1050, 0));
        var next = detector.Extract(Frame(1075, 2500));
        Assert.Contains(next.Points, p => p.Step == 100 + CollapsedStep);
    }
}
