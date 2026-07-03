using System.Text.Json;

namespace Strikeout.Shared.Config;

/// <summary>
/// Loads the shared JSON config POCOs from disk. A missing file is not an error:
/// it yields the type's built-in canonical defaults. A present-but-malformed file
/// throws, so misconfiguration is surfaced instead of silently falling back.
/// </summary>
public static class ConfigLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static NetworkConfig LoadNetworkConfig(string path) => Load<NetworkConfig>(path);

    public static SensorDetectionConfig LoadSensorDetectionConfig(string path) => Load<SensorDetectionConfig>(path);

    public static CalibrationConfig LoadCalibrationConfig(string path) => Load<CalibrationConfig>(path);

    public static ModesConfig LoadModesConfig(string path) => Load<ModesConfig>(path);

    private static T Load<T>(string path) where T : new()
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new T();
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException($"Failed to read config file '{path}': {ex.Message}", ex);
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? new T();
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Failed to parse config file '{path}' as {typeof(T).Name}: {ex.Message}", ex);
        }
    }
}
