// Unity側の独立実装。SensorService側 Strikeout.Shared.Config.ModesConfig と同一のJSON構造
// （フィールド名一致）。正準値は docs/10_canonical_decisions.md 10.4 を参照。
using System;

namespace Strikeout.Config
{
    /// <summary>
    /// Canonical game-mode parameters, mirroring modes.json / Strikeout.Shared.Config.ModesConfig
    /// field-for-field (docs/10_canonical_decisions.md 10.4).
    /// </summary>
    [Serializable]
    public sealed class ModesConfigDto
    {
        /// <summary>Regulation pitch count for the basic mode.</summary>
        public int BallCount = 10;

        /// <summary>Target size multiplier for Hard difficulty (0.70x = 70%).</summary>
        public double HardTargetScale = 0.70;

        /// <summary>Idle -> attract (mode select) timeout, in seconds.</summary>
        public int ModeSelectIdleSec = 45;

        /// <summary>Result screen -> attract timeout, in seconds.</summary>
        public int ResultIdleSec = 20;

        /// <summary>Play session abandonment -> auto-return timeout, in seconds.</summary>
        public int PlayRetireSec = 60;

        /// <summary>Heartbeat loss threshold, in milliseconds.</summary>
        public int HeartbeatLostMs = 1500;

        /// <summary>Maintenance/settings menu hotkey combination.</summary>
        public string MaintenanceHotkey = "Ctrl+Shift+S";

        /// <summary>The five hidden-illustration background keys for the reveal mode.</summary>
        public string[] RevealBackgroundKeys =
        {
            "dinosaur", "monster", "meteor", "volcano", "robot"
        };
    }
}
