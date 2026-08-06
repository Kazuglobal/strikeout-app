#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using StrikeOut.Core;

namespace StrikeOut.Config
{
    /// <summary>
    /// 設定エラー。「どのファイルのどのキーか」を必ず含める契約 (検証ゲート)。
    /// </summary>
    public sealed class ConfigException : Exception
    {
        public string FileLabel { get; }
        public string Key { get; }

        public ConfigException(string fileLabel, string key, string message, Exception? inner = null)
            : base($"設定エラー [{fileLabel}] キー '{key}': {message}", inner)
        {
            FileLabel = fileLabel;
            Key = key;
        }
    }

    // ================= network.json (単一の真実源, docs/10 §10.1) =================

    /// <summary>OSC 受信エンドポイント。欠落は -1 のままにして検証で明示的に落とす。</summary>
    public sealed class OscEndpointConfig
    {
        public int ListenPort { get; }
        public string Bind { get; }

        [JsonConstructor]
        public OscEndpointConfig(int? listenPort, string? bind)
        {
            ListenPort = listenPort ?? -1;
            Bind = bind ?? "127.0.0.1";
        }
    }

    /// <summary>UST-10LX 接続設定 (既存 LAN のセンサは時分割共有・既存維持)。</summary>
    public sealed class LidarSensorConfig
    {
        public string Host { get; }
        public int Port { get; }
        public int ConnectTimeoutMs { get; }
        public IReadOnlyList<int> ReconnectBackoffMs { get; }
        public int ReconnectTargetMs { get; }

        [JsonConstructor]
        public LidarSensorConfig(string? host, int? port, int? connectTimeoutMs,
                                 int[]? reconnectBackoffMs, int? reconnectTargetMs)
        {
            Host = host ?? "";
            Port = port ?? -1;
            ConnectTimeoutMs = connectTimeoutMs ?? 3000;
            ReconnectBackoffMs = Array.AsReadOnly(reconnectBackoffMs ?? new[] { 500, 1000, 2000, 5000 });
            ReconnectTargetMs = reconnectTargetMs ?? 5000;
        }
    }

    /// <summary>ハートビート契約 (喪失閾値の正典 = 1500ms, docs/10 §10.4)。</summary>
    public sealed class HeartbeatConfig
    {
        public int IntervalMs { get; }
        public int LostMs { get; }
        public int DetectTargetMs { get; }

        [JsonConstructor]
        public HeartbeatConfig(int? intervalMs, int? lostMs, int? detectTargetMs)
        {
            IntervalMs = intervalMs ?? 1000;
            LostMs = lostMs ?? 1500;
            DetectTargetMs = detectTargetMs ?? 1500;
        }
    }

    /// <summary>network.json 全体 (ポート 9100/9101 の正典はこのファイルの値)。</summary>
    public sealed class NetworkConfig
    {
        public OscEndpointConfig Unity { get; }
        public OscEndpointConfig SensorService { get; }
        public LidarSensorConfig Sensor { get; }
        public HeartbeatConfig Heartbeat { get; }
        public bool ExclusiveWithExistingPJM { get; }

        [JsonConstructor]
        public NetworkConfig(OscEndpointConfig? unity, OscEndpointConfig? sensorService,
                             LidarSensorConfig? sensor, HeartbeatConfig? heartbeat,
                             bool? exclusiveWithExistingPJM)
        {
            Unity = unity ?? new OscEndpointConfig(null, null);
            SensorService = sensorService ?? new OscEndpointConfig(null, null);
            Sensor = sensor ?? new LidarSensorConfig(null, null, null, null, null);
            Heartbeat = heartbeat ?? new HeartbeatConfig(null, null, null);
            ExclusiveWithExistingPJM = exclusiveWithExistingPJM ?? true;
        }
    }

    // ================= targets.json =================

    /// <summary>的レイアウト定義 (3x3 / 5x5)。</summary>
    public sealed class TargetLayoutDef
    {
        public int Cols { get; }
        public int Rows { get; }
        public float MarginPct { get; }
        public float GapPct { get; }
        public string Shape { get; }
        public float HitRadiusPx { get; }

        [JsonConstructor]
        public TargetLayoutDef(int? cols, int? rows, float? marginPct, float? gapPct,
                               string? shape, float? hitRadiusPx)
        {
            Cols = cols ?? -1;
            Rows = rows ?? -1;
            MarginPct = marginPct ?? -1f;
            GapPct = gapPct ?? -1f;
            Shape = shape ?? "circle";
            HitRadiusPx = hitRadiusPx ?? -1f;
        }
    }

