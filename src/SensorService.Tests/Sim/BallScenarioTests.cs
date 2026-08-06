using System.Globalization;
using StrikeOut.Simulator;
using Xunit;

namespace StrikeOut.SensorService.Tests.Sim;

/// <summary>
/// BallScenario (UST-10LX 模擬シナリオ) のテスト。
/// 既定較正 (yaw=0°, heightM=0.10 — config/calibration.json と同値) を前提に、
/// 注入点の (r, θ) を CoordinateMapper と同一規約 (θ=0 が正面 = step 540、x = r·sinθ,
/// y = r·cosθ + 100mm) で壁座標へ逆変換して検証する。
/// </summary>
public class BallScenarioTests
{
    private const double StepAngleRad = 2.0 * Math.PI / 1440.0; // 0.25°
    private const int FrontStep = 540;
    private const double HeightMm = 100.0; // DefaultCalibration.SensorPose.HeightM × 1000

    /// <summary>極座標 → 壁面mm (SensorService.Transform.CoordinateMapper の順方向と同一規約)。</summary>
    private static (double X, double Y) PolarToWall(int step, double rMm)
    {
        double theta = (step - FrontStep) * StepAngleRad;
        return (rMm * Math.Sin(theta), rMm * Math.Cos(theta) + HeightMm);
    }

    /// <summary>時刻 t のフレームで背景と異なるステップ番号の一覧。</summary>
    private static List<int> DiffSteps(BallScenario s, long t)
    {
        ushort[] frame = s.ComposeDistances(t);
        var diff = new List<int>();
        for (int i = 0; i < frame.Length; i++)
        {
            if (frame[i] != s.Background[i])
            {
                diff.Add(i);
            }
        }

        return diff;
    }

    // ---- 既定シナリオの構成 ----------------------------------------------

