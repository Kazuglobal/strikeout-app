using System.Text.Json;
using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.HitEmit;
using StrikeOut.SensorService.SensorIO;

namespace StrikeOut.Simulator;

/// <summary>シナリオ入力の投球 1 件 (発生時刻 ms と壁面座標 mm)。JSON シナリオファイルの要素。</summary>
public sealed record ThrowRequest(long TimeMs, double XWallMm, double YWallMm);

/// <summary>セル解決済みの投球 1 件 (Cell はガター = -1 を含む。docs/10 §10.1 cell 規約)。</summary>
public sealed record BallThrow(long TimeMs, double XWallMm, double YWallMm, int Cell);

/// <summary>
/// UST-10LX 模擬用の投球シナリオ (E2E 用・決定的)。
/// 背景 = 平坦な壁プロファイル (走査面内の壁矩形境界までの距離をステップ毎に幾何計算。
/// docs/10 §10.7「背景は面内遠方境界または無反射」に整合)。
/// 投球イベント時刻に、該当壁座標へ φ50mm ボール相当のクラスタ (連続 2〜4 ステップ、
/// 壁面点より <see cref="BallStandoffMm"/> mm 手前の距離) を 2 フレーム (50 ms) だけ重畳する。
/// 時刻は <see cref="ComposeDistances"/> の引数で注入する — 実時計に依存しない。
/// <para>
/// 【座標系規約 — SensorService.Transform.CoordinateMapper の逆演算に厳密一致させる】
///   順方向 (mapper): x_wall = r·sin(θ − yaw), y_wall = r·cos(θ − yaw) + heightM·1000
///   逆方向 (本クラス): r = √(x² + (y − h)²), θ = atan2(x, y − h) + yaw
///   step ↔ θ: θ = (step − 540)·Δθ (Δθ = 0.25° = 2π/1440。正面 = step 540。
///   docs/03 §3.2.2 / ForegroundDetector と同一規約)。
/// </para>
/// 構築後イミュータブル。<see cref="ComposeDistances"/> は毎回新しい配列を返す (背景を変異しない)。
/// </summary>
public sealed class BallScenario
{
    /// <summary>既定シナリオの初投時刻 [ms]。背景学習 (sensor.json learnFrames=200 → 40Hz で 5 秒) の完了後に最初の投球が来るよう 6 秒とする。</summary>
    public const long FirstThrowMs = 6000;

    /// <summary>既定シナリオの投球間隔 [ms] (仕様: 1.5 秒間隔)。</summary>
    public const long ThrowIntervalMs = 1500;

    /// <summary>ボールが走査面に現れる時間 [ms] = 2 フレーム × 25 ms。</summary>
    public const long BallDwellMs = 50;

    /// <summary>ボール反射距離の壁面点からの手前オフセット [mm] (仕様 60〜80 の中央値・決定的に固定)。</summary>
    public const double BallStandoffMm = 70.0;

    /// <summary>config/sensor.json hit.gridOutlierRejectPx と同値 (セル解決用)。</summary>
    public const int DefaultGridOutlierRejectPx = 40;

    private const double BallDiameterMm = 50.0;           // 既存 φ5cm 塩ビ球 (RFP)
    private const int MinBallSteps = 2;
    private const int MaxBallSteps = 4;
    private const double MinValidRangeMm = 60.0;          // UST-10LX 最小測距
    private const int StepCount = ScipCodec.MaxStep + 1;  // 0..1080
    private const int FrontStep = 540;                    // 正面 (θ = 0)
    private const double StepAngleRad = 2.0 * Math.PI / 1440.0; // 0.25°

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly ushort[] _background;
    private readonly double _heightMm;
    private readonly double _yawRad;

    /// <summary>セル解決済みの投球列 (時刻昇順)。</summary>
    public IReadOnlyList<BallThrow> Throws { get; }

    /// <summary>背景距離プロファイル (step 0..1080)。0 = 無効測距 (壁矩形外)。</summary>
    public IReadOnlyList<ushort> Background { get; }

    /// <summary>シナリオ 1 周の長さ [ms] (--loop 時の折返し周期)。最終投球 + 1 投球間隔。</summary>
    public long DurationMs { get; }

