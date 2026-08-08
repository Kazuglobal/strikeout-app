using StrikeOut.SensorService.Config;
using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.Transform;
using StrikeOut.Simulator;
using Xunit;

namespace StrikeOut.SensorService.Tests.Sim;

/// <summary>
/// 較正データの「物理妥当性」と「複製ドリフト」の回帰テスト。
/// <para>
/// 敵対的レビュー (docs/98_implementation_review.md) で確定した2欠陥の再発防止:
/// (1) 出荷既定の calibration.json が壁面フレーム規約と上下反転していた (h[1][1] の符号が正)。
/// (2) Simulator.DefaultCalibration が config の手写し複製のため、片方だけ更新するとズレて
///     E2E が「自分で作った答え合わせ」のまま気づけない。
/// </para>
/// </summary>
public sealed class CalibrationDriftTests
{
    /// <summary>リポジトリの config/calibration.json を上方探索でロードする (実ファイルが検証対象)。</summary>
    private static CalibrationConfig LoadRepoCalibration()
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 12 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir, "config", "calibration.json");
            if (File.Exists(candidate))
                return ConfigLoader.LoadCalibration(Path.Combine(dir, "config"));
            dir = Path.GetDirectoryName(dir);
        }
        throw new FileNotFoundException("config/calibration.json がリポジトリ上方に見つかりません (テスト実行位置を確認)。");
    }

    // ---------------------------------------------------------------
    // 物理妥当性 (壁面フレーム規約 docs/03 §3.2.3/§3.2.4)
    // ---------------------------------------------------------------

    [Fact]
    public void RepoCalibration_VerticalAxis_IsInverted()
    {
        var calib = LoadRepoCalibration();

        // 壁面は y+ 上向き、投影 px は v+ 下向き。したがって h[1][1] は必ず負 (docs/03 §3.2.4: v = v0 − s·y_wall)。
        // これが正だと「高い所に当てると画面下段が反応する」上下反転になる。
        Assert.True(calib.Homography[1][1] < 0,
            $"h[1][1] = {calib.Homography[1][1]} — 壁面 y上向き→px v下向きのため負でなければならない (上下反転)");
        Assert.True(calib.Homography[0][0] > 0,
            $"h[0][0] = {calib.Homography[0][0]} — 壁面 x右向き→px u右向きのため正でなければならない (左右反転)");
    }

    [Fact]
    public void RepoCalibration_ReferencePoints_ReprojectWithinAcceptanceGate()
    {
        var calib = LoadRepoCalibration();
        var mapper = new CoordinateMapper(calib);

        // referencePoints の (r,θ) を実装の順変換 (ToWall → ToProjectorPx) に通し、
        // 申告 (u,v) との実残差を計算する。合否ゲートは docs/03 §3.8.1 の rms < 8px。
        // (旧データはここで残差 ~1288px を出しながら「6.4px」と申告していた)
        double sumSq = 0;
        foreach (var p in calib.ReferencePoints)
        {
            var wall = mapper.ToWall(new Cluster(
                RMm: (float)(p.R * 1000.0), ThetaRad: (float)p.Theta,
                Size: 3, SpreadMm: 5f, MeanDrMm: 70f, MeanQ: 0f));
            var px = mapper.ToProjectorPx(wall);
            double du = px.U - p.U;
            double dv = px.V - p.V;
            sumSq += du * du + dv * dv;
        }
        double rms = Math.Sqrt(sumSq / (2 * calib.ReferencePoints.Length));

        Assert.True(rms < 8.0,
            $"参照点の実再投影残差 RMS = {rms:F1}px (合否ゲート 8px, docs/03 §3.8.1)。" +
            "申告値 residualRmsPx ではなく実計算値で判定している。");
        // 申告値も実残差と桁が合っていること (自己矛盾の検出)
        Assert.True(Math.Abs(calib.ResidualRmsPx - rms) < 8.0,
            $"申告 residualRmsPx={calib.ResidualRmsPx} と実残差 {rms:F1}px が乖離 (自己矛盾した較正ファイル)");
    }

    [Fact]
    public void RepoCalibration_BottomCenterMount_MapsWallOriginNearHorizontalCenter()
    {
        var calib = LoadRepoCalibration();
        var mapper = new CoordinateMapper(calib);

        // bottom-center 取付 (sensorPose) なら、センサー正面 (θ=0) の壁点は投影の水平中央近傍に写る。
        // 旧データはこれが u≈40px (左端) に写り、壁の左半分が判定域外に落ちていた。
        var wall = mapper.ToWall(new Cluster(RMm: 2000f, ThetaRad: 0f, Size: 3, SpreadMm: 5f, MeanDrMm: 70f, MeanQ: 0f));
        var px = mapper.ToProjectorPx(wall);

        Assert.InRange(px.U, 760f, 1160f);   // 中央 960 ± 200px (較正誤差の許容込み)
    }

    // ---------------------------------------------------------------
    // 複製ドリフト検出 (config/calibration.json ⇔ Simulator.DefaultCalibration)
    // ---------------------------------------------------------------

    [Fact]
    public void SimulatorDefaultCalibration_MatchesRepoConfig()
    {
        var repo = LoadRepoCalibration();
        var sim = BallScenario.DefaultCalibration;

        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                Assert.True(Math.Abs(repo.Homography[r][c] - sim.Homography[r][c]) < 1e-9,
                    $"homography[{r}][{c}] が config ({repo.Homography[r][c]}) と Simulator 複製 ({sim.Homography[r][c]}) で不一致。" +
                    "config/calibration.json を更新したら BallScenario.DefaultCalibration も追随させること。");

        Assert.Equal(repo.SensorPose.MountEdge, sim.SensorPose.MountEdge);
        Assert.Equal(repo.SensorPose.HeightM, sim.SensorPose.HeightM, 9);
        Assert.Equal(repo.SensorPose.YawDeg, sim.SensorPose.YawDeg, 9);
        Assert.Equal(repo.Projector.ActiveRegionPx.X, sim.Projector.ActiveRegionPx.X);
        Assert.Equal(repo.Projector.ActiveRegionPx.Y, sim.Projector.ActiveRegionPx.Y);
        Assert.Equal(repo.Projector.ActiveRegionPx.W, sim.Projector.ActiveRegionPx.W);
        Assert.Equal(repo.Projector.ActiveRegionPx.H, sim.Projector.ActiveRegionPx.H);
    }

    // ---------------------------------------------------------------
    // E2E トートロジー対策の単体版: 物理方向の検証
    // ---------------------------------------------------------------

    [Fact]
    public void DefaultScenario_ThrowCoordinates_FollowPhysicalDirections()
    {
        // 既定シナリオの投球壁座標そのものに物理方向を要求する。
        // Simulator は「同一ホモグラフィの逆写像」で投球を作るため、往復一致 (E2Eの10/10) は
        // H の正しさを証明しない。ここでは H に依存しない物理的事実だけを検証する:
        //   - 画面上段のセル (0,1,2) は壁の高い位置 (y 大)
        //   - 画面左のセル (0) は壁の左 (x 小)、右のセル (2) は壁の右 (x 大)
        //   - 中央列 (1,4,7) は bottom-center センサーの正面近傍 (|x| 小)
        var scenario = BallScenario.CreateDefault();

        var byCell = scenario.Throws
            .Where(t => t.Cell >= 0)
            .GroupBy(t => t.Cell)
            .ToDictionary(g => g.Key, g => g.First());

        Assert.True(byCell[0].YWallMm > byCell[6].YWallMm,
            $"画面上段 cell0 (y={byCell[0].YWallMm}mm) は下段 cell6 (y={byCell[6].YWallMm}mm) より壁の高い位置のはず (上下反転検出)");
        Assert.True(byCell[2].YWallMm > byCell[8].YWallMm, "cell2 は cell8 より高いはず (上下反転検出)");
        Assert.True(byCell[0].XWallMm < byCell[2].XWallMm,
            $"画面左 cell0 (x={byCell[0].XWallMm}mm) は右 cell2 (x={byCell[2].XWallMm}mm) より壁の左のはず (左右反転検出)");
        Assert.True(Math.Abs(byCell[1].XWallMm) < 500,
            $"中央列 cell1 (x={byCell[1].XWallMm}mm) は bottom-center センサー正面近傍のはず (原点ズレ検出)");
    }
}