    /// <summary>targets.json 全体。</summary>
    public sealed class TargetsConfig
    {
        public IReadOnlyDictionary<string, TargetLayoutDef> Layouts { get; }

        [JsonConstructor]
        public TargetsConfig(Dictionary<string, TargetLayoutDef>? layouts)
        {
            Layouts = layouts ?? new Dictionary<string, TargetLayoutDef>();
        }
    }

    // ================= calibration.json =================

    /// <summary>投影の有効表示領域 (レターボックス, docs/10 §10.2)。</summary>
    public sealed class ActiveRegionRect
    {
        public int X { get; }
        public int Y { get; }
        public int W { get; }
        public int H { get; }

        [JsonConstructor]
        public ActiveRegionRect(int? x, int? y, int? w, int? h)
        {
            X = x ?? 0;
            Y = y ?? 0;
            W = w ?? -1;
            H = h ?? -1;
        }
    }

    /// <summary>プロジェクタ情報 (ネイティブ 1920×1200, EPSON 内蔵幾何補正)。</summary>
    public sealed class ProjectorCalib
    {
        public int Width { get; }
        public int Height { get; }
        public ActiveRegionRect ActiveRegionPx { get; }
        public string Geometry { get; }

        [JsonConstructor]
        public ProjectorCalib(int? width, int? height, ActiveRegionRect? activeRegionPx, string? geometry)
        {
            Width = width ?? -1;
            Height = height ?? -1;
            ActiveRegionPx = activeRegionPx ?? new ActiveRegionRect(null, null, null, null);
            Geometry = geometry ?? "epson-builtin";
        }
    }

    /// <summary>センサ据付ポーズ (参考情報)。</summary>
    public sealed class SensorPoseCalib
    {
        public string MountEdge { get; }
        public float HeightM { get; }
        public float YawDeg { get; }

        [JsonConstructor]
        public SensorPoseCalib(string? mountEdge, float? heightM, float? yawDeg)
        {
            MountEdge = mountEdge ?? "";
            HeightM = heightM ?? 0f;
            YawDeg = yawDeg ?? 0f;
        }
    }

    /// <summary>較正参照点 (投影px ↔ 極座標)。</summary>
    public sealed class CalibReferencePoint
    {
        public int U { get; }
        public int V { get; }
        public double R { get; }
        public double Theta { get; }

        [JsonConstructor]
        public CalibReferencePoint(int? u, int? v, double? r, double? theta)
        {
            U = u ?? 0;
            V = v ?? 0;
            R = r ?? 0;
            Theta = theta ?? 0;
        }
    }

    /// <summary>calibration.json 全体 (ホモグラフィ 3×3 と有効表示領域が必須)。</summary>
    public sealed class CalibrationConfig
    {
        public int Version { get; }
        public string CreatedAt { get; }
        public IReadOnlyList<IReadOnlyList<double>> Homography { get; }
        public SensorPoseCalib? SensorPose { get; }
        public IReadOnlyList<CalibReferencePoint> ReferencePoints { get; }
        public float ResidualRmsPx { get; }
        public ProjectorCalib Projector { get; }

        [JsonConstructor]
        public CalibrationConfig(int? version, string? createdAt, double[][]? homography,
                                 SensorPoseCalib? sensorPose, CalibReferencePoint[]? referencePoints,
                                 float? residualRmsPx, ProjectorCalib? projector)
        {
            Version = version ?? 0;
            CreatedAt = createdAt ?? "";
            Homography = homography ?? Array.Empty<double[]>();
            SensorPose = sensorPose;
            ReferencePoints = Array.AsReadOnly(referencePoints ?? Array.Empty<CalibReferencePoint>());
            ResidualRmsPx = residualRmsPx ?? -1f;
            Projector = projector ?? new ProjectorCalib(null, null, null, null);
        }
    }

    // ================= modes.yaml (型付け) =================

    /// <summary>難易度別の的サイズ倍率表 (Hard の正典 = 0.70×)。</summary>
    public sealed class DifficultySizeTable
    {
        public float Easy { get; }
        public float Normal { get; }
        public float Hard { get; }

        public DifficultySizeTable(float easy, float normal, float hard)
        {
            Easy = easy;
            Normal = normal;
            Hard = hard;
        }

        public float For(Difficulty d) => d switch
        {
            Difficulty.Easy => Easy,
            Difficulty.Hard => Hard,
            _ => Normal,
        };
    }

