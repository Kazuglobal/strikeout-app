using Strikeout.Shared.Config;

namespace Strikeout.SensorService.Debounce;

/// <summary>
/// Suppresses duplicate/bounce hits on the same grid cell within the canonical debounce window
/// (docs/10_canonical_decisions.md 10.4, cellCooldownMs = 150ms; docs/03_sensor_design.md 3.3.6/3.3.7).
/// This is the mechanism the canonical decisions rely on to prevent double-scoring instead of any
/// per-player identification, since LiDAR alone cannot attribute a throw to a player (10.3).
///
/// Time is always supplied by the caller as OS-uptime milliseconds (docs/10_canonical_decisions.md 10.1,
/// the same clock shared with Unity) so this class stays deterministic and unit-testable without any
/// wall-clock dependency of its own.
/// </summary>
public sealed class CellDebouncer
{
    private readonly int _debounceMs;
    private readonly Dictionary<int, long> _lastAcceptedAtMs = new();

    public CellDebouncer(SensorDetectionConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (config.CellDebounceMs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "CellDebounceMs must be non-negative.");
        }

        _debounceMs = config.CellDebounceMs;
    }

    /// <summary>
    /// Returns true if a hit on <paramref name="cellId"/> at <paramref name="timestampMs"/> (OS-uptime
    /// milliseconds) should be accepted -- i.e. no previously-accepted hit on the same cell falls within
    /// the debounce window of this timestamp. Accepting a hit resets that cell's window to start from
    /// this timestamp.
    /// </summary>
    public bool ShouldAccept(int cellId, long timestampMs)
    {
        if (_lastAcceptedAtMs.TryGetValue(cellId, out var lastAcceptedAtMs))
        {
            var elapsedMs = Math.Abs(timestampMs - lastAcceptedAtMs);
            if (elapsedMs < _debounceMs)
            {
                return false;
            }
        }

        _lastAcceptedAtMs[cellId] = timestampMs;
        return true;
    }
}