    /// <summary>
    /// 既定キャリブレーション。値は config/calibration.json (version 4, createdAt 2026-08-08) の複製。
    /// 【根拠】Simulator は config ディレクトリへの実行時依存を持たない (E2E はビルド出力単体で起動する)
    /// ため同値をコードへ固定する。config/calibration.json を更新した場合は本値も追随させること
    /// (追随漏れは SensorService.Tests/Sim/CalibrationDriftTests が検出する)。
    /// <para>
    /// 導出 (壁面フレーム規約 docs/03 §3.2.3/§3.2.4 準拠): 原点 = センサー正面線×壁下辺、x+右 / y+上、
    /// 320 px/m 等方 (docs/05 §5.1 レターボックス)、有効表示帯 v∈[60,1140]。
    /// よって u = 960 + 320·x[m]、v = 1140 − 320·y[m] → H = [[320,0,960],[0,−320,1140],[0,0,1]]。
    /// h[1][1] は「y上向き壁面 → v下向きpx」のため必ず負になる。
    /// </para>
    /// </summary>
    public static CalibrationConfig DefaultCalibration => new(
        Version: 4,
        CreatedAt: "2026-08-08T00:00:00+09:00",
        Homography: new[]
        {
            new[] { 320.0, 0.0, 960.0 },
            new[] { 0.0, -320.0, 1140.0 },
            new[] { 0.0, 0.0, 1.0 },
        },
        SensorPose: new SensorPoseConfig("bottom-center", 0.10, 0.0),
        ReferencePoints: new[]
        {
            new ReferencePointConfig(96, 120, 4.1015, -0.71854),
            new ReferencePointConfig(1824, 120, 4.1015, 0.71854),
            new ReferencePointConfig(1824, 1080, 2.7014, 1.5384),
            new ReferencePointConfig(96, 1080, 2.7014, -1.5384),
        },
        ResidualRmsPx: 0.1,
        Projector: new ProjectorConfig(1920, 1200, new ActiveRegionConfig(0, 60, 1920, 1080), "epson-builtin"));

    /// <summary>既定 3×3 レイアウト。値は config/targets.json "3x3" の複製 (根拠は <see cref="DefaultCalibration"/> と同じ)。</summary>
    public static LayoutConfig Default3x3Layout => new(
        Cols: 3, Rows: 3, MarginPct: 0.08, GapPct: 0.04, Shape: "circle", HitRadiusPx: 130);

    /// <param name="throws">投球列 (順不同可。時刻昇順に整列して保持する)。</param>
    /// <param name="calibration">壁座標↔極座標・セル解決に使う較正 (null = <see cref="DefaultCalibration"/>)。</param>
    /// <param name="layout">セル解決用レイアウト (null = <see cref="Default3x3Layout"/>)。</param>
    /// <param name="gridOutlierRejectPx">有効表示帯からの外れ許容 [px] (config/sensor.json hit と同値既定)。</param>
    /// <exception cref="ArgumentException">較正/投球座標が不正 (センサー視野外・最小測距未満など)。</exception>
    /// <exception cref="NotSupportedException">mountEdge が bottom-* 以外 (CoordinateMapper と同制約)。</exception>
    public BallScenario(
        IReadOnlyList<ThrowRequest> throws,
        CalibrationConfig? calibration = null,
        LayoutConfig? layout = null,
        int gridOutlierRejectPx = DefaultGridOutlierRejectPx)
    {
        ArgumentNullException.ThrowIfNull(throws);
        var calib = calibration ?? DefaultCalibration;
        var lay = layout ?? Default3x3Layout;

        if (calib.SensorPose is null || calib.Projector?.ActiveRegionPx is null)
        {
            throw new ArgumentException("calibration に sensorPose / projector.activeRegionPx が必要です。", nameof(calibration));
        }
        if (!calib.SensorPose.MountEdge.StartsWith("bottom", StringComparison.Ordinal))
        {
            throw new NotSupportedException(
                $"mountEdge \"{calib.SensorPose.MountEdge}\" は未対応です (bottom-* のみ。CoordinateMapper と同制約)。");
        }

        _heightMm = calib.SensorPose.HeightM * 1000.0;
        _yawRad = calib.SensorPose.YawDeg * Math.PI / 180.0;

        double[,] forwardH = ToMatrix(calib.Homography);
        double[,] inverseH = Invert3x3(forwardH);
        var resolver = new CellResolver(lay, calib.Projector.ActiveRegionPx, gridOutlierRejectPx, targetSizePct: 1.0f);

        var ordered = throws.OrderBy(t => t.TimeMs).ToArray();
        var resolved = new BallThrow[ordered.Length];
        for (int i = 0; i < ordered.Length; i++)
        {
            ThrowRequest req = ordered[i];
            if (req.TimeMs < 0 || !double.IsFinite(req.XWallMm) || !double.IsFinite(req.YWallMm))
            {
                throw new ArgumentException(
                    $"投球 #{i} が不正です (timeMs={req.TimeMs}, x={req.XWallMm}, y={req.YWallMm})。", nameof(throws));
            }

            // 視野・測距範囲の検証 (注入時と同一の計算で先に落とす)
            var (rBallMm, firstStep, stepSpan) = ComputeBallSpan(req.XWallMm, req.YWallMm);
            if (rBallMm < MinValidRangeMm || firstStep < 0 || firstStep + stepSpan - 1 > ScipCodec.MaxStep)
            {
                throw new ArgumentException(
                    $"投球 #{i} ({req.XWallMm:F0}, {req.YWallMm:F0}) がセンサー視野/測距範囲外です " +
                    $"(rBall={rBallMm:F0}mm, steps={firstStep}..{firstStep + stepSpan - 1})。", nameof(throws));
            }

            resolved[i] = new BallThrow(req.TimeMs, req.XWallMm, req.YWallMm, ResolveCell(resolver, forwardH, req));
        }

        Throws = resolved;
        _background = BuildBackground(calib.Projector.ActiveRegionPx, inverseH, _heightMm, _yawRad);
        Background = Array.AsReadOnly(_background);
        DurationMs = (resolved.Length > 0 ? resolved[^1].TimeMs : 0) + ThrowIntervalMs;
    }

