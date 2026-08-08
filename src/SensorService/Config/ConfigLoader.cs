using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json;
using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.Config;

/// <summary>
/// 設定ロード失敗。「どのファイルのどのキーか」を <see cref="FileName"/> / <see cref="KeyPath"/> で保持する。
/// </summary>
public sealed class ConfigLoadException : Exception
{
    /// <summary>対象設定ファイル名 (例: "network.json")。</summary>
    public string FileName { get; }

    /// <summary>問題のキーパス (例: "unity.listenPort")。ファイル全体の問題は null。</summary>
    public string? KeyPath { get; }

    public ConfigLoadException(string fileName, string? keyPath, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        FileName = fileName;
        KeyPath = keyPath;
    }
}

/// <summary>
/// ロード済み設定一式。app.json は Contracts に AppConfig レコードが存在しないためロード対象外
/// (app.json は Unity 側の音量/キオスク設定が主。必要になれば Contracts への AppConfig 追加を親へ提案する)。
/// </summary>
public sealed record LoadedConfigs(
    NetworkConfig Network,
    SensorTuningConfig Sensor,
    TargetsConfig Targets,
    CalibrationConfig Calibration);

/// <summary>
/// 設定ディレクトリから network.json / sensor.json / targets.json / calibration.json を
/// System.Text.Json (camelCase) で Contracts のレコードへロードし、範囲検証を行う (docs/04 §4.5)。
/// 欠落ファイル・JSON 破損・必須キー欠落・範囲外の値は <see cref="ConfigLoadException"/> で報告する。
/// </summary>
public static class ConfigLoader
{
    public const string NetworkFileName = "network.json";
    public const string SensorFileName = "sensor.json";
    public const string TargetsFileName = "targets.json";
    public const string CalibrationFileName = "calibration.json";

    /// <summary>
    /// 共有 JsonSerializerOptions (camelCase)。STJ はオプションインスタンス毎にメタデータを
    /// キャッシュするため、全ロードで本インスタンスを再利用する。
    /// </summary>
    public static JsonSerializerOptions SerializerOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    // 必須トップレベルキー。bool 等の値型キーは欠落すると既定値へ化けて検出できないため、
    // デシリアライズ前に存在検査する (ネストされたキーは null 検査・範囲検証で捕捉)。
    private static readonly string[] NetworkRequiredKeys =
        ["unity", "sensorService", "sensor", "heartbeat", "exclusiveWithExistingPJM"];
    private static readonly string[] SensorRequiredKeys =
        ["lightCurtain", "background", "clustering", "ball", "hit"];
    private static readonly string[] TargetsRequiredKeys = ["layouts"];
    private static readonly string[] CalibrationRequiredKeys =
        ["version", "createdAt", "homography", "sensorPose", "referencePoints", "residualRmsPx", "projector"];

    // ---------------------------------------------------------------
    // 設定ディレクトリ決定 (docs/04 §4.5: 配布先 C:\ProgramData\StrikeOutPJM\config)
    // ---------------------------------------------------------------