    /// <summary>1モード分の不変定義 (modes.yaml の1要素)。未指定の項目は null / 空リスト。</summary>
    public sealed class ModeDef
    {
        public int Id { get; }
        public string Name { get; }
        public bool IsMultiplayer { get; }
        public string Layout { get; }
        public int? ThrowLimit { get; }
        public float? TargetSizePct { get; }
        public string? Win { get; }
        public DifficultySizeTable? Difficulty { get; }
        public string? Sequence { get; }
        public string? ScoreBy { get; }
        public int? TimeLimitSec { get; }
        public int? ScorePerHit { get; }
        public IReadOnlyList<string> RevealLayers { get; }
        public string? SkinId { get; }

        public GameModeId ModeId => (GameModeId)Id;

        public ModeDef(int id, string name, bool isMultiplayer, string layout,
                       int? throwLimit, float? targetSizePct, string? win,
                       DifficultySizeTable? difficulty, string? sequence, string? scoreBy,
                       int? timeLimitSec, int? scorePerHit,
                       IReadOnlyList<string>? revealLayers, string? skinId)
        {
            Id = id;
            Name = name;
            IsMultiplayer = isMultiplayer;
            Layout = layout;
            ThrowLimit = throwLimit;
            TargetSizePct = targetSizePct;
            Win = win;
            Difficulty = difficulty;
            Sequence = sequence;
            ScoreBy = scoreBy;
            TimeLimitSec = timeLimitSec;
            ScorePerHit = scorePerHit;
            RevealLayers = revealLayers ?? Array.Empty<string>();
            SkinId = skinId;
        }
    }

    /// <summary>modes.yaml 全体 (5モードの正典定義, RFP 4-(1)〜(5))。</summary>
    public sealed class ModesConfig
    {
        public IReadOnlyList<ModeDef> Modes { get; }

        public ModesConfig(IReadOnlyList<ModeDef> modes)
        {
            Modes = modes ?? throw new ArgumentNullException(nameof(modes));
        }

        public ModeDef Get(GameModeId id) =>
            Modes.FirstOrDefault(m => m.Id == (int)id)
            ?? throw new KeyNotFoundException($"モード {id} が modes.yaml にありません");
    }

    // ================= サービス本体 =================

    /// <summary>
    /// 設定一式のロード器。探索順:
    ///   1. コマンドライン --config &lt;dir&gt; (最優先)
    ///   2. C:\ProgramData\StrikeOutPJM\config (存在すれば)
    ///   3. StreamingAssets/StrikeOut (同梱既定)
    /// ファイルは上位ディレクトリから個別に解決する (上位に存在するファイルだけが上書きされる)。
    /// ロード後の値は全て不変。Unity API 非依存 (EditMode テスト可能)。
    /// </summary>
    public sealed class ConfigService
    {
        public const string SettingsFileName = "settings.json";
        public const string NetworkFileName = "network.json";
        public const string TargetsFileName = "targets.json";
        public const string CalibrationFileName = "calibration.json";
        public const string ModesFileName = "modes.yaml";

        /// <summary>既定の外部設定ディレクトリ (StrikeOut 専用領域。既存PJM環境には触れない)。</summary>
        public const string DefaultProgramDataDir = @"C:\ProgramData\StrikeOutPJM\config";

        /// <summary>StreamingAssets 配下の同梱既定サブディレクトリ名。</summary>
        public const string StreamingAssetsSubDir = "StrikeOut";

        public IReadOnlyList<string> SearchDirs { get; }
        public SettingsData Settings { get; }
        public NetworkConfig Network { get; }
        public TargetsConfig Targets { get; }
        public CalibrationConfig Calibration { get; }
        public ModesConfig Modes { get; }
        public MessageCatalog Messages { get; }

        private ConfigService(IReadOnlyList<string> searchDirs, SettingsData settings, NetworkConfig network,
                              TargetsConfig targets, CalibrationConfig calibration, ModesConfig modes,
                              MessageCatalog messages)
        {
            SearchDirs = searchDirs;
            Settings = settings;
            Network = network;
            Targets = targets;
            Calibration = calibration;
            Modes = modes;
            Messages = messages;
        }

        // ---- 探索順 ----