    /// <summary>
    /// 既定シナリオ "default": 3×3 の 9 セル中心へ 1.5 秒間隔で 1 投ずつ (cell 0→8 行優先順) + 最後にガター 1 投。
    /// <para>
    /// 【壁座標の根拠】セル中心の投影ピクセル (CellResolver の算出式 = SensorService と同一実装) を
    /// キャリブレーションのホモグラフィ逆写像 (px → 壁面 m) で壁座標へ戻した値を用いる。
    /// これにより SensorService 側の順写像 (ToWall → ToProjectorPx → CellResolver) が
    /// 正確に元のセル中心 px へ戻り、E2E で cell 0..8 が順に命中する。
    /// ガターはセル 0 とセル 4 の中心の中点 (最近傍中心から ≈323px > hitRadiusPx 130px → cell = -1)。
    /// </para>
    /// </summary>
    public static BallScenario CreateDefault(CalibrationConfig? calibration = null, LayoutConfig? layout = null)
    {
        var calib = calibration ?? DefaultCalibration;
        var lay = layout ?? Default3x3Layout;
        var resolver = new CellResolver(lay, calib.Projector.ActiveRegionPx, DefaultGridOutlierRejectPx, 1.0f);
        double[,] inverseH = Invert3x3(ToMatrix(calib.Homography));

        var requests = new List<ThrowRequest>(resolver.CellCount + 1);
        for (int cell = 0; cell < resolver.CellCount; cell++)
        {
            ProjPx c = resolver.CellCenters[cell];
            var (xM, yM) = ApplyHomography(inverseH, c.U, c.V);
            requests.Add(new ThrowRequest(FirstThrowMs + cell * ThrowIntervalMs, xM * 1000.0, yM * 1000.0));
        }

        ProjPx a = resolver.CellCenters[0];
        ProjPx b = resolver.CellCenters[4];
        var (gxM, gyM) = ApplyHomography(inverseH, (a.U + b.U) / 2.0, (a.V + b.V) / 2.0);
        requests.Add(new ThrowRequest(
            FirstThrowMs + resolver.CellCount * ThrowIntervalMs, gxM * 1000.0, gyM * 1000.0));

        return new BallScenario(requests, calib, lay);
    }

    /// <summary>
    /// シナリオファイル (JSON 配列: <c>[{ "timeMs": 6000, "xWallMm": 2995.0, "yWallMm": 1583.0 }, ...]</c>) を読む。
    /// </summary>
    /// <exception cref="InvalidDataException">ファイルが読めない・JSON 不正・空。</exception>
    public static BallScenario LoadFromFile(
        string path, CalibrationConfig? calibration = null, LayoutConfig? layout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new InvalidDataException($"シナリオファイルを読めません: {path}", ex);
        }