    /// <summary>既定の全ユーザ共通設定ディレクトリ (Windows では C:\ProgramData\StrikeOutPJM\config)。</summary>
    public static string DefaultProgramDataConfigDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "StrikeOutPJM", "config");

    /// <summary>
    /// 設定ディレクトリの決定 (純粋関数・テスト可能)。優先順位:
    /// (1) --config 引数の値 (存在検査せず最優先で採用) →
    /// (2) ProgramData 配下 (存在する場合) →
    /// (3) 実行ファイル相対の config/。
    /// </summary>
    public static string ResolveConfigDirectory(
        string? configArg,
        Func<string, bool> directoryExists,
        string programDataConfigDir,
        string executableRelativeConfigDir)
    {
        ArgumentNullException.ThrowIfNull(directoryExists);
        ArgumentException.ThrowIfNullOrWhiteSpace(programDataConfigDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(executableRelativeConfigDir);

        if (!string.IsNullOrWhiteSpace(configArg)) return configArg.Trim();
        if (directoryExists(programDataConfigDir)) return programDataConfigDir;
        return executableRelativeConfigDir;
    }

    /// <summary>実環境向けの決定 (実ファイルシステム / AppContext.BaseDirectory を使用)。</summary>
    public static string ResolveConfigDirectory(string? configArg) =>
        ResolveConfigDirectory(
            configArg,
            Directory.Exists,
            DefaultProgramDataConfigDir,
            Path.Combine(AppContext.BaseDirectory, "config"));

    /// <summary>
    /// コマンドライン引数から --config の値を取り出す。"--config &lt;dir&gt;" と "--config=&lt;dir&gt;" の
    /// 両形式に対応。未指定なら null。値が無い場合は明確な例外。
    /// </summary>
    public static string? ParseConfigArg(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        for (int i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg == "--config")
            {
                if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]))
                    throw new ArgumentException("--config の直後にディレクトリパスが必要です。", nameof(args));
                return args[i + 1];
            }
            if (arg.StartsWith("--config=", StringComparison.Ordinal))
            {
                var value = arg["--config=".Length..];
                if (string.IsNullOrWhiteSpace(value))
                    throw new ArgumentException("--config= の値が空です。", nameof(args));
                return value;
            }
        }
        return null;
    }

    // ---------------------------------------------------------------
    // ロード API
    // ---------------------------------------------------------------

    /// <summary>4 ファイルすべてをロードし検証する。</summary>
    public static LoadedConfigs LoadAll(string configDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configDir);
        return new LoadedConfigs(
            LoadNetwork(configDir),
            LoadSensor(configDir),
            LoadTargets(configDir),
            LoadCalibration(configDir));
    }

    public static NetworkConfig LoadNetwork(string configDir) =>
        Validate(LoadFile<NetworkConfig>(configDir, NetworkFileName, NetworkRequiredKeys));

    public static SensorTuningConfig LoadSensor(string configDir) =>
        Validate(LoadFile<SensorTuningConfig>(configDir, SensorFileName, SensorRequiredKeys));

    public static TargetsConfig LoadTargets(string configDir) =>
        Validate(LoadFile<TargetsConfig>(configDir, TargetsFileName, TargetsRequiredKeys));

    public static CalibrationConfig LoadCalibration(string configDir) =>
        Validate(LoadFile<CalibrationConfig>(configDir, CalibrationFileName, CalibrationRequiredKeys));

    // ---------------------------------------------------------------
    // ファイル読み込み共通処理
    // ---------------------------------------------------------------

    private static T LoadFile<T>(string configDir, string fileName, string[] requiredTopLevelKeys)
        where T : class
    {
        var path = Path.Combine(configDir, fileName);
        if (!File.Exists(path))
            throw new ConfigLoadException(fileName, null, $"{fileName} が見つかりません: {path}");

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConfigLoadException(fileName, null, $"{fileName} の読み込みに失敗しました: {ex.Message}", ex);
        }

        try
        {
            using var doc = JsonDocument.Parse(text, DocumentOptions);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new ConfigLoadException(fileName, null, $"{fileName}: ルートは JSON オブジェクトでなければなりません。");

            foreach (var key in requiredTopLevelKeys)
            {
                if (!doc.RootElement.TryGetProperty(key, out _))
                    throw new ConfigLoadException(fileName, key, $"{fileName}: 必須キー '{key}' が欠落しています。");
            }

            var result = doc.RootElement.Deserialize<T>(SerializerOptions);
            if (result is null)
                throw new ConfigLoadException(fileName, null, $"{fileName}: 内容が空 (null) です。");
            return result;
        }
        catch (JsonException ex)
        {
            // 構文エラー (行番号あり) と型不一致 (Path = "$.sensor.port" 等) の双方をここで捕捉する
            throw new ConfigLoadException(
                fileName, ex.Path,
                $"{fileName}: JSON の解析に失敗しました (キー: {ex.Path ?? "?"}, 行: {ex.LineNumber?.ToString() ?? "?"}): {ex.Message}",
                ex);
        }
    }

    // ---------------------------------------------------------------
    // 検証 (範囲・必須値。値の正典 = docs/10 §10.4 / docs/04 §4.5)
    // ---------------------------------------------------------------

    private static NetworkConfig Validate(NetworkConfig c)
    {
        const string F = NetworkFileName;
        var unity = RequireObject(c.Unity, F, "unity");
        ValidateEndpoint(unity, F, "unity");
        var svc = RequireObject(c.SensorService, F, "sensorService");
        ValidateEndpoint(svc, F, "sensorService");
        if (unity.ListenPort == svc.ListenPort)
            Fail(F, "sensorService.listenPort", $"= {svc.ListenPort} が unity.listenPort と重複しています。");

        var sensor = RequireObject(c.Sensor, F, "sensor");
        RequireNonEmpty(sensor.Host, F, "sensor.host");
        RequirePort(sensor.Port, F, "sensor.port");
        RequirePositive(sensor.ConnectTimeoutMs, F, "sensor.connectTimeoutMs");
        var backoff = RequireObject(sensor.ReconnectBackoffMs, F, "sensor.reconnectBackoffMs");
        if (backoff.Length == 0)
            Fail(F, "sensor.reconnectBackoffMs", "が空配列です (1 要素以上必要)。");
        for (int i = 0; i < backoff.Length; i++)
            RequirePositive(backoff[i], F, $"sensor.reconnectBackoffMs[{i}]");
        RequirePositive(sensor.ReconnectTargetMs, F, "sensor.reconnectTargetMs");

        var hb = RequireObject(c.Heartbeat, F, "heartbeat");
        RequirePositive(hb.IntervalMs, F, "heartbeat.intervalMs");
        RequirePositive(hb.LostMs, F, "heartbeat.lostMs");
        if (hb.LostMs < hb.IntervalMs)
            Fail(F, "heartbeat.lostMs", $"= {hb.LostMs} は intervalMs (= {hb.IntervalMs}) 以上でなければなりません (常時ロスト判定になるため)。");
        RequirePositive(hb.DetectTargetMs, F, "heartbeat.detectTargetMs");
        return c;
    }

    private static void ValidateEndpoint(EndpointConfig e, string file, string keyPrefix)
    {
        RequirePort(e.ListenPort, file, $"{keyPrefix}.listenPort");
        RequireNonEmpty(e.Bind, file, $"{keyPrefix}.bind");
        if (!IPAddress.TryParse(e.Bind, out _))
            Fail(file, $"{keyPrefix}.bind", $"= '{e.Bind}' は IP アドレスとして解釈できません。");
    }

    private static SensorTuningConfig Validate(SensorTuningConfig c)
    {
        const string F = SensorFileName;
        var lc = RequireObject(c.LightCurtain, F, "lightCurtain");
        RequirePositive(lc.OffsetFromWallMm, F, "lightCurtain.offsetFromWallMm");
        var range = RequireObject(lc.AllowedRangeMm, F, "lightCurtain.allowedRangeMm");
        if (range.Length != 2)
            Fail(F, "lightCurtain.allowedRangeMm", $"は [min, max] の 2 要素が必要です (現在 {range.Length} 要素)。");
        RequirePositive(range[0], F, "lightCurtain.allowedRangeMm[0]");
        RequirePositive(range[1], F, "lightCurtain.allowedRangeMm[1]");
        if (range[0] > range[1])
            Fail(F, "lightCurtain.allowedRangeMm", $"は min <= max でなければなりません (現在 [{range[0]}, {range[1]}])。");

        var bg = RequireObject(c.Background, F, "background");
        RequirePositive(bg.LearnFrames, F, "background.learnFrames");
        // 許容域は ForegroundDetector と同一の [0, 1) に揃える (0 = EMA 無効)。
        // 従来は (0, 1] で食い違い、1.0 がロードを通過して検出器の起動時例外になっていた (docs/98 medium)。
        if (bg.UpdateRate is < 0 or >= 1)
            Fail(F, "background.updateRate", $"= {bg.UpdateRate} は [0, 1) の範囲でなければなりません (0 = EMA 無効)。");
        RequirePositive(bg.RelearnOnIdleSec, F, "background.relearnOnIdleSec");

        var cl = RequireObject(c.Clustering, F, "clustering");
        RequirePositive(cl.EpsMm, F, "clustering.epsMm");
        var mp = RequireObject(cl.MinPoints, F, "clustering.minPoints");
        RequirePositive(mp.Near, F, "clustering.minPoints.near");
        RequirePositive(mp.Far, F, "clustering.minPoints.far");
        if (mp.FarRangeM <= 0)
            Fail(F, "clustering.minPoints.farRangeM", $"= {mp.FarRangeM} は正の値でなければなりません。");
        RequirePositive(cl.MaxSpreadMm, F, "clustering.maxSpreadMm");

        var ball = RequireObject(c.Ball, F, "ball");
        RequirePositive(ball.DiameterMm, F, "ball.diameterMm");
        RequirePositive(ball.MaxClusterSize, F, "ball.maxClusterSize");

        var hit = RequireObject(c.Hit, F, "hit");
        RequireNonNegative(hit.CellDebounceMs, F, "hit.cellDebounceMs");
        if (hit.ConfidenceMin is < 0 or > 1)
            Fail(F, "hit.confidenceMin", $"= {hit.ConfidenceMin} は [0, 1] の範囲でなければなりません。");
        RequireNonNegative(hit.GridOutlierRejectPx, F, "hit.gridOutlierRejectPx");
        return c;
    }

    private static TargetsConfig Validate(TargetsConfig c)
    {
        const string F = TargetsFileName;
        var layouts = RequireObject(c.Layouts, F, "layouts");
        if (layouts.Count == 0)
            Fail(F, "layouts", "が空です (最低 1 レイアウト必要)。");
        foreach (var (name, value) in layouts)
        {
            var layout = RequireObject(value, F, $"layouts.{name}");
            RequirePositive(layout.Cols, F, $"layouts.{name}.cols");
            RequirePositive(layout.Rows, F, $"layouts.{name}.rows");
            if (layout.MarginPct is < 0 or >= 0.5)
                Fail(F, $"layouts.{name}.marginPct", $"= {layout.MarginPct} は 0 以上 0.5 未満でなければなりません。");
            if (layout.GapPct is < 0 or >= 0.5)
                Fail(F, $"layouts.{name}.gapPct", $"= {layout.GapPct} は 0 以上 0.5 未満でなければなりません。");
            RequireNonEmpty(layout.Shape, F, $"layouts.{name}.shape");
            RequirePositive(layout.HitRadiusPx, F, $"layouts.{name}.hitRadiusPx");
        }
        return c;
    }

    private static CalibrationConfig Validate(CalibrationConfig c)
    {
        const string F = CalibrationFileName;
        RequirePositive(c.Version, F, "version");
        RequireNonEmpty(c.CreatedAt, F, "createdAt");

        var h = RequireObject(c.Homography, F, "homography");
        if (h.Length != 3)
            Fail(F, "homography", $"は 3x3 行列でなければなりません (行数 {h.Length})。");
        for (int i = 0; i < 3; i++)
        {
            var row = RequireObject(h[i], F, $"homography[{i}]");
            if (row.Length != 3)
                Fail(F, $"homography[{i}]", $"は 3 要素でなければなりません (現在 {row.Length} 要素)。");
        }

        var pose = RequireObject(c.SensorPose, F, "sensorPose");
        RequireNonEmpty(pose.MountEdge, F, "sensorPose.mountEdge");
        if (pose.HeightM < 0)
            Fail(F, "sensorPose.heightM", $"= {pose.HeightM} は 0 以上でなければなりません。");

        var pts = RequireObject(c.ReferencePoints, F, "referencePoints");
        if (pts.Length < 4)
            Fail(F, "referencePoints", $"はホモグラフィ較正に 4 点以上必要です (現在 {pts.Length} 点)。");
        for (int i = 0; i < pts.Length; i++)
        {
            var p = RequireObject(pts[i], F, $"referencePoints[{i}]");
            if (p.R <= 0)
                Fail(F, $"referencePoints[{i}].r", $"= {p.R} は正の値 (m) でなければなりません。");
        }

        if (c.ResidualRmsPx < 0)
            Fail(F, "residualRmsPx", $"= {c.ResidualRmsPx} は 0 以上でなければなりません。");

        var proj = RequireObject(c.Projector, F, "projector");
        RequirePositive(proj.Width, F, "projector.width");
        RequirePositive(proj.Height, F, "projector.height");
        RequireNonEmpty(proj.Geometry, F, "projector.geometry");
        var ar = RequireObject(proj.ActiveRegionPx, F, "projector.activeRegionPx");
        RequireNonNegative(ar.X, F, "projector.activeRegionPx.x");
        RequireNonNegative(ar.Y, F, "projector.activeRegionPx.y");
        RequirePositive(ar.W, F, "projector.activeRegionPx.w");
        RequirePositive(ar.H, F, "projector.activeRegionPx.h");
        if (ar.X + ar.W > proj.Width)
            Fail(F, "projector.activeRegionPx.w", $"がプロジェクタ幅 {proj.Width} を超えています (x + w = {ar.X + ar.W})。");
        if (ar.Y + ar.H > proj.Height)
            Fail(F, "projector.activeRegionPx.h", $"がプロジェクタ高 {proj.Height} を超えています (y + h = {ar.Y + ar.H})。");
        return c;
    }

    // ---------------------------------------------------------------
    // 検証ヘルパー
    // ---------------------------------------------------------------

    [DoesNotReturn]
    private static void Fail(string file, string keyPath, string reason) =>
        throw new ConfigLoadException(file, keyPath, $"{file}: '{keyPath}' {reason}");

    /// <summary>参照型の必須キー。欠落 (null) なら明確な例外。</summary>
    private static T RequireObject<T>(T? value, string file, string keyPath) where T : class
    {
        if (value is null) Fail(file, keyPath, "は必須キーですが欠落しています (または null)。");
        return value;
    }

    private static void RequirePort(int value, string file, string keyPath)
    {
        if (value is < 1 or > 65535)
            Fail(file, keyPath, $"= {value} はポート範囲外です (1..65535)。キー欠落の可能性があります。");
    }

    private static void RequirePositive(int value, string file, string keyPath)
    {
        if (value < 1)
            Fail(file, keyPath, $"= {value} は正の値でなければなりません。キー欠落の可能性があります。");
    }

    private static void RequireNonNegative(int value, string file, string keyPath)
    {
        if (value < 0)
            Fail(file, keyPath, $"= {value} は 0 以上でなければなりません。");
    }

    private static void RequireNonEmpty(string? value, string file, string keyPath)
    {
        if (string.IsNullOrWhiteSpace(value))
            Fail(file, keyPath, "は必須キーですが欠落または空文字です。");
    }
}
