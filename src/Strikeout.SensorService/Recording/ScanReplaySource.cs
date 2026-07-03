using System.Text.Json;
using Strikeout.SensorService.Lidar;
using Strikeout.SensorService.Model;
using Strikeout.Shared;

namespace Strikeout.SensorService.Recording;

/// <summary>How <see cref="ScanReplaySource"/> paces frame emission during <see cref="ScanReplaySource.StartAsync"/>.</summary>
public enum ReplayMode
{
    /// <summary>Reproduce the original inter-frame timing (docs/07_test_schedule_risks.md, 7.1.5: "リアルタイムモード").</summary>
    RealTime,

    /// <summary>Emit as fast as possible, for CI regression runs ("バッチモード（CI用）").</summary>
    Batch
}

/// <summary>
/// Replays a recording written by <see cref="ScanRecorder"/> as an <see cref="IScanSource"/>,
/// closing the record/replay loop that lets the detection pipeline be regression-tested
/// without real hardware (docs/07_test_schedule_risks.md, 7.1.5).
/// </summary>
public sealed class ScanReplaySource : IScanSource
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly string _path;
    private readonly ReplayMode _mode;
    private readonly bool _loop;
    private readonly bool _restampToCurrentTime;

    public event Action<ScanFrame>? OnScan;
    public event Action<SensorState>? OnStateChanged;

    /// <param name="path">Path to a recording written by <see cref="ScanRecorder"/>.</param>
    /// <param name="mode">Real-time (reproduce original pacing) or batch (as fast as possible).</param>
    /// <param name="loop">When true, restarts from the beginning after the last frame instead of stopping.</param>
    /// <param name="restampToCurrentTime">When true (default), each replayed frame's
    /// <see cref="ScanFrame.TimestampMs"/> is overwritten with this process's current
    /// <see cref="Environment.TickCount64"/> at emission time, so downstream OSC emission
    /// produces valid "now" capture times instead of a stale tick count from whatever boot
    /// session originally recorded the file. Set false only when reading back raw recorded
    /// values matters more than live-clock validity (e.g. offline analysis tooling).</param>
    public ScanReplaySource(string path, ReplayMode mode = ReplayMode.Batch, bool loop = false, bool restampToCurrentTime = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
        _mode = mode;
        _loop = loop;
        _restampToCurrentTime = restampToCurrentTime;
    }

    /// <summary>
    /// Reads every "frame" line from the recording exactly as recorded (no re-stamping, no
    /// pacing delay). Used by tests and offline tooling that need the raw sequence without
    /// live timing or event subscription.
    /// </summary>
    public IEnumerable<ScanFrame> ReadAllFrames() => ReadRecordedFrames().Select(f => f.Frame);

    public async Task StartAsync(CancellationToken ct)
    {
        OnStateChanged?.Invoke(SensorState.Connecting);

        do
        {
            OnStateChanged?.Invoke(SensorState.Streaming);
            long? previousRecordedMs = null;

            foreach (var (frame, recordedTMs) in ReadRecordedFrames())
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                if (_mode == ReplayMode.RealTime && previousRecordedMs is { } prev)
                {
                    var deltaMs = recordedTMs - prev;
                    if (deltaMs > 0)
                    {
                        try
                        {
                            await Task.Delay((int)Math.Min(deltaMs, int.MaxValue), ct).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }
                }

                previousRecordedMs = recordedTMs;

                var toEmit = _restampToCurrentTime ? frame with { TimestampMs = Environment.TickCount64 } : frame;
                OnScan?.Invoke(toEmit);
            }
        }
        while (_loop && !ct.IsCancellationRequested);

        OnStateChanged?.Invoke(SensorState.Disconnected);
    }

    private IEnumerable<(ScanFrame Frame, long RecordedTMs)> ReadRecordedFrames()
    {
        using var reader = new StreamReader(_path);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using var doc = JsonDocument.Parse(line);
            if (!doc.RootElement.TryGetProperty("type", out var typeProp) || typeProp.GetString() != "frame")
            {
                continue; // skip the header line and any other record types (e.g. future "gt" annotations)
            }

            var recorded = JsonSerializer.Deserialize<RecordedFrame>(line, JsonOptions)
                ?? throw new InvalidDataException($"Malformed frame line in recording '{_path}'.");

            yield return (recorded.ToScanFrame(), recorded.TMs);
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
