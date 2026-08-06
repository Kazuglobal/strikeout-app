namespace StrikeOut.SensorService.Contracts;

/// <summary>UST-10LX (または模擬) からの走査取得。SCIP2.0 / 切断検知 / 指数バックオフ再接続 (docs/04 §4.3.1)。</summary>
public interface ISensorSource : IAsyncDisposable
{
    event Action<ScanFrame>? OnScan;
    SensorState State { get; }
    Task ConnectAsync(CancellationToken ct);
    Task ReleaseAsync();
}

/// <summary>学習済み背景距離プロファイルとの差分で「手前に現れた点」を抽出 (docs/03 §3.3.2, docs/10 §10.7)。</summary>
public interface IForegroundDetector
{
    bool IsLearned { get; }
    ForegroundPoints Extract(ScanFrame f);
    void Relearn(int frames);
}

/// <summary>近接点クラスタリング (DBSCAN 風)。最小点数は距離依存 near=2/far=1 (docs/10 §10.4)。</summary>
public interface IClusterer
{
    IReadOnlyList<Cluster> Cluster(ForegroundPoints p);
}

/// <summary>極座標 → 壁面mm → 投影ピクセル (ホモグラフィ H は壁面(m)→投影px。docs/04 §4.5 calibration.json)。</summary>
public interface ICoordinateMapper
{
    WallPointMm ToWall(Cluster c);
    ProjPx ToProjectorPx(WallPointMm w);
    void LoadCalibration(CalibrationConfig c);
}

/// <summary>
/// cell 算出 (targets.json + 半径基準帰属) → confidence 受理判定 → セル単位デバウンス (150ms) → HitEventOut 生成。
/// 帰属は「最近傍的中心から hitRadiusPx 円内」(docs/04 §4.6)。どの的にも入らなければ cell=-1。
/// </summary>
public interface IHitEmitter
{
    /// <param name="layoutId">"3x3" / "5x5" (/cmd/mode で B→A 通知)</param>
    /// <param name="targetSizePct">難易度による的サイズ倍率 (hitRadiusPx に比例適用)</param>
    void SetLayout(string layoutId, float targetSizePct);

    /// <returns>受理された命中。デバウンス/confidence 未達で破棄した場合は null。</returns>
    HitEventOut? Process(Cluster cluster, WallPointMm wall, ProjPx px, long tCaptureMs);
}

/// <summary>OSC 1.0/UDP 送信 (対応型タグ: i, h, f, s のみ。正典 = docs/10 §10.1)。</summary>
public interface IOscSender : IDisposable
{
    void Send(string address, params object[] args);
}

/// <summary>OSC 1.0/UDP 受信 (B→A の /cmd/*)。受信スレッドからイベント発火。</summary>
public interface IOscReceiver : IDisposable
{
    event Action<OscMessage>? OnMessage;
    void Start();
}
