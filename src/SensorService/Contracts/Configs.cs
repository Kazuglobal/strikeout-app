namespace StrikeOut.SensorService.Contracts;

// 設定レコード群。JSON スキーマの正典 = docs/04 §4.5 (network.json / sensor.json / targets.json / calibration.json)。
// 読込は camelCase (System.Text.Json JsonSerializerOptions で対応)。

public sealed record NetworkConfig(
    EndpointConfig Unity,
    EndpointConfig SensorService,
    SensorNetConfig Sensor,
    HeartbeatConfig Heartbeat,
    bool ExclusiveWithExistingPJM);

public sealed record EndpointConfig(int ListenPort, string Bind);

public sealed record SensorNetConfig(
    string Host,
    int Port,
    int ConnectTimeoutMs,
    int[] ReconnectBackoffMs,
    int ReconnectTargetMs);

public sealed record HeartbeatConfig(int IntervalMs, int LostMs, int DetectTargetMs);

public sealed record SensorTuningConfig(
    LightCurtainConfig LightCurtain,
    BackgroundConfig Background,
    ClusteringConfig Clustering,
    BallConfig Ball,
    HitConfig Hit);

public sealed record LightCurtainConfig(int OffsetFromWallMm, int[] AllowedRangeMm);

public sealed record BackgroundConfig(int LearnFrames, double UpdateRate, int RelearnOnIdleSec);

public sealed record ClusteringConfig(int EpsMm, MinPointsConfig MinPoints, int MaxSpreadMm);

public sealed record MinPointsConfig(int Near, int Far, double FarRangeM);

public sealed record BallConfig(int DiameterMm, int MaxClusterSize);

public sealed record HitConfig(int CellDebounceMs, double ConfidenceMin, int GridOutlierRejectPx);

public sealed record TargetsConfig(IReadOnlyDictionary<string, LayoutConfig> Layouts);

public sealed record LayoutConfig(
    int Cols,
    int Rows,
    double MarginPct,
    double GapPct,
    string Shape,
    int HitRadiusPx);

public sealed record CalibrationConfig(
    int Version,
    string CreatedAt,
    double[][] Homography,          // 3x3, 壁面(m) → 投影ピクセル
    SensorPoseConfig SensorPose,
    ReferencePointConfig[] ReferencePoints,
    double ResidualRmsPx,
    ProjectorConfig Projector);

public sealed record SensorPoseConfig(string MountEdge, double HeightM, double YawDeg);

public sealed record ReferencePointConfig(double U, double V, double R, double Theta);

public sealed record ProjectorConfig(int Width, int Height, ActiveRegionConfig ActiveRegionPx, string Geometry);

public sealed record ActiveRegionConfig(int X, int Y, int W, int H);
