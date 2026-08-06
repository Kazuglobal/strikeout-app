using System.Text.Json.Nodes;
using StrikeOut.SensorService.Config;
using Xunit;

namespace StrikeOut.SensorService.Tests.ConfigDiag;

/// <summary>
/// ConfigLoader のテスト。実 config (リポジトリ config/) を一時ディレクトリへコピーしてロードし、
/// 代表値 (docs/10 §10.1/§10.4, docs/04 §4.5) の一致・異常系の明確な例外・探索優先順位を検証する。
/// </summary>
public sealed class ConfigLoaderTests : IDisposable
{
    private readonly string _tempDir;

    public ConfigLoaderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "strikeout-configdiag-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        // テスト自身が作成した一時ディレクトリのみをベストエフォートで片付ける
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>テスト実行位置 (bin/Debug/net8.0) から上方向へ辿ってリポジトリの config/ を見つける。</summary>
    private static string FindRepoConfigDir()
    {
        var dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (var i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
        {
            var candidate = Path.Combine(dir, "config");
            if (File.Exists(Path.Combine(candidate, ConfigLoader.NetworkFileName))) return candidate;
            dir = Path.GetDirectoryName(dir) ?? string.Empty;
        }
        throw new InvalidOperationException("リポジトリの config/ ディレクトリが見つかりませんでした。");
    }

    private void CopyRealConfig(params string[] fileNames)
    {
        var src = FindRepoConfigDir();
        foreach (var name in fileNames)
            File.Copy(Path.Combine(src, name), Path.Combine(_tempDir, name));
    }

    private void CopyAllRealConfigs() => CopyRealConfig(
        ConfigLoader.NetworkFileName,
        ConfigLoader.SensorFileName,
        ConfigLoader.TargetsFileName,
        ConfigLoader.CalibrationFileName);

    /// <summary>実 config を JsonNode で読み込み、mutate 適用後に一時ディレクトリへ書き出す。</summary>
    private void WriteMutatedConfig(string fileName, Action<JsonObject> mutate)
    {
        var src = Path.Combine(FindRepoConfigDir(), fileName);
        var node = JsonNode.Parse(File.ReadAllText(src))!.AsObject();
        mutate(node);
        File.WriteAllText(Path.Combine(_tempDir, fileName), node.ToJsonString());
    }

    // ---------------------------------------------------------------
    // 正常系: 実 config のロードと代表値
    // ---------------------------------------------------------------

    [Fact]
    public void LoadAll_RealConfigs_RepresentativeValuesMatch()
    {
        CopyAllRealConfigs();

        var configs = ConfigLoader.LoadAll(_tempDir);

        // network.json — ポート 9100/9101 (docs/10 §10.1 正典)
        Assert.Equal(9100, configs.Network.Unity.ListenPort);
        Assert.Equal("127.0.0.1", configs.Network.Unity.Bind);
        Assert.Equal(9101, configs.Network.SensorService.ListenPort);
        Assert.Equal(10940, configs.Network.Sensor.Port);
        Assert.Equal(1000, configs.Network.Heartbeat.IntervalMs);
        Assert.Equal(1500, configs.Network.Heartbeat.LostMs);
        Assert.True(configs.Network.ExclusiveWithExistingPJM);

        // sensor.json — epsMm 60 ほか (docs/10 §10.4)
        Assert.Equal(60, configs.Sensor.Clustering.EpsMm);
        Assert.Equal(2, configs.Sensor.Clustering.MinPoints.Near);
        Assert.Equal(1, configs.Sensor.Clustering.MinPoints.Far);
        Assert.Equal(50, configs.Sensor.Ball.DiameterMm);
        Assert.Equal(150, configs.Sensor.Hit.CellDebounceMs);
        Assert.Equal(0.30, configs.Sensor.Hit.ConfidenceMin, precision: 10);

        // targets.json — hitRadiusPx 130 (3x3) / 78 (5x5)
        Assert.Equal(130, configs.Targets.Layouts["3x3"].HitRadiusPx);
        Assert.Equal(78, configs.Targets.Layouts["5x5"].HitRadiusPx);
        Assert.Equal(3, configs.Targets.Layouts["3x3"].Cols);

        // calibration.json — activeRegionPx y:60、1920x1200、3x3 ホモグラフィ
        Assert.Equal(60, configs.Calibration.Projector.ActiveRegionPx.Y);
        Assert.Equal(1920, configs.Calibration.Projector.Width);
        Assert.Equal(1200, configs.Calibration.Projector.Height);
        Assert.Equal(3, configs.Calibration.Homography.Length);
        Assert.Equal(1.0, configs.Calibration.Homography[2][2]);
        Assert.Equal(4, configs.Calibration.ReferencePoints.Length);
    }

    // ---------------------------------------------------------------
    // 異常系: 欠落ファイル / 破損 JSON / 欠落キー / 型不一致 / 範囲外
    // ---------------------------------------------------------------

    [Fact]
    public void LoadAll_MissingFile_ThrowsWithFileName()
    {
        CopyRealConfig(ConfigLoader.NetworkFileName); // sensor.json 以降が無い

        var ex = Assert.Throws<ConfigLoadException>(() => ConfigLoader.LoadAll(_tempDir));

        Assert.Equal(ConfigLoader.SensorFileName, ex.FileName);
        Assert.Contains(ConfigLoader.SensorFileName, ex.Message);
    }

    [Fact]
    public void LoadNetwork_BrokenJson_ThrowsWithFileName()
    {
        File.WriteAllText(Path.Combine(_tempDir, ConfigLoader.NetworkFileName), "{ this is not json !!");

        var ex = Assert.Throws<ConfigLoadException>(() => ConfigLoader.LoadNetwork(_tempDir));

        Assert.Equal(ConfigLoader.NetworkFileName, ex.FileName);
        Assert.Contains(ConfigLoader.NetworkFileName, ex.Message);
    }

    [Fact]
    public void LoadNetwork_MissingTopLevelKey_ThrowsWithKeyPath()
    {
        WriteMutatedConfig(ConfigLoader.NetworkFileName, o => o.Remove("heartbeat"));

        var ex = Assert.Throws<ConfigLoadException>(() => ConfigLoader.LoadNetwork(_tempDir));

        Assert.Equal(ConfigLoader.NetworkFileName, ex.FileName);
        Assert.Equal("heartbeat", ex.KeyPath);
        Assert.Contains("heartbeat", ex.Message);
    }

    [Fact]
    public void LoadSensor_TypeMismatch_ThrowsWithKeyPath()
    {
        WriteMutatedConfig(ConfigLoader.SensorFileName, o => o["clustering"]!["epsMm"] = "sixty");

        var ex = Assert.Throws<ConfigLoadException>(() => ConfigLoader.LoadSensor(_tempDir));

        Assert.Equal(ConfigLoader.SensorFileName, ex.FileName);
        Assert.NotNull(ex.KeyPath);
        Assert.Contains("epsMm", ex.KeyPath);
    }

    [Fact]
    public void LoadNetwork_PortOutOfRange_ThrowsWithKeyPath()
    {
        WriteMutatedConfig(ConfigLoader.NetworkFileName, o => o["unity"]!["listenPort"] = 0);

        var ex = Assert.Throws<ConfigLoadException>(() => ConfigLoader.LoadNetwork(_tempDir));

        Assert.Equal("unity.listenPort", ex.KeyPath);
    }

    [Fact]
    public void LoadNetwork_LostMsLessThanIntervalMs_Throws()
    {
        WriteMutatedConfig(ConfigLoader.NetworkFileName, o => o["heartbeat"]!["lostMs"] = 500);

        var ex = Assert.Throws<ConfigLoadException>(() => ConfigLoader.LoadNetwork(_tempDir));

        Assert.Equal("heartbeat.lostMs", ex.KeyPath);
    }

    [Fact]
    public void LoadSensor_EpsMmNotPositive_Throws()
    {
        WriteMutatedConfig(ConfigLoader.SensorFileName, o => o["clustering"]!["epsMm"] = 0);

        var ex = Assert.Throws<ConfigLoadException>(() => ConfigLoader.LoadSensor(_tempDir));

        Assert.Equal("clustering.epsMm", ex.KeyPath);
    }

    [Fact]
    public void LoadCalibration_HomographyNot3x3_Throws()
    {
        WriteMutatedConfig(ConfigLoader.CalibrationFileName, o =>
        {
            var rows = o["homography"]!.AsArray();
            rows.RemoveAt(2); // 2 行にする
        });

        var ex = Assert.Throws<ConfigLoadException>(() => ConfigLoader.LoadCalibration(_tempDir));

        Assert.Equal("homography", ex.KeyPath);
    }

    [Fact]
    public void LoadTargets_MissingHitRadius_Throws()
    {
        // hitRadiusPx を欠落させると int 既定値 0 になり、正の値検証で捕捉される
        WriteMutatedConfig(ConfigLoader.TargetsFileName, o =>
            o["layouts"]!["3x3"]!.AsObject().Remove("hitRadiusPx"));

        var ex = Assert.Throws<ConfigLoadException>(() => ConfigLoader.LoadTargets(_tempDir));

        Assert.Equal("layouts.3x3.hitRadiusPx", ex.KeyPath);
    }

    // ---------------------------------------------------------------
    // 探索ロジック (--config 最優先 → ProgramData → 実行ファイル相対)
    // ---------------------------------------------------------------

    [Fact]
    public void ResolveConfigDirectory_ConfigArg_HasHighestPriority()
    {
        var resolved = ConfigLoader.ResolveConfigDirectory(
            configArg: @"D:\custom\config",
            directoryExists: _ => true, // ProgramData が存在しても引数が勝つ
            programDataConfigDir: @"C:\ProgramData\StrikeOutPJM\config",
            executableRelativeConfigDir: @"C:\app\config");

        Assert.Equal(@"D:\custom\config", resolved);
    }

    [Fact]
    public void ResolveConfigDirectory_NoArg_ProgramDataWhenExists()
    {
        var resolved = ConfigLoader.ResolveConfigDirectory(
            configArg: null,
            directoryExists: dir => dir == @"C:\ProgramData\StrikeOutPJM\config",
            programDataConfigDir: @"C:\ProgramData\StrikeOutPJM\config",
            executableRelativeConfigDir: @"C:\app\config");

        Assert.Equal(@"C:\ProgramData\StrikeOutPJM\config", resolved);
    }

    [Fact]
    public void ResolveConfigDirectory_NoArg_NoProgramData_FallsBackToExecutableRelative()
    {
        var resolved = ConfigLoader.ResolveConfigDirectory(
            configArg: null,
            directoryExists: _ => false,
            programDataConfigDir: @"C:\ProgramData\StrikeOutPJM\config",
            executableRelativeConfigDir: @"C:\app\config");

        Assert.Equal(@"C:\app\config", resolved);
    }

    [Fact]
    public void ParseConfigArg_SupportsBothForms()
    {
        Assert.Equal(@"D:\cfg", ConfigLoader.ParseConfigArg(["--config", @"D:\cfg"]));
        Assert.Equal(@"D:\cfg", ConfigLoader.ParseConfigArg([@"--config=D:\cfg"]));
        Assert.Null(ConfigLoader.ParseConfigArg([]));
        Assert.Null(ConfigLoader.ParseConfigArg(["--verbose"]));
    }

    [Fact]
    public void ParseConfigArg_MissingValue_Throws()
    {
        Assert.Throws<ArgumentException>(() => ConfigLoader.ParseConfigArg(["--config"]));
        Assert.Throws<ArgumentException>(() => ConfigLoader.ParseConfigArg(["--config="]));
    }
}
