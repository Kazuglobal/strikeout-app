namespace Strikeout.Shared.Config;

/// <summary>
/// Canonical game-mode parameters (docs/10_canonical_decisions.md, 10.4).
/// </summary>
public sealed class ModesConfig
{
    /// <summary>Regulation pitch count for the basic mode.</summary>
    public int BallCount { get; init; } = 10;

    /// <summary>Target size multiplier for Hard difficulty (0.70x = 70%).</summary>
    public double HardTargetScale { get; init; } = 0.70;

    /// <summary>Idle -> attract (mode select) timeout, in seconds.</summary>
    public int ModeSelectIdleSec { get; init; } = 45;

    /// <summary>Result screen -> attract timeout, in seconds.</summary>
    public int ResultIdleSec { get; init; } = 20;

    /// <summary>Play session abandonment -> auto-return timeout, in seconds.</summary>
    public int PlayRetireSec { get; init; } = 60;

    /// <summary>Heartbeat loss threshold, in milliseconds (matches SensorDetectionConfig.HeartbeatLostMs).</summary>
    public int HeartbeatLostMs { get; init; } = 1500;

    /// <summary>Maintenance/settings menu hotkey combination.</summary>
    public string MaintenanceHotkey { get; init; } = "Ctrl+Shift+S";

    /// <summary>The five hidden-illustration background keys for the reveal mode.</summary>
    public string[] RevealBackgroundKeys { get; init; } =
    {
        "dinosaur", "monster", "meteor", "volcano", "robot"
    };
}