        /// <summary>
        /// 探索ディレクトリを優先順に解決する。--config 指定が存在しないパスならエラー。
        /// dirExists はテスト注入用 (省略時は実ファイルシステム)。
        /// </summary>
        public static IReadOnlyList<string> ResolveSearchDirs(IReadOnlyList<string>? commandLineArgs,
                                                              string programDataDir, string streamingAssetsDir,
                                                              Func<string, bool>? dirExists = null)
        {
            dirExists ??= Directory.Exists;
            var dirs = new List<string>();
            var cli = FindCliConfigDir(commandLineArgs);
            if (cli != null)
            {
                if (!dirExists(cli))
                    throw new ConfigException("(起動引数)", "--config", $"指定ディレクトリが存在しません: {cli}");
                dirs.Add(cli);
            }
            if (!string.IsNullOrEmpty(programDataDir) && dirExists(programDataDir)) dirs.Add(programDataDir);
            if (!string.IsNullOrEmpty(streamingAssetsDir)) dirs.Add(streamingAssetsDir);
            if (dirs.Count == 0)
                throw new ConfigException("(探索)", "(ディレクトリ)", "設定ディレクトリが1つも見つかりません");
            return dirs;
        }

        private static string? FindCliConfigDir(IReadOnlyList<string>? args)
        {
            if (args == null) return null;
            for (var i = 0; i < args.Count; i++)
            {
                if (args[i] == "--config" && i + 1 < args.Count) return args[i + 1];
                if (args[i].StartsWith("--config=", StringComparison.Ordinal))
                    return args[i].Substring("--config=".Length);
            }
            return null;
        }

        // ---- ロード ----

        public static ConfigService Load(string configDir, Action<string>? warn = null) =>
            Load(new[] { configDir }, warn);

        /// <summary>探索ディレクトリ列から設定一式をロードし検証する。</summary>
        public static ConfigService Load(IReadOnlyList<string> searchDirs, Action<string>? warn = null)
        {
            if (searchDirs == null || searchDirs.Count == 0)
                throw new ArgumentException("探索ディレクトリが空です", nameof(searchDirs));
            var dirs = searchDirs.ToArray();

            // settings.json のみ「ファイル自体の欠落」を既定値で許容する (既定値内蔵の契約)
            var settingsPath = FindFile(dirs, SettingsFileName);
            var settings = settingsPath == null
                ? SettingsData.Default
                : ParseSettings(ReadText(settingsPath), settingsPath);

            var networkPath = RequireFile(dirs, NetworkFileName);
            var network = ParseNetwork(ReadText(networkPath), networkPath);

            var targetsPath = RequireFile(dirs, TargetsFileName);
            var targets = ParseTargets(ReadText(targetsPath), targetsPath);

            var calibrationPath = RequireFile(dirs, CalibrationFileName);
            var calibration = ParseCalibration(ReadText(calibrationPath), calibrationPath);

            var modesPath = RequireFile(dirs, ModesFileName);
            var modes = ParseModes(ReadText(modesPath), modesPath);
            CrossValidateModeLayouts(modes, targets, modesPath);

            var messages = LoadMessages(dirs, settings.Language, warn);
            return new ConfigService(dirs, settings, network, targets, calibration, modes, messages);
        }

        private static MessageCatalog LoadMessages(IReadOnlyList<string> dirs, string language, Action<string>? warn)
        {
            var fileName = $"messages.{language}.json";
            var path = FindFile(dirs, fileName) ?? FindFile(dirs, $"messages.{MessageCatalog.DefaultLanguage}.json");
            if (path == null)
                throw new ConfigException(fileName, "(ファイル)",
                    $"探索ディレクトリに存在しません: {string.Join("; ", dirs)}");
            return MessageCatalog.FromJson(ReadText(path), language, path, warn);
        }

        private static string? FindFile(IReadOnlyList<string> dirs, string fileName) =>
            dirs.Select(d => Path.Combine(d, fileName)).FirstOrDefault(File.Exists);

        private static string RequireFile(IReadOnlyList<string> dirs, string fileName) =>
            FindFile(dirs, fileName)
            ?? throw new ConfigException(fileName, "(ファイル)",
                $"探索ディレクトリに存在しません: {string.Join("; ", dirs)}");