        List<ThrowRequest>? requests;
        try
        {
            requests = JsonSerializer.Deserialize<List<ThrowRequest>>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"シナリオ JSON の解析に失敗しました: {path}", ex);
        }

        if (requests is null || requests.Count == 0)
        {
            throw new InvalidDataException($"シナリオが空です: {path}");
        }

        try
        {
            return new BallScenario(requests, calibration, layout);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException($"シナリオ内容が不正です: {path} — {ex.Message}", ex);
        }
    }

    /// <summary>
    /// シナリオ時刻 timeMs の 1 走査分の距離列 (step 0..1080) を生成する。純関数的 — 内部状態を変異しない。
    /// アクティブな投球 (timeMs ∈ [TimeMs, TimeMs + 50ms)) のボールクラスタを背景へ重畳する。
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">timeMs が負。</exception>
    public ushort[] ComposeDistances(long timeMs)
    {
        if (timeMs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeMs), timeMs, "シナリオ時刻は 0 以上が必要です。");
        }

        var frame = (ushort[])_background.Clone();
        foreach (BallThrow t in Throws)
        {
            if (timeMs < t.TimeMs || timeMs >= t.TimeMs + BallDwellMs)
            {
                continue;
            }

            var (rBallMm, firstStep, stepSpan) = ComputeBallSpan(t.XWallMm, t.YWallMm);
            var r = (ushort)Math.Round(rBallMm);
            for (int step = firstStep; step < firstStep + stepSpan; step++)
            {
                // 0 (無効測距) のステップでもボールは実反射を返す。それ以外は近い方 (手前) を採用。
                if (frame[step] == 0 || r < frame[step])
                {
                    frame[step] = r;
                }
            }
        }

        return frame;
    }

    // ---- 幾何 (CoordinateMapper 逆演算) ----------------------------------

    /// <summary>壁面座標 → 極座標 (CoordinateMapper.ToWall の厳密な逆演算)。</summary>
    private (double RMm, double ThetaRad) WallToPolar(double xWallMm, double yWallMm)
    {
        double dx = xWallMm;
        double dy = yWallMm - _heightMm;
        double r = Math.Sqrt(dx * dx + dy * dy);
        double theta = Math.Atan2(dx, dy) + _yawRad;
        return (r, theta);
    }

    /// <summary>
    /// 投球のボール注入スパンを計算する。跨ぎステップ数は φ50mm 球が跨ぐビーム数
    /// n ≈ 50 / (r·Δθ) を [2, 4] にクランプ (docs/03 §3.7.1 の表と整合する決定的近似)。
    /// </summary>
    private (double RBallMm, int FirstStep, int StepSpan) ComputeBallSpan(double xWallMm, double yWallMm)
    {
        var (rMm, thetaRad) = WallToPolar(xWallMm, yWallMm);
        int centerStep = FrontStep + (int)Math.Round(thetaRad / StepAngleRad);
        int span = rMm <= 0.0
            ? MaxBallSteps
            : Math.Clamp((int)Math.Round(BallDiameterMm / (rMm * StepAngleRad)), MinBallSteps, MaxBallSteps);
        int firstStep = centerStep - (span - 1) / 2;
        return (rMm - BallStandoffMm, firstStep, span);
    }

    /// <summary>壁面座標 → 投影 px → セル番号 (SensorService と同一の CellResolver 実装で解決)。</summary>
    private static int ResolveCell(CellResolver resolver, double[,] forwardH, ThrowRequest req)
    {
        var (u, v) = ApplyHomography(forwardH, req.XWallMm / 1000.0, req.YWallMm / 1000.0);
        if (!double.IsFinite(u) || !double.IsFinite(v))
        {
            return CellResolver.GutterCell;
        }

        return resolver.Resolve(new ProjPx((float)u, (float)v)) ?? CellResolver.GutterCell;
    }

    /// <summary>
    /// 背景プロファイルを構築する。壁矩形 = 有効投影領域 4 隅のホモグラフィ逆写像の AABB。
    /// 各ステップの背景距離 = センサー原点 (0, heightMm) からビーム方向 (壁面フレーム角 φ = θ − yaw)
    /// に沿った壁矩形からの脱出距離 (面内遠方境界)。矩形と交わらない/最小測距未満は 0 (無効測距)。
    /// </summary>
    private static ushort[] BuildBackground(
        ActiveRegionConfig region, double[,] inverseH, double heightMm, double yawRad)
    {
        Span<double> us = stackalloc double[] { region.X, region.X + region.W, region.X + region.W, region.X };
        Span<double> vs = stackalloc double[] { region.Y, region.Y, region.Y + region.H, region.Y + region.H };
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        for (int i = 0; i < 4; i++)
        {
            var (xM, yM) = ApplyHomography(inverseH, us[i], vs[i]);
            minX = Math.Min(minX, xM * 1000.0);
            maxX = Math.Max(maxX, xM * 1000.0);
            minY = Math.Min(minY, yM * 1000.0);
            maxY = Math.Max(maxY, yM * 1000.0);
        }

        var background = new ushort[StepCount];
        for (int step = 0; step < StepCount; step++)
        {
            double phi = (step - FrontStep) * StepAngleRad - yawRad;
            double exit = RayExitAabb(0.0, heightMm, Math.Sin(phi), Math.Cos(phi), minX, maxX, minY, maxY);
            background[step] = exit >= MinValidRangeMm && exit <= ushort.MaxValue
                ? (ushort)Math.Round(exit)
                : (ushort)0;
        }

        return background;
    }

    /// <summary>原点 (ox, oy) から方向 (dx, dy) のレイが AABB を脱出する距離。交わらなければ NaN。</summary>
    private static double RayExitAabb(
        double ox, double oy, double dx, double dy,
        double minX, double maxX, double minY, double maxY)
    {
        double tEnter = double.NegativeInfinity;
        double tExit = double.PositiveInfinity;

        if (Math.Abs(dx) > 1e-12)
        {
            double t1 = (minX - ox) / dx;
            double t2 = (maxX - ox) / dx;
            tEnter = Math.Max(tEnter, Math.Min(t1, t2));
            tExit = Math.Min(tExit, Math.Max(t1, t2));
        }
        else if (ox < minX || ox > maxX)
        {
            return double.NaN;
        }

        if (Math.Abs(dy) > 1e-12)
        {
            double t1 = (minY - oy) / dy;
            double t2 = (maxY - oy) / dy;
            tEnter = Math.Max(tEnter, Math.Min(t1, t2));
            tExit = Math.Min(tExit, Math.Max(t1, t2));
        }
        else if (oy < minY || oy > maxY)
        {
            return double.NaN;
        }

        return double.IsInfinity(tExit) || tExit < 0.0 || tEnter > tExit ? double.NaN : tExit;
    }

    // ---- 3×3 行列ユーティリティ ------------------------------------------

    /// <summary>ホモグラフィ (jagged 3×3) を検証して行列へ変換する。</summary>
    private static double[,] ToMatrix(double[][] h)
    {
        if (h is not { Length: 3 } || h.Any(row => row is not { Length: 3 }))
        {
            throw new ArgumentException("homography は 3×3 が必要です。", nameof(h));
        }

        var m = new double[3, 3];
        for (int r = 0; r < 3; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                if (!double.IsFinite(h[r][c]))
                {
                    throw new ArgumentException($"homography[{r}][{c}] が有限値ではありません。", nameof(h));
                }

                m[r, c] = h[r][c];
            }
        }

        return m;
    }

    /// <summary>3×3 行列の逆行列 (余因子法)。特異なら例外。</summary>
    private static double[,] Invert3x3(double[,] m)
    {
        double det =
            m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
            - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
            + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
        if (Math.Abs(det) < 1e-12)
        {
            throw new ArgumentException("homography が特異です (逆写像を計算できません)。", nameof(m));
        }

        return new[,]
        {
            {
                (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) / det,
                (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) / det,
                (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) / det,
            },
            {
                (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) / det,
                (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) / det,
                (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) / det,
            },
            {
                (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) / det,
                (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) / det,
                (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) / det,
            },
        };
    }

    /// <summary>射影変換の適用: (a, b, 1) → 斉次除算後の 2 成分。</summary>
    private static (double X, double Y) ApplyHomography(double[,] m, double a, double b)
    {
        double x = m[0, 0] * a + m[0, 1] * b + m[0, 2];
        double y = m[1, 0] * a + m[1, 1] * b + m[1, 2];
        double w = m[2, 0] * a + m[2, 1] * b + m[2, 2];
        if (Math.Abs(w) < 1e-12)
        {
            throw new ArgumentException($"射影変換の斉次成分が 0 になりました (a={a}, b={b})。");
        }

        return (x / w, y / w);
    }
}
