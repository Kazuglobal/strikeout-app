using Strikeout.Shared.Config;
using Xunit;

namespace Strikeout.SensorService.Tests.SharedTests;

public class ConfigLoaderTests
{
    [Fact]
    public void LoadNetworkConfig_FileMissing_ReturnsCanonicalDefaults()
    {
        var config = ConfigLoader.LoadNetworkConfig(MissingPath());

        Assert.Equal("127.0.0.1", config.SensorToUnity.Host);
        Assert.Equal(9100, config.SensorToUnity.Port);
        Assert.Equal("127.0.0.1", config.UnityToSensor.Host);
        Assert.Equal(9101, config.UnityToSensor.Port);
        Assert.Equal(10940, config.Lidar.Port);
    }

    [Fact]
    public void LoadNetworkConfig_FileWithOverrides_ReturnsOverriddenValues()
    {
        var path = WriteTempJson("""
        {
            "sensorToUnity": { "host": "127.0.0.1", "port": 9500 },
            "unityToSensor": { "host": "127.0.0.1", "port": 9501 },
            "lidar": { "host": "192.168.1.50", "port": 10940 }
        }
        """);

        try
        {
            var config = ConfigLoader.LoadNetworkConfig(path);

            Assert.Equal(9500, config.SensorToUnity.Port);
            Assert.Equal(9501, config.UnityToSensor.Port);
            Assert.Equal("192.168.1.50", config.Lidar.Host);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadSensorDetectionConfig_FileMissing_ReturnsCanonicalDefaults()
    {
        var config = ConfigLoader.LoadSensorDetectionConfig(MissingPath());

        Assert.Equal(50.0, config.ScanOffsetMm);
        Assert.Equal(2, config.MinPointsNear);
        Assert.Equal(1, config.MinPointsFar);
        Assert.Equal(4000.0, config.RangeSplitMm);
        Assert.Equal(0.30, config.ConfidenceMin);
        Assert.Equal(150, config.CellDebounceMs);
        Assert.Equal(1500, config.HeartbeatLostMs);
        Assert.False(config.UseSimulatedSource);
    }

    [Fact]
    public void LoadSensorDetectionConfig_FileWithOverrides_ReturnsOverriddenValues_AndRetainsUntouchedDefaults()
    {
        var path = WriteTempJson("""
        {
            "confidenceMin": 0.5,
            "useSimulatedSource": true
        }
        """);

        try
        {
            var config = ConfigLoader.LoadSensorDetectionConfig(path);

            Assert.Equal(0.5, config.ConfidenceMin);
            Assert.True(config.UseSimulatedSource);
            Assert.Equal(2, config.MinPointsNear);
            Assert.Equal(150, config.CellDebounceMs);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadCalibrationConfig_FileMissing_ReturnsCanonicalDefaults()
    {
        var config = ConfigLoader.LoadCalibrationConfig(MissingPath());

        Assert.Equal(1.0, config.Homography[0][0]);
        Assert.Equal(0.0, config.Homography[0][1]);
        Assert.Equal(1.0, config.Homography[1][1]);
        Assert.Equal(1.0, config.Homography[2][2]);
        Assert.Equal(0, config.ActiveDisplayRect.X);
        Assert.Equal(0, config.ActiveDisplayRect.Y);
        Assert.Equal(1920, config.ActiveDisplayRect.Width);
        Assert.Equal(1200, config.ActiveDisplayRect.Height);
        Assert.Equal(3, config.Grid3x3.Rows);
        Assert.Equal(3, config.Grid3x3.Cols);
        Assert.Equal(80, config.Grid3x3.MarginPx);
        Assert.Equal(5, config.Grid5x5.Rows);
        Assert.Equal(5, config.Grid5x5.Cols);
        Assert.Equal(40, config.Grid5x5.MarginPx);
        Assert.Empty(config.CalibrationPoints);
    }

    [Fact]
    public void LoadCalibrationConfig_FileWithOverrides_ReturnsOverriddenValues()
    {
        var path = WriteTempJson("""
        {
            "homography": [[2, 0, 10], [0, 2, 20], [0, 0, 1]],
            "activeDisplayRect": { "x": 0, "y": 0, "width": 1600, "height": 900 },
            "calibrationPoints": [
                { "wallXMm": 0, "wallYMm": 0, "px": 0, "py": 0 },
                { "wallXMm": 1000, "wallYMm": 0, "px": 500, "py": 0 }
            ]
        }
        """);

        try
        {
            var config = ConfigLoader.LoadCalibrationConfig(path);

            Assert.Equal(2.0, config.Homography[0][0]);
            Assert.Equal(1600, config.ActiveDisplayRect.Width);
            Assert.Equal(900, config.ActiveDisplayRect.Height);
            Assert.Equal(2, config.CalibrationPoints.Length);
            Assert.Equal(1000, config.CalibrationPoints[1].WallXMm);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadModesConfig_FileMissing_ReturnsCanonicalDefaults()
    {
        var config = ConfigLoader.LoadModesConfig(MissingPath());

        Assert.Equal(10, config.BallCount);
        Assert.Equal(0.70, config.HardTargetScale);
        Assert.Equal(45, config.ModeSelectIdleSec);
        Assert.Equal(20, config.ResultIdleSec);
        Assert.Equal(60, config.PlayRetireSec);
        Assert.Equal(1500, config.HeartbeatLostMs);
        Assert.Equal("Ctrl+Shift+S", config.MaintenanceHotkey);
        Assert.Equal(new[] { "dinosaur", "monster", "meteor", "volcano", "robot" }, config.RevealBackgroundKeys);
    }

    [Fact]
    public void LoadModesConfig_FileWithOverrides_ReturnsOverriddenValues()
    {
        var path = WriteTempJson("""
        {
            "ballCount": 15,
            "hardTargetScale": 0.5
        }
        """);

        try
        {
            var config = ConfigLoader.LoadModesConfig(path);

            Assert.Equal(15, config.BallCount);
            Assert.Equal(0.5, config.HardTargetScale);
            Assert.Equal(45, config.ModeSelectIdleSec);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadModesConfig_MalformedFile_Throws()
    {
        var path = WriteTempJson("{ not valid json");

        try
        {
            Assert.Throws<InvalidOperationException>(() => ConfigLoader.LoadModesConfig(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string MissingPath() => Path.Combine(Path.GetTempPath(), $"strikeout-missing-{Guid.NewGuid():N}.json");

    private static string WriteTempJson(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"strikeout-config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return path;
    }
}
