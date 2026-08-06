// StrikeOut SensorService — エントリポイント (構成ルート)。
// パイプライン: ScipClient → ForegroundDetector → Clusterer → CoordinateMapper → HitEmitter → OSC /hit (:9100)
// 逆方向 (:9101): /mode, /bg/relearn, /calib/start, /ping (docs/10 §10.1 / docs/03 §3.9.1)
// Console 出力は本構成ルートのみ許可 (E2E が "SVC:" プレフィクス行をアサートする)。

using StrikeOut.SensorService.Clustering;
using StrikeOut.SensorService.Config;
using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.Detection;
using StrikeOut.SensorService.Diagnostics;
using StrikeOut.SensorService.HitEmit;
using StrikeOut.SensorService.Osc;
using StrikeOut.SensorService.SensorIO;
using StrikeOut.SensorService.Transform;

var configDir = ConfigLoader.ResolveConfigDirectory(ConfigLoader.ParseConfigArg(args));
var configs = ConfigLoader.LoadAll(configDir);

var logDir = ParseValueArg(args, "--log") ?? Path.Combine(AppContext.BaseDirectory, "logs");
Directory.CreateDirectory(logDir);
using var logger = new RollingFileLogger(Path.Combine(logDir, "sensorservice.log"), LogLevel.Info, maxSizeMb: 20);

Console.WriteLine($"SVC: start config={configDir} log={logDir}");
logger.Info($"起動: configDir={configDir}");

// --- パイプライン構成 (すべて構成注入・ハードコードなし) ---
var mapper = new CoordinateMapper(configs.Calibration);
var detector = new ForegroundDetector(configs.Sensor);
var clusterer = new Clusterer(configs.Sensor);
var emitter = new HitEmitter(
    configs.Targets,
    configs.Sensor.Hit,
    configs.Calibration.Projector.ActiveRegionPx);

using var oscTx = new OscUdpSender("127.0.0.1", configs.Network.Unity.ListenPort);
await using var sensor = new ScipClient(configs.Network.Sensor, log: m => logger.Info($"scip: {m}"));

using var tickSource = new ThreadingTickSource();
using var heartbeat = new HeartbeatService(
    oscTx,
    () => sensor.State,
    tickSource,
    interval: TimeSpan.FromMilliseconds(configs.Network.Heartbeat.IntervalMs),
    onSendError: ex => logger.Error("heartbeat 送信失敗", ex));

using var oscRx = new OscUdpReceiver(configs.Network.SensorService.ListenPort);

// ForegroundDetector / BackgroundModel はスレッド非対応で、Extract は走査スレッドから呼ばれる。
// /bg/relearn は OSC 受信スレッドから来るため、直接 Relearn を呼ぶと状態が壊れる。
// 要求だけを受け取り、実際の適用は次の走査フレーム処理の先頭 (同一スレッド) で行う。
var pendingRelearnFrames = 0;

// --- 走査フレーム → 命中イベント ---
sensor.OnScan += frame =>
{
    try
    {
        var relearn = Interlocked.Exchange(ref pendingRelearnFrames, 0);
        if (relearn > 0)
        {
            detector.Relearn(relearn);
            logger.Info($"背景再学習を適用: frames={relearn}");
        }

        var foreground = detector.Extract(frame);
        if (foreground.Points.Count == 0)
        {
            return;
        }

        foreach (var cluster in clusterer.Cluster(foreground))
        {
            var wall = mapper.ToWall(cluster);
            var px = mapper.ToProjectorPx(wall);
            var hit = emitter.Process(cluster, wall, px, frame.TMs);
            if (hit is null)
            {
                continue;
            }

            oscTx.Send(
                "/hit",
                hit.Seq, hit.TCaptureMs, hit.U, hit.V,
                hit.XWallMm, hit.YWallMm, hit.Cell, hit.ClusterSize, hit.Confidence);
            logger.Info($"hit seq={hit.Seq} cell={hit.Cell} u={hit.U} v={hit.V} conf={hit.Confidence:F2}");
            Console.WriteLine($"SVC: hit seq={hit.Seq} cell={hit.Cell} u={hit.U} v={hit.V} conf={hit.Confidence:F2}");
        }
    }
    catch (Exception ex)
    {
        // 1 フレームの失敗でパイプラインを止めない (次フレームで回復し得る)。
        logger.Error("走査フレーム処理に失敗", ex);
    }
};