    [Fact]
    public void Default_HasTenThrows_NineCellsRowMajorThenGutter()
    {
        var scenario = BallScenario.CreateDefault();

        Assert.Equal(10, scenario.Throws.Count);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, -1 }, scenario.Throws.Select(t => t.Cell));
    }

    [Fact]
    public void Default_ThrowTimes_StartAt6sWith1500msIntervals()
    {
        var scenario = BallScenario.CreateDefault();

        for (int i = 0; i < scenario.Throws.Count; i++)
        {
            Assert.Equal(BallScenario.FirstThrowMs + i * BallScenario.ThrowIntervalMs, scenario.Throws[i].TimeMs);
        }
    }

    [Fact]
    public void Default_DurationMs_IsLastThrowPlusOneInterval()
    {
        var scenario = BallScenario.CreateDefault();

        Assert.Equal(scenario.Throws[^1].TimeMs + BallScenario.ThrowIntervalMs, scenario.DurationMs);
    }

    // ---- フレーム合成 (背景のみ / ボール注入) ----------------------------

    [Fact]
    public void ComposeDistances_OutsideThrowWindows_EqualsBackground()
    {
        var scenario = BallScenario.CreateDefault();
        long first = scenario.Throws[0].TimeMs;

        // 投球前・投球窓 (50ms = 2 フレーム) 経過直後は背景のみ
        ushort[] background = scenario.Background.ToArray();
        Assert.Equal(background, scenario.ComposeDistances(0));
        Assert.Equal(background, scenario.ComposeDistances(first - 25));
        Assert.Equal(background, scenario.ComposeDistances(first + BallScenario.BallDwellMs));
    }

    [Fact]
    public void ComposeDistances_DuringThrow_InjectsConsecutiveClusterInFrontOfWall()
    {
        var scenario = BallScenario.CreateDefault();

        foreach (BallThrow t in scenario.Throws)
        {
            // 2 フレーム (t, t+25ms) の両方に載る
            foreach (long time in new[] { t.TimeMs, t.TimeMs + 25 })
            {
                List<int> steps = DiffSteps(scenario, time);
                ushort[] frame = scenario.ComposeDistances(time);

                Assert.InRange(steps.Count, 2, 4); // φ50mm 球 ≒ 連続 2〜4 ステップ
                for (int i = 1; i < steps.Count; i++)
                {
                    Assert.Equal(steps[i - 1] + 1, steps[i]); // 連続ステップ
                }

                foreach (int step in steps)
                {
                    Assert.True(frame[step] < scenario.Background[step],
                        $"step {step}: 注入距離 {frame[step]} は背景 {scenario.Background[step]} より手前のはず");
                }
            }
        }
    }

    [Fact]
    public void InjectedPoints_InverseMapToExpectedWallCoordinates()
    {
        var scenario = BallScenario.CreateDefault();

        foreach (BallThrow t in scenario.Throws)
        {
            ushort[] frame = scenario.ComposeDistances(t.TimeMs);
            List<int> steps = DiffSteps(scenario, t.TimeMs);
            Assert.NotEmpty(steps);

            // 注入点は壁面点より BallStandoffMm 手前 → 逆変換時に標準オフセットを戻して重心を取る
            double sumX = 0, sumY = 0;
            foreach (int step in steps)
            {
                (double x, double y) = PolarToWall(step, frame[step] + BallScenario.BallStandoffMm);
                sumX += x;
                sumY += y;
            }

            double cx = sumX / steps.Count;
            double cy = sumY / steps.Count;

            // 許容誤差: ステップ量子化 (中心丸め ≤0.5 step + 偶数スパン非対称 0.5 step ≒ 最遠 r で計 ~24mm)
            Assert.InRange(cx, t.XWallMm - 40.0, t.XWallMm + 40.0);
            Assert.InRange(cy, t.YWallMm - 40.0, t.YWallMm + 40.0);
        }
    }

    [Fact]
    public void ComposeDistances_IsDeterministicAndDoesNotMutateBackground()
    {
        var scenario = BallScenario.CreateDefault();
        ushort[] backgroundSnapshot = scenario.Background.ToArray();
        long t = scenario.Throws[0].TimeMs;

        ushort[] a = scenario.ComposeDistances(t);
        ushort[] b = scenario.ComposeDistances(t);

        Assert.NotSame(a, b);            // 毎回新しい配列 (呼び出し側の変更が波及しない)
        Assert.Equal(a, b);              // 同時刻 → 同内容 (決定的)
        Assert.Equal(backgroundSnapshot, scenario.Background.ToArray()); // 背景は不変
    }

    [Fact]
    public void ComposeDistances_NegativeTime_Throws()
    {
        var scenario = BallScenario.CreateDefault();

        Assert.Throws<ArgumentOutOfRangeException>(() => scenario.ComposeDistances(-1));
    }

    // ---- 構築時検証 ------------------------------------------------------

    [Fact]
    public void Constructor_ThrowBehindSensor_OutOfFieldOfView_Throws()
    {
        // 真後ろ (θ = 180° → step 1260 > 1080) は UST-10LX の 270° 視野外
        var behind = new ThrowRequest(0, 0.0, -3000.0);

        Assert.Throws<ArgumentException>(() => new BallScenario(new[] { behind }));
    }

    [Fact]
    public void Constructor_ThrowAtSensorOrigin_BelowMinRange_Throws()
    {
        // センサー光学中心 (0, 100mm) 直上 → r ≈ 0 < 最小測距 60mm
        var atOrigin = new ThrowRequest(0, 0.0, HeightMm);

        Assert.Throws<ArgumentException>(() => new BallScenario(new[] { atOrigin }));
    }

    [Fact]
    public void Constructor_NegativeThrowTime_Throws()
    {
        BallThrow valid = BallScenario.CreateDefault().Throws[4];
        var negative = new ThrowRequest(-1, valid.XWallMm, valid.YWallMm);

        Assert.Throws<ArgumentException>(() => new BallScenario(new[] { negative }));
    }

    // ---- シナリオファイル読込 --------------------------------------------

    [Fact]
    public void LoadFromFile_ParsesSortsByTime_AndResolvesCells()
    {
        IReadOnlyList<BallThrow> defaults = BallScenario.CreateDefault().Throws;
        BallThrow cell0 = defaults[0];
        BallThrow cell4 = defaults[4];

        // 時刻を逆順に書いたファイル → 読込後は時刻昇順に整列される
        string json = string.Create(CultureInfo.InvariantCulture,
            $"[{{\"timeMs\":3000,\"xWallMm\":{cell4.XWallMm:R},\"yWallMm\":{cell4.YWallMm:R}}}," +
            $"{{\"timeMs\":1000,\"xWallMm\":{cell0.XWallMm:R},\"yWallMm\":{cell0.YWallMm:R}}}]");
        string path = Path.Combine(Path.GetTempPath(), $"strikeout-sim-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try
        {
            var scenario = BallScenario.LoadFromFile(path);

            Assert.Equal(2, scenario.Throws.Count);
            Assert.Equal(1000, scenario.Throws[0].TimeMs);
            Assert.Equal(0, scenario.Throws[0].Cell);
            Assert.Equal(3000, scenario.Throws[1].TimeMs);
            Assert.Equal(4, scenario.Throws[1].Cell);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadFromFile_InvalidJson_ThrowsInvalidData()
    {
        string path = Path.Combine(Path.GetTempPath(), $"strikeout-sim-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "これは JSON ではない");
        try
        {
            Assert.Throws<InvalidDataException>(() => BallScenario.LoadFromFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadFromFile_MissingFile_ThrowsInvalidData()
    {
        string path = Path.Combine(Path.GetTempPath(), $"strikeout-sim-missing-{Guid.NewGuid():N}.json");

        Assert.Throws<InvalidDataException>(() => BallScenario.LoadFromFile(path));
    }

    [Fact]
    public void LoadFromFile_EmptyArray_ThrowsInvalidData()
    {
        string path = Path.Combine(Path.GetTempPath(), $"strikeout-sim-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "[]");
        try
        {
            Assert.Throws<InvalidDataException>(() => BallScenario.LoadFromFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
