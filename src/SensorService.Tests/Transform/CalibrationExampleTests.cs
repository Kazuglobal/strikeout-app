using System.Text.Json;
using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.Transform;
using Xunit;

namespace StrikeOut.SensorService.Tests.Transform;

/// <summary>
/// リポジトリ実例 config/calibration.json を読み込んだ変換の妥当性テスト。
///
/// 【前提】同ファイルは較正フォーマットを示す合成サンプルであり、referencePoints の
/// 極座標 (r, theta) と投影座標 (u, v) は homography を介して厳密には整合しない
/// (実機較正で上書きされる値)。したがって本テストは「厳密一致」ではなく、
/// (a) 読み込み・LoadCalibration が成功すること、
/// (b) homography が referencePoints 近傍 (参照ピクセル周辺) で可逆かつ妥当な壁面域に写ること、
/// (c) 極座標→壁面変換が幾何的に自己整合し、写像結果が物理的な妥当域に収まること、
/// を検証する。
/// </summary>
public class CalibrationExampleTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// テスト実行ディレクトリ (bin/...) から上位へ辿り、リポジトリの config/calibration.json を見つける。
    /// 見つからない場合は明確な失敗とする (スキップしない)。
    /// </summary>
    private static string FindCalibrationJsonPath()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int depth = 0; depth < 12 && dir is not null; depth++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "config", "calibration.json");
            if (File.Exists(candidate)) return candidate;
        }
        throw new InvalidOperationException(
            "config/calibration.json がテスト実行ディレクトリの上位に見つかりません。" +
            $"リポジトリ構成 (strikeout/config/calibration.json) を確認してください。起点: {AppContext.BaseDirectory}");
    }

    private static CalibrationConfig LoadRealCalibration()
    {
        var json = File.ReadAllText(FindCalibrationJsonPath());
        return JsonSerializer.Deserialize<CalibrationConfig>(json, JsonOptions)
            ?? throw new InvalidOperationException("calibration.json のデシリアライズ結果が null です。");
    }

    /// <summary>実例 homography から逆写像 (px → 壁面m) を厳密対応点の DLT フィットで得る。</summary>
    private static Homography FitInverse(Homography forward)
    {
        // 壁面域に広がる非退化な 5 点を順写像し、(px → 壁面m) の対応点として逆をフィットする。
        // 可逆なホモグラフィの厳密対応点 ≥4 組からのフィットは厳密逆を与える。
        var samples = new[] { (0.0, 0.0), (6.0, 0.0), (6.0, 3.375), (0.0, 3.375), (3.0, 1.7) };
        var corr = new PointCorrespondence[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            var (x, y) = samples[i];
            var (u, v) = forward.Apply(x, y);
            corr[i] = new PointCorrespondence(u, v, x, y);
        }
        return Homography.Fit(corr);
    }

    [Fact]
    public void RealCalibration_ResidualRms_IsWithinDocumentedGate()
    {
        var cfg = LoadRealCalibration();

        // 較正合否ゲート: rms < 8px (docs/03 §3.8.1)。実例は 6.4
        Assert.InRange(cfg.ResidualRmsPx, 0.0, 8.0);
    }

    [Fact]
    public void RealCalibration_LoadsIntoCoordinateMapper_AndMapsFrontPoint()
    {
        var cfg = LoadRealCalibration();

        // mountEdge=bottom-center は対応取付 → LoadCalibration が成功すること
        var mapper = new CoordinateMapper(cfg);

        // 正面 r=3000mm: 壁面点はセンサー光学中心から距離 r (回転は距離を保存する)
        var wall = mapper.ToWall(new Cluster(
            RMm: 3000f, ThetaRad: 0f, Size: 3, SpreadMm: 40f, MeanDrMm: 1000f, MeanQ: 2500f));
        double heightMm = cfg.SensorPose.HeightM * 1000.0;
        double dist = Math.Sqrt(
            (double)wall.XMm * wall.XMm + (wall.YMm - heightMm) * (wall.YMm - heightMm));
        Assert.Equal(3000.0, dist, 0.5);

        var px = mapper.ToProjectorPx(wall);
        Assert.True(float.IsFinite(px.U), $"U が非有限: {px.U}");
        Assert.True(float.IsFinite(px.V), $"V が非有限: {px.V}");
    }

    [Fact]
    public void RealCalibration_ReferencePixels_MapToPlausibleWallRegionAndRoundTrip()
    {
        var cfg = LoadRealCalibration();
        var forward = new Homography(cfg.Homography);
        var inverse = FitInverse(forward);

        Assert.True(cfg.ReferencePoints.Length >= 4, "referencePoints は 4 点以上必要");
        foreach (var p in cfg.ReferencePoints)
        {
            // 参照ピクセルは投影キャンバス内 (妥当域)
            Assert.InRange(p.U, 0.0, cfg.Projector.Width);
            Assert.InRange(p.V, 0.0, cfg.Projector.Height);

            // homography の逆写像で参照ピクセル → 壁面[m]。壁面近傍の妥当域に入ること
            var (wx, wy) = inverse.Apply(p.U, p.V);
            Assert.InRange(wx, -8.0, 8.0);
            Assert.InRange(wy, -2.0, 6.0);

            // 往復 (px → 壁面m → px) が元の参照ピクセルへ戻ること (近傍で可逆)
            var (u2, v2) = forward.Apply(wx, wy);
            Assert.Equal(p.U, u2, 1e-3);
            Assert.Equal(p.V, v2, 1e-3);
        }
    }

    [Fact]
    public void RealCalibration_DltRefit_FromReferenceDerivedCorrespondences_ReproducesHomography()
    {
        var cfg = LoadRealCalibration();
        var forward = new Homography(cfg.Homography);
        var inverse = FitInverse(forward);

        // 参照ピクセル 4 点を逆写像した壁面点 → 参照ピクセル、の対応点で DLT を再フィット
        var corr = new PointCorrespondence[cfg.ReferencePoints.Length];
        for (int i = 0; i < cfg.ReferencePoints.Length; i++)
        {
            var p = cfg.ReferencePoints[i];
            var (wx, wy) = inverse.Apply(p.U, p.V);
            corr[i] = new PointCorrespondence(wx, wy, p.U, p.V);
        }

        var refit = Homography.Fit(corr);

        // 厳密対応点による再フィットは元の homography と同じ射影を与える (残差 ~0)
        Assert.True(refit.ResidualRms(corr) < 1e-3,
            $"再フィット残差が大きすぎます: {refit.ResidualRms(corr)} px");
        foreach (var (px, py) in new[] { (2.5, 1.5), (0.5, 3.0), (5.5, 0.5) })
        {
            var (eu, ev) = forward.Apply(px, py);
            var (au, av) = refit.Apply(px, py);
            Assert.Equal(eu, au, 1e-3);
            Assert.Equal(ev, av, 1e-3);
        }
    }

    [Fact]
    public void RealCalibration_ReferencePolarPoints_MapToPhysicallyPlausibleWallAndFinitePx()
    {
        var cfg = LoadRealCalibration();
        var mapper = new CoordinateMapper(cfg);
        double heightMm = cfg.SensorPose.HeightM * 1000.0;

        foreach (var p in cfg.ReferencePoints)
        {
            var wall = mapper.ToWall(new Cluster(
                RMm: (float)(p.R * 1000.0), ThetaRad: (float)p.Theta,
                Size: 3, SpreadMm: 40f, MeanDrMm: 1000f, MeanQ: 2500f));

            // 幾何自己整合: センサー光学中心からの距離が r と一致 (回転・平行移動は距離を保存)
            double dist = Math.Sqrt(
                (double)wall.XMm * wall.XMm + (wall.YMm - heightMm) * (wall.YMm - heightMm));
            Assert.Equal(p.R * 1000.0, dist, 1.0);

            // 物理妥当域: UST-10LX の測距レンジ (~10m) 内の壁面座標であること
            Assert.InRange(Math.Abs(wall.XMm), 0f, 10000f);
            Assert.InRange(wall.YMm, -10000f, 10000f);

            // 投影 px への写像が有限で桁が暴れないこと
            // (実例 config は合成サンプルのため参照 u/v との厳密一致は検証対象外。クラス冒頭コメント参照)
            var px = mapper.ToProjectorPx(wall);
            Assert.True(float.IsFinite(px.U) && float.IsFinite(px.V),
                $"写像結果が非有限: ({px.U}, {px.V})");
            Assert.InRange(Math.Abs(px.U), 0f, 20000f);
            Assert.InRange(Math.Abs(px.V), 0f, 20000f);
        }
    }
}