// --- 逆方向コマンド (Unity → サービス) ---
oscRx.OnMessage += msg =>
{
    try
    {
        switch (msg.Address)
        {
            case "/mode":
                {
                    var layoutId = msg.Args.Count > 0 ? msg.Args[0] as string : null;
                    var sizePct = msg.Args.Count > 1 ? Convert.ToSingle(msg.Args[1]) : 1.0f;
                    if (layoutId is null)
                    {
                        logger.Warn("/mode: layoutId がありません");
                        return;
                    }
                    emitter.SetLayout(layoutId, sizePct);
                    logger.Info($"/mode layout={layoutId} sizePct={sizePct:F2}");
                    break;
                }
            case "/bg/relearn":
                {
                    var frames = msg.Args.Count > 0
                        ? Convert.ToInt32(msg.Args[0])
                        : configs.Sensor.Background.LearnFrames;
                    if (frames <= 0)
                    {
                        logger.Warn($"/bg/relearn: フレーム数が不正 ({frames})");
                        break;
                    }
                    // 走査スレッドへ受け渡す (直接 Relearn しない — 上記のスレッド安全性コメント参照)。
                    Interlocked.Exchange(ref pendingRelearnFrames, frames);
                    logger.Info($"/bg/relearn 受付 frames={frames} (次走査で適用)");
                    break;
                }
            case "/calib/start":
                {
                    // 較正ウィザードは Unity 側 (docs/04 §4.4)。サービス側は較正ファイルの再読込のみ担う。
                    var calib = ConfigLoader.LoadCalibration(configDir);
                    mapper.LoadCalibration(calib);
                    // activeRegionPx も較正で変わり得るため、セル判定側にも反映する
                    // (homography だけ更新するとセル境界が旧値のまま食い違う)。
                    emitter.SetActiveRegion(calib.Projector.ActiveRegionPx);
                    logger.Info("/calib/start: calibration.json を再読込 (homography + activeRegionPx)");
                    break;
                }
            case "/ping":
                logger.Debug("/ping");
                break;
            default:
                logger.Warn($"未知の OSC アドレス: {msg.Address}");
                break;
        }
    }
    catch (Exception ex)
    {
        logger.Error($"コマンド処理に失敗: {msg.Address}", ex);
    }
};
oscRx.OnError += ex => logger.Warn($"OSC 受信エラー: {ex.Message}");

// --- 起動と停止 (Ctrl+C / SIGTERM で既存環境へ影響を残さず解放する: BM解除+切断) ---
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

oscRx.Start();
heartbeat.Start();
Console.WriteLine($"SVC: osc tx=127.0.0.1:{configs.Network.Unity.ListenPort} rx=:{configs.Network.SensorService.ListenPort}");

try
{
    Console.WriteLine($"SVC: connecting sensor {configs.Network.Sensor.Host}:{configs.Network.Sensor.Port}");
    await sensor.ConnectAsync(cts.Token);
    Console.WriteLine("SVC: sensor streaming");
    logger.Info("センサー計測開始");
    await Task.Delay(Timeout.Infinite, cts.Token);
}
catch (OperationCanceledException)
{
    // 正常終了経路 (Ctrl+C)。
}
finally
{
    try
    {
        await sensor.ReleaseAsync();
    }
    catch (Exception ex)
    {
        logger.Error("センサー解放に失敗", ex);
    }
    logger.Info("停止");
    Console.WriteLine("SVC: shutdown");
}

return 0;

// --- ヘルパ ---
static string? ParseValueArg(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }
    return null;
}
