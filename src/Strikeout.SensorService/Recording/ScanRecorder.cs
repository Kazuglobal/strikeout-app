using System.Text.Json;
using Strikeout.SensorService.Lidar;
using Strikeout.SensorService.Model;

namespace Strikeout.SensorService.Recording;

/// <summary>
/// Appends <see cref="ScanFrame"/>s to a ".lidarrec"-style newline-delimited JSON log
/// (docs/07_test_schedule_risks.md, 7.1.5): a single "header" line followed by one "frame"
/// line per scan. Pairs with <see cref="ScanReplaySource"/> to close the record/replay loop
/// used for hardware-free detection-pipeline regression testing.
/// </summary>
public sealed class ScanRecorder : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly StreamWriter _writer;
    private int _seq;
    private bool _disposed;

    public ScanRecorder(string path, string sensorName = "simulated")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            NewLine = "\n"
        };

        var header = new RecordedHeader(sensorName, DateTimeOffset.UtcNow);
        _writer.WriteLine(JsonSerializer.Serialize(header, JsonOptions));
        _writer.Flush();
    }

    /// <summary>Appends one scan frame as a single JSON line, flushing immediately so a crash mid-run loses at most the in-flight frame.</summary>
    public void Append(ScanFrame frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _seq++;
        var record = RecordedFrame.FromScanFrame(_seq, frame);
        _writer.WriteLine(JsonSerializer.Serialize(record, JsonOptions));
        _writer.Flush();
    }

    /// <summary>Subscribes to a live source and records every scan it produces until the returned handle is disposed.</summary>
    public IDisposable AttachTo(IScanSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        void Handler(ScanFrame frame) => Append(frame);
        source.OnScan += Handler;
        return new Subscription(() => source.OnScan -= Handler);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _writer.Flush();
        _writer.Dispose();
        _disposed = true;
    }

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            unsubscribe();
            _disposed = true;
        }
    }
}