        private static string ReadText(string path)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw new ConfigException(path, "(読込)", ex.Message, ex);
            }
        }

        // ---- パース (テストから直接呼べる公開 API) ----

        public static SettingsData ParseSettings(string json, string fileLabel = SettingsFileName)
        {
            var data = Deserialize<SettingsData>(json, fileLabel) ?? SettingsData.Default;
            ValidateSettings(data, fileLabel);
            return data;
        }

        public static NetworkConfig ParseNetwork(string json, string fileLabel = NetworkFileName)
        {
            var data = Deserialize<NetworkConfig>(json, fileLabel)
                       ?? throw new ConfigException(fileLabel, "(ルート)", "network.json が空 (null) です");
            ValidateNetwork(data, fileLabel);
            return data;
        }

        public static TargetsConfig ParseTargets(string json, string fileLabel = TargetsFileName)
        {
            var data = Deserialize<TargetsConfig>(json, fileLabel)
                       ?? throw new ConfigException(fileLabel, "(ルート)", "targets.json が空 (null) です");
            ValidateTargets(data, fileLabel);
            return data;
        }

        public static CalibrationConfig ParseCalibration(string json, string fileLabel = CalibrationFileName)
        {
            var data = Deserialize<CalibrationConfig>(json, fileLabel)
                       ?? throw new ConfigException(fileLabel, "(ルート)", "calibration.json が空 (null) です");
            ValidateCalibration(data, fileLabel);
            return data;
        }

        public static ModesConfig ParseModes(string yamlText, string fileLabel = ModesFileName)
        {
            YamlNode root;
            try
            {
                root = MiniYaml.Parse(yamlText);
            }
            catch (MiniYamlException ex)
            {
                throw new ConfigException(fileLabel, $"(YAML構文 行{ex.LineNo})", ex.Message, ex);
            }
            var modes = ReadModes(root, fileLabel);
            ValidateModes(modes, fileLabel);
            return new ModesConfig(modes);
        }

        private static T? Deserialize<T>(string json, string fileLabel) where T : class
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            try
            {
                return JsonConvert.DeserializeObject<T>(json);
            }
            catch (JsonException ex)
            {
                throw new ConfigException(fileLabel, "(JSON構文)", ex.Message, ex);
            }
        }

        // ---- 検証 (どのファイルのどのキーかを必ず明示) ----

        private static void Check(bool ok, string file, string key, string message)
        {
            if (!ok) throw new ConfigException(file, key, message);
        }

        private static void ValidateSettings(SettingsData s, string file)
        {
            Check(!string.IsNullOrWhiteSpace(s.Language), file, "language", "言語コードが空です");
            Check(InRange(s.Audio.Master, 0, 100), file, "audio.master", $"0–100 の範囲外です: {s.Audio.Master}");
            Check(InRange(s.Audio.Bgm, 0, 100), file, "audio.bgm", $"0–100 の範囲外です: {s.Audio.Bgm}");
            Check(InRange(s.Audio.Se, 0, 100), file, "audio.se", $"0–100 の範囲外です: {s.Audio.Se}");
            Check(s.Attract.ModeSelectIdleSec >= 1, file, "attract.modeSelectIdleSec", $"1 以上が必要です: {s.Attract.ModeSelectIdleSec}");
            Check(s.Attract.ResultIdleSec >= 1, file, "attract.resultIdleSec", $"1 以上が必要です: {s.Attract.ResultIdleSec}");
            Check(s.Attract.PlayRetireSec >= 1, file, "attract.playRetireSec", $"1 以上が必要です: {s.Attract.PlayRetireSec}");
            Check(s.Input.ConfidenceThreshold >= 0f && s.Input.ConfidenceThreshold <= 1f,
                file, "input.confidenceThreshold", $"0–1 の範囲外です: {s.Input.ConfidenceThreshold}");
            Check(InRange(s.Input.MaxSimultaneousHits, 1, 64), file, "input.maxSimultaneousHits", $"1–64 の範囲外です: {s.Input.MaxSimultaneousHits}");
            Check(InRange(s.Input.CellCooldownMs, 0, 5000), file, "input.cellCooldownMs", $"0–5000 の範囲外です: {s.Input.CellCooldownMs}");
            Check(s.Input.HitRadiusPx >= 1, file, "input.hitRadiusPx", $"1 以上が必要です: {s.Input.HitRadiusPx}");
            ValidateModeSettings(s.Modes, file);
            var r = s.Result.RankThresholds;
            Check(r.S >= r.A && r.A >= r.B && r.B >= r.C, file, "result.rankThresholds",
                $"S ≥ A ≥ B ≥ C が必要です: S={r.S}, A={r.A}, B={r.B}, C={r.C}");
        }

        private static void ValidateModeSettings(ModesSettings m, string file)
        {
            Check(m.Basic.BallCount >= 1, file, "modes.basic.ballCount", $"1 以上が必要です: {m.Basic.BallCount}");
            Check(DifficultyModeSettings.TryParseLevel(m.Difficulty.DefaultLevel, out _),
                file, "modes.difficulty.default", $"Easy/Normal/Hard のいずれかが必要です: '{m.Difficulty.DefaultLevel}'");
            Check(m.Difficulty.HardTargetScale > 0f && m.Difficulty.HardTargetScale <= 2f,
                file, "modes.difficulty.hardTargetScale", $"0 より大きく 2 以下が必要です: {m.Difficulty.HardTargetScale}");
            Check(m.Designated.PromptCount >= 1, file, "modes.designated.promptCount", $"1 以上が必要です: {m.Designated.PromptCount}");
            Check(m.Designated.PromptTimeoutSec >= 0, file, "modes.designated.promptTimeoutSec", $"0 以上 (0=off) が必要です: {m.Designated.PromptTimeoutSec}");
            Check(m.TimeAttack.TimeLimit >= 1, file, "modes.timeAttack.timeLimit", $"1 以上が必要です: {m.TimeAttack.TimeLimit}");
            Check(m.TimeAttack.RespawnDelay >= 0f, file, "modes.timeAttack.respawnDelay", $"0 以上が必要です: {m.TimeAttack.RespawnDelay}");
            Check(m.TimeAttack.BonusTargetRate >= 0f && m.TimeAttack.BonusTargetRate <= 1f,
                file, "modes.timeAttack.bonusTargetRate", $"0–1 の範囲外です: {m.TimeAttack.BonusTargetRate}");
            Check(m.TimeAttack.TimeBonusRate >= 0f && m.TimeAttack.TimeBonusRate <= 1f,
                file, "modes.timeAttack.timeBonusRate", $"0–1 の範囲外です: {m.TimeAttack.TimeBonusRate}");
            Check(m.Reveal.Mode == "endless" || m.Reveal.Mode == "timed",
                file, "modes.reveal.mode", $"endless/timed のいずれかが必要です: '{m.Reveal.Mode}'");
            Check(m.Reveal.TimeLimit >= 1, file, "modes.reveal.timeLimit", $"1 以上が必要です: {m.Reveal.TimeLimit}");
            Check(!string.IsNullOrWhiteSpace(m.Reveal.Grid), file, "modes.reveal.grid", "グリッド名が空です");
            Check(m.Reveal.Sets.Count >= 1, file, "modes.reveal.sets", "隠しイラスト素材キーが1つも定義されていません");
        }

        private static void ValidateNetwork(NetworkConfig n, string file)
        {
            Check(IsPort(n.Unity.ListenPort), file, "unity.listenPort", $"1–65535 のポート番号が必要です: {n.Unity.ListenPort}");
            Check(!string.IsNullOrWhiteSpace(n.Unity.Bind), file, "unity.bind", "バインドアドレスが空です");
            Check(IsPort(n.SensorService.ListenPort), file, "sensorService.listenPort", $"1–65535 のポート番号が必要です: {n.SensorService.ListenPort}");
            Check(!string.IsNullOrWhiteSpace(n.SensorService.Bind), file, "sensorService.bind", "バインドアドレスが空です");
            Check(n.Unity.ListenPort != n.SensorService.ListenPort, file, "sensorService.listenPort",
                $"unity.listenPort と重複しています: {n.SensorService.ListenPort}");
            Check(!string.IsNullOrWhiteSpace(n.Sensor.Host), file, "sensor.host", "センサホストが空です");
            Check(IsPort(n.Sensor.Port), file, "sensor.port", $"1–65535 のポート番号が必要です: {n.Sensor.Port}");
            Check(n.Sensor.ConnectTimeoutMs >= 1, file, "sensor.connectTimeoutMs", $"1 以上が必要です: {n.Sensor.ConnectTimeoutMs}");
            Check(n.Sensor.ReconnectBackoffMs.Count >= 1 && n.Sensor.ReconnectBackoffMs.All(v => v >= 1),
                file, "sensor.reconnectBackoffMs", "1 以上の値を1つ以上並べてください");
            Check(n.Sensor.ReconnectTargetMs >= 1, file, "sensor.reconnectTargetMs", $"1 以上が必要です: {n.Sensor.ReconnectTargetMs}");
            Check(n.Heartbeat.IntervalMs >= 1, file, "heartbeat.intervalMs", $"1 以上が必要です: {n.Heartbeat.IntervalMs}");
            Check(n.Heartbeat.LostMs > n.Heartbeat.IntervalMs, file, "heartbeat.lostMs",
                $"intervalMs ({n.Heartbeat.IntervalMs}) より大きい値が必要です: {n.Heartbeat.LostMs}");
            Check(n.Heartbeat.DetectTargetMs >= 1, file, "heartbeat.detectTargetMs", $"1 以上が必要です: {n.Heartbeat.DetectTargetMs}");
        }

        private static void ValidateTargets(TargetsConfig t, string file)
        {
            Check(t.Layouts.Count >= 1, file, "layouts", "レイアウトが1つも定義されていません");
            Check(t.Layouts.ContainsKey("3x3"), file, "layouts.3x3", "3x3 レイアウトが必要です (モード1–4が使用)");
            Check(t.Layouts.ContainsKey("5x5"), file, "layouts.5x5", "5x5 レイアウトが必要です (モード5が使用)");
            foreach (var kv in t.Layouts)
            {
                var k = $"layouts.{kv.Key}";
                var d = kv.Value;
                Check(d != null, file, k, "レイアウト定義が null です");
                Check(d!.Cols >= 1 && d.Rows >= 1, file, k, $"cols/rows は 1 以上が必要です: cols={d.Cols}, rows={d.Rows}");
                Check(d.MarginPct >= 0f && d.MarginPct <= 0.4f, file, $"{k}.marginPct", $"0–0.4 の範囲外です: {d.MarginPct}");
                Check(d.GapPct >= 0f && d.GapPct <= 0.4f, file, $"{k}.gapPct", $"0–0.4 の範囲外です: {d.GapPct}");
                Check(d.Shape == "circle" || d.Shape == "rect", file, $"{k}.shape", $"circle/rect のいずれかが必要です: '{d.Shape}'");
                Check(d.HitRadiusPx > 0f, file, $"{k}.hitRadiusPx", $"正の値が必要です: {d.HitRadiusPx}");
            }
        }

        private static void ValidateCalibration(CalibrationConfig c, string file)
        {
            Check(c.Homography.Count == 3 && c.Homography.All(row => row != null && row.Count == 3),
                file, "homography", "3×3 行列が必要です");
            Check(c.Projector.Width >= 1 && c.Projector.Height >= 1, file, "projector",
                $"width/height は 1 以上が必要です: {c.Projector.Width}×{c.Projector.Height}");
            var a = c.Projector.ActiveRegionPx;
            Check(a.W >= 1 && a.H >= 1, file, "projector.activeRegionPx", $"w/h は 1 以上が必要です: w={a.W}, h={a.H}");
            Check(a.X >= 0 && a.Y >= 0, file, "projector.activeRegionPx", $"x/y は 0 以上が必要です: x={a.X}, y={a.Y}");
            Check(a.X + a.W <= c.Projector.Width && a.Y + a.H <= c.Projector.Height,
                file, "projector.activeRegionPx",
                $"有効領域がプロジェクタ解像度 {c.Projector.Width}×{c.Projector.Height} をはみ出しています");
        }

        private static bool InRange(int v, int min, int max) => v >= min && v <= max;
        private static bool IsPort(int v) => v >= 1 && v <= 65535;

        // ---- modes.yaml の型付け ----

        private static IReadOnlyList<ModeDef> ReadModes(YamlNode root, string file)
        {
            var rootMap = root as YamlMap
                          ?? throw new ConfigException(file, "(ルート)", "トップレベルはマップである必要があります");
            var modesNode = rootMap.GetOrNull("modes")
                            ?? throw new ConfigException(file, "modes", "必須キーがありません");
            var list = modesNode as YamlList
                       ?? throw new ConfigException(file, "modes", "リストである必要があります");
            var result = new List<ModeDef>(list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var item = list[i] as YamlMap
                           ?? throw new ConfigException(file, $"modes[{i}]", "マップである必要があります");
                try
                {
                    result.Add(ReadMode(item));
                }
                catch (MiniYamlException ex)
                {
                    throw new ConfigException(file, $"modes[{i}]", ex.Message, ex);
                }
            }
            return result;
        }

        private static ModeDef ReadMode(YamlMap m)
        {
            var id = Scalar(m, "id").AsInt();
            var name = Scalar(m, "name").AsString();
            var players = Scalar(m, "players");
            var isMulti = players.Raw == "multi" || (!players.IsQuoted && IsIntGreaterThanOne(players));
            var layout = Scalar(m, "layout").AsString();
            return new ModeDef(
                id, name, isMulti, layout,
                ScalarOrNull(m, "throwLimit")?.AsInt(),
                ScalarOrNull(m, "targetSizePct")?.AsFloat(),
                ScalarOrNull(m, "win")?.AsString(),
                ReadDifficultyTable(m.GetOrNull("difficulty")),
                ScalarOrNull(m, "sequence")?.AsString(),
                ScalarOrNull(m, "scoreBy")?.AsString(),
                ScalarOrNull(m, "timeLimitSec")?.AsInt(),
                ScalarOrNull(m, "scorePerHit")?.AsInt(),
                ReadStringList(m.GetOrNull("revealLayers")),
                ScalarOrNull(m, "skinId")?.AsString());
        }

        private static bool IsIntGreaterThanOne(YamlScalar s) =>
            int.TryParse(s.Raw, out var v) && v > 1;

        private static DifficultySizeTable? ReadDifficultyTable(YamlNode? node)
        {
            if (node == null) return null;
            var map = node as YamlMap
                      ?? throw new MiniYamlException("difficulty はマップである必要があります", node.LineNo);
            float SizeOf(string level)
            {
                var lv = map.Require(level) as YamlMap
                         ?? throw new MiniYamlException($"difficulty.{level} はマップである必要があります", map.LineNo);
                var pct = lv.Require("targetSizePct") as YamlScalar
                          ?? throw new MiniYamlException($"difficulty.{level}.targetSizePct はスカラーである必要があります", lv.LineNo);
                return pct.AsFloat();
            }
            return new DifficultySizeTable(SizeOf("easy"), SizeOf("normal"), SizeOf("hard"));
        }

        private static IReadOnlyList<string>? ReadStringList(YamlNode? node)
        {
            if (node == null) return null;
            var list = node as YamlList
                       ?? throw new MiniYamlException("文字列リストである必要があります", node.LineNo);
            var result = new List<string>(list.Count);
            foreach (var item in list.Items)
            {
                var s = item as YamlScalar
                        ?? throw new MiniYamlException("リスト要素は文字列である必要があります", item.LineNo);
                result.Add(s.AsString());
            }
            return result;
        }

        private static YamlScalar Scalar(YamlMap m, string key) =>
            m.Require(key) as YamlScalar
            ?? throw new MiniYamlException($"'{key}' はスカラーである必要があります", m.LineNo);

        private static YamlScalar? ScalarOrNull(YamlMap m, string key)
        {
            var node = m.GetOrNull(key);
            if (node == null) return null;
            return node as YamlScalar
                   ?? throw new MiniYamlException($"'{key}' はスカラーである必要があります", node.LineNo);
        }

        private static void ValidateModes(IReadOnlyList<ModeDef> modes, string file)
        {
            Check(modes.Count == 5, file, "modes", $"5モード (RFP 4-(1)〜(5)) が必要です: {modes.Count}件");
            var ids = new HashSet<int>();
            for (var i = 0; i < modes.Count; i++)
            {
                var m = modes[i];
                Check(m.Id >= 1 && m.Id <= 5, file, $"modes[{i}].id", $"1–5 の範囲外です: {m.Id}");
                Check(ids.Add(m.Id), file, $"modes[{i}].id", $"id が重複しています: {m.Id}");
                Check(!string.IsNullOrWhiteSpace(m.Name), file, $"modes[{i}].name", "モード名が空です");
                Check(!string.IsNullOrWhiteSpace(m.Layout), file, $"modes[{i}].layout", "レイアウト名が空です");
            }
            var mode2 = modes.FirstOrDefault(m => m.Id == 2);
            Check(mode2?.Difficulty != null, file, "modes[id=2].difficulty",
                "難易度モードには difficulty (easy/normal/hard) が必要です");
            var mode5 = modes.FirstOrDefault(m => m.Id == 5);
            Check(mode5 != null && mode5.RevealLayers.Count >= 1, file, "modes[id=5].revealLayers",
                "イラスト出現モードには revealLayers が必要です");
        }

        private static void CrossValidateModeLayouts(ModesConfig modes, TargetsConfig targets, string modesFile)
        {
            for (var i = 0; i < modes.Modes.Count; i++)
            {
                var m = modes.Modes[i];
                Check(targets.Layouts.ContainsKey(m.Layout), modesFile, $"modes[{i}].layout",
                    $"targets.json の layouts に '{m.Layout}' がありません");
            }
        }
    }
}
