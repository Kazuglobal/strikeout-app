namespace StrikeOut.SensorService.Contracts;

/// <summary>センサ状態 (ICD /heartbeat sensor_state と 1:1。正典 = docs/10 §10.1)</summary>
public enum SensorState
{
    Disconnected = 0,
    Connecting = 1,
    Streaming = 2,
    Error = 3,
}

/// <summary>
/// 1走査分の測距フレーム (docs/04 §4.3.1)。
/// TMs は OS 起動後ミリ秒 (Environment.TickCount64 = GetTickCount64 相当。正典 = docs/10 §10.1 時刻契約)。
/// IntensityQ は ME (強度付き測距) 取得時のみ非 null。
/// </summary>
public sealed record ScanFrame(
    long TMs,
    int StartStep,
    int EndStep,
    ushort[] DistanceMm,
    ushort[]? IntensityQ = null);

public readonly record struct PolarPoint(float RMm, float ThetaRad);

/// <summary>背景差分後の前景点。DrMm = 背景との差分量、Q = 反射強度 (ME 未使用時は 0)。</summary>
public readonly record struct ForegroundPoint(int Step, float RMm, float ThetaRad, float DrMm, float Q);

public sealed record ForegroundPoints(long TMs, IReadOnlyList<ForegroundPoint> Points);

/// <summary>
/// 点群クラスタ (docs/04 §4.3.1)。重心の極座標・点数・広がりに加え、
/// confidence 合成 (docs/10 §10.1 引数9) 用の平均差分量・平均強度を保持する。
/// </summary>
public sealed record Cluster(
    float RMm,
    float ThetaRad,
    int Size,
    float SpreadMm,
    float MeanDrMm,
    float MeanQ);

public readonly record struct WallPointMm(float XMm, float YMm);

public readonly record struct ProjPx(float U, float V);

/// <summary>
/// /hit 送出ペイロード。正典 = docs/10 §10.1 の 9 引数 (順序・型・単位固定)。
/// OSC 型: i,h,i,i,i,i,i,i,f。playerId は持たない (docs/10 §10.3)。
/// </summary>
public sealed record HitEventOut(
    int Seq,
    long TCaptureMs,
    int U,
    int V,
    int XWallMm,
    int YWallMm,
    int Cell,
    int ClusterSize,
    float Confidence);

/// <summary>受信 OSC メッセージ (アドレス + 型タグ順の引数列)。</summary>
public sealed record OscMessage(string Address, IReadOnlyList<object> Args);
