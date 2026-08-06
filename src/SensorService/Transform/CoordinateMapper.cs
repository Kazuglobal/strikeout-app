using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.Transform;

/// <summary>
/// 座標変換パイプライン (docs/03 §3.2): センサー極座標 → 壁面 2D 座標 [mm] → 投影ピクセル [px]。
///
/// 座標系規約 (Tests/Transform/CoordinateMapperTests.cs と同一の契約):
/// <list type="bullet">
/// <item>極座標: theta = 0 がセンサー正面 (下辺取付では壁面上方向 +y)、theta 正 = 壁正面視で右。</item>
/// <item>壁面フレーム: 「センサー正面線と壁下辺の交点」を原点、x+ 右 / y+ 上、単位 mm。</item>
/// <item>sensorPose.heightM: センサー光学中心の原点からの高さ [m] (y へ加算)。</item>
/// <item>sensorPose.yawDeg: 壁正面視で反時計回り正のセンサー回転 [deg]。</item>
/// <item>【単位契約】homography は「壁面メートル → 投影 px」。本クラスが mm → m 換算を担う。
/// ICD (/hit) の int mm 化は下流 (HitEmit) の責務。</item>
/// </list>
///
/// スレッド安全性: <see cref="LoadCalibration"/> は検証完了済みの不変状態オブジェクトへの
/// 参照差し替えのみを行うため、変換呼び出しと並行しても中間状態が観測されることはない。
/// </summary>
public sealed class CoordinateMapper : ICoordinateMapper
{
    /// <summary>較正済み状態 (不変)。差し替えは参照スワップのみ。</summary>
    private sealed record CalibrationState(
        Homography WallMetersToPx,
        double HeightMm,
        double YawCos,
        double YawSin);

    private volatile CalibrationState? _state;

    /// <summary>未較正のマッパーを生成する。変換前に <see cref="LoadCalibration"/> が必要。</summary>
    public CoordinateMapper()
    {
    }

    /// <summary>較正設定を読み込んだ状態でマッパーを生成する。</summary>
    /// <exception cref="ArgumentNullException">config が null。</exception>
    /// <exception cref="ArgumentException">homography が 3x3 でない等、設定値が不正。</exception>
    /// <exception cref="NotSupportedException">mountEdge が下辺取付 (bottom-*) 以外。</exception>
    public CoordinateMapper(CalibrationConfig config) => LoadCalibration(config);

    /// <summary>
    /// 較正設定を検証し、成功した場合のみ内部状態を不変オブジェクトの参照スワップで差し替える。
    /// 検証途中で失敗した場合、以前の状態は保持される (半更新は発生しない)。
    /// </summary>
    /// <exception cref="ArgumentNullException">c が null。</exception>
    /// <exception cref="ArgumentException">homography / sensorPose の欠落・不正 (非 3x3、非有限値)。</exception>
    /// <exception cref="NotSupportedException">
    /// mountEdge が "bottom" / "bottom-*" 以外。現行設計は下辺中央上向き取付が第一推奨
    /// (docs/03 §3.7.1) であり、他辺取付の座標変換は未対応。
    /// </exception>
    public void LoadCalibration(CalibrationConfig c)
    {
        ArgumentNullException.ThrowIfNull(c);

        var pose = c.SensorPose
            ?? throw new ArgumentException("calibration の sensorPose が欠落しています。", nameof(c));
        if (string.IsNullOrWhiteSpace(pose.MountEdge))
            throw new ArgumentException("calibration の sensorPose.mountEdge が欠落または空です。", nameof(c));
        if (pose.MountEdge != "bottom" && !pose.MountEdge.StartsWith("bottom-", StringComparison.Ordinal))
            throw new NotSupportedException(
                $"mountEdge '{pose.MountEdge}' は未対応です。現行設計は下辺取付 (bottom-*) のみ対応します (docs/03 §3.7.1)。");
        if (!double.IsFinite(pose.HeightM))
            throw new ArgumentException($"sensorPose.heightM が非有限値です: {pose.HeightM}", nameof(c));
        if (!double.IsFinite(pose.YawDeg))
            throw new ArgumentException($"sensorPose.yawDeg が非有限値です: {pose.YawDeg}", nameof(c));

        if (c.Homography is null)
            throw new ArgumentException("calibration の homography が欠落しています。", nameof(c));
        // 3x3 検証・非有限値検証・防御的コピーは Homography のコンストラクタが担う (ArgumentException)
        var homography = new Homography(c.Homography);

        double yawRad = pose.YawDeg * Math.PI / 180.0;
        var next = new CalibrationState(
            WallMetersToPx: homography,
            HeightMm: pose.HeightM * 1000.0,
            YawCos: Math.Cos(yawRad),
            YawSin: Math.Sin(yawRad));

        // すべての検証が完了した後に参照を差し替える (アトミック)
        _state = next;
    }

    /// <summary>
    /// クラスタ重心の極座標 (RMm, ThetaRad) を壁面 2D 座標 [mm] へ変換する。
    /// スキャン面は壁と平行のため面内 2D 回転 + 高さオフセットで完結する。
    /// </summary>
    /// <exception cref="ArgumentNullException">c が null。</exception>
    /// <exception cref="InvalidOperationException">較正が未ロード。</exception>
    /// <exception cref="ArgumentOutOfRangeException">RMm が負または非有限 / ThetaRad が非有限。</exception>
    public WallPointMm ToWall(Cluster c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var state = RequireState();

        if (!float.IsFinite(c.RMm) || c.RMm < 0f)
            throw new ArgumentOutOfRangeException(
                nameof(c), c.RMm, "クラスタの測距値 RMm は 0 以上の有限値でなければなりません。");
        if (!float.IsFinite(c.ThetaRad))
            throw new ArgumentOutOfRangeException(
                nameof(c), c.ThetaRad, "クラスタの角度 ThetaRad は有限値でなければなりません。");

        // センサーローカル直交: theta=0 が正面 (+y 上)、theta 正 = 右 (+x)
        double xs = c.RMm * Math.Sin(c.ThetaRad);
        double ys = c.RMm * Math.Cos(c.ThetaRad);

        // yaw (壁正面視 CCW 正) の 2D 回転 + 取付高さの y オフセット
        double xw = xs * state.YawCos - ys * state.YawSin;
        double yw = xs * state.YawSin + ys * state.YawCos + state.HeightMm;

        return new WallPointMm((float)xw, (float)yw);
    }

    /// <summary>
    /// 壁面 2D 座標 [mm] を投影ピクセルへ変換する。
    /// 【単位契約】内部で mm → m 換算してからホモグラフィ (壁面 m → px) を適用する。
    /// </summary>
    /// <exception cref="InvalidOperationException">較正が未ロード / 射影の w が 0 近傍。</exception>
    /// <exception cref="ArgumentException">壁面座標が非有限値。</exception>
    public ProjPx ToProjectorPx(WallPointMm w)
    {
        var state = RequireState();

        if (!float.IsFinite(w.XMm) || !float.IsFinite(w.YMm))
            throw new ArgumentException($"壁面座標が非有限値です: ({w.XMm}, {w.YMm})", nameof(w));

        var (u, v) = state.WallMetersToPx.Apply(w.XMm / 1000.0, w.YMm / 1000.0);
        return new ProjPx((float)u, (float)v);
    }

    private CalibrationState RequireState() =>
        _state ?? throw new InvalidOperationException(
            "較正が未ロードです。先に LoadCalibration(CalibrationConfig) を呼び出してください。");
}
