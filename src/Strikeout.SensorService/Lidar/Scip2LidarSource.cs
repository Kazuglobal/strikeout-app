using System.Net.Sockets;
using System.Text;
using Strikeout.SensorService.Model;
using Strikeout.Shared;
using Strikeout.Shared.Config;

namespace Strikeout.SensorService.Lidar;

// NOTE: This client has NOT been validated against a real Hokuyo UST-10LX. The SCIP2.0
// command/response framing and the "MD" continuous-streaming block layout implemented here
// are a best-effort reading of the public protocol description; exact framing (in
// particular whether the command echo/status lines repeat per scan in continuous mode)
// must be confirmed against real hardware during the on-site P3 prototype validation
// (docs/12_sensor_prototype_plan.md) before this is trusted for production use.

/// <summary>
/// TCP client for a Hokuyo UST-10LX-class SCIP2.0 rangefinder: connects, confirms the
/// protocol version, powers the laser on, starts continuous distance measurement ("MD"),
/// and decodes each returned scan into a <see cref="ScanFrame"/>. On connection loss or
/// protocol error it reports <see cref="SensorState.Error"/> and retries with exponential
/// backoff, so the process stays alive across sensor power-cycles/cable faults.
/// </summary>
public sealed class Scip2LidarSource : IScanSource
{
    private static readonly TimeSpan MinRetryDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    private readonly NetworkEndpoint _endpoint;
    private readonly Scip2ScanOptions _options;

    private TcpClient? _client;
    private StreamReader? _reader;
    private StreamWriter? _writer;

    public event Action<ScanFrame>? OnScan;
    public event Action<SensorState>? OnStateChanged;

    public Scip2LidarSource(NetworkEndpoint endpoint, Scip2ScanOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        _endpoint = endpoint;
        _options = options ?? Scip2ScanOptions.Default;
    }

    /// <summary>
    /// Connects and streams scans until <paramref name="ct"/> is cancelled. Reconnects with
    /// exponential backoff on any connection/protocol failure; only returns once cancellation
    /// has been observed.
    /// </summary>
    public async Task StartAsync(CancellationToken ct)
    {
        var retryDelay = MinRetryDelay;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                OnStateChanged?.Invoke(SensorState.Connecting);
                await ConnectAndStreamAsync(ct).ConfigureAwait(false);
                retryDelay = MinRetryDelay; // clean disconnect (cancellation) resets backoff
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                OnStateChanged?.Invoke(SensorState.Error);

                try
                {
                    await Task.Delay(retryDelay, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                retryDelay = TimeSpanMin(TimeSpan.FromTicks(retryDelay.Ticks * 2), MaxRetryDelay);
            }
            finally
            {
                CloseConnection();
            }
        }

        OnStateChanged?.Invoke(SensorState.Disconnected);
    }

    private static TimeSpan TimeSpanMin(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private async Task ConnectAndStreamAsync(CancellationToken ct)
    {
        _client = new TcpClient();
        await _client.ConnectAsync(_endpoint.Host, _endpoint.Port, ct).ConfigureAwait(false);

        var stream = _client.GetStream();
        _reader = new StreamReader(stream, Encoding.ASCII);
        _writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\n", AutoFlush = false };

        await SendCommandAsync("SCIP2.0", ct).ConfigureAwait(false);
        await ReadResponseBlockAsync(ct).ConfigureAwait(false); // version confirmation, best-effort (not content-checked)

        await SendCommandAsync("BM", ct).ConfigureAwait(false);
        await ReadResponseBlockAsync(ct).ConfigureAwait(false); // laser-on acknowledgement

        await SendCommandAsync(_options.BuildMdCommand(), ct).ConfigureAwait(false);
        await ReadResponseBlockAsync(ct).ConfigureAwait(false); // "MD" acknowledgement

        OnStateChanged?.Invoke(SensorState.Streaming);

        while (!ct.IsCancellationRequested)
        {
            var scanBlock = await ReadResponseBlockAsync(ct).ConfigureAwait(false);
            var frame = DecodeScanBlock(scanBlock);
            if (frame is { } f)
            {
                OnScan?.Invoke(f);
            }
        }
    }

    private async Task SendCommandAsync(string command, CancellationToken ct)
    {
        if (_writer is null)
        {
            throw new InvalidOperationException("Scip2LidarSource is not connected.");
        }

        await _writer.WriteAsync((command + "\n").AsMemory(), ct).ConfigureAwait(false);
        await _writer.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads one SCIP2.0 response block: consecutive lines up to (and excluding) the blank
    /// line that terminates every SCIP2.0 response.
    /// </summary>
    private async Task<List<string>> ReadResponseBlockAsync(CancellationToken ct)
    {
        if (_reader is null)
        {
            throw new InvalidOperationException("Scip2LidarSource is not connected.");
        }

        var lines = new List<string>();
        while (true)
        {
            var line = await _reader.ReadLineAsync(ct).ConfigureAwait(false)
                ?? throw new IOException("LiDAR connection closed while awaiting a SCIP2.0 response.");

            if (line.Length == 0)
            {
                break;
            }

            lines.Add(line);
        }

        return lines;
    }

    /// <summary>
    /// Decodes one continuous-"MD" scan block. Expected shape: an opening timestamp field
    /// line followed by one or more SCIP2.0-encoded data lines; each data line is verified
    /// and decoded via <see cref="Scip2Decoder"/>. Returns null for a block that does not
    /// carry any decodable range data (e.g. a stray keep-alive/status-only block).
    /// </summary>
    private ScanFrame? DecodeScanBlock(IReadOnlyList<string> block)
    {
        if (block.Count < 2)
        {
            return null;
        }

        var distances = new List<int>();
        for (var i = 1; i < block.Count; i++)
        {
            distances.AddRange(Scip2Decoder.DecodeDistanceLine(block[i]));
        }

        if (distances.Count == 0)
        {
            return null;
        }

        var points = new List<ScanPoint>(distances.Count);
        for (var i = 0; i < distances.Count; i++)
        {
            var step = _options.StartStep + i;
            var angleDeg = (step - _options.FrontStep) * _options.StepAngleDeg;
            points.Add(new ScanPoint(angleDeg, distances[i], Intensity: 0));
        }

        // Capture time is stamped locally (this machine's OS-uptime clock), not decoded from
        // the sensor's own timestamp field, per the shared-clock contract in
        // docs/10_canonical_decisions.md (10.1): only this process's Environment.TickCount64
        // is comparable with Unity's GetTickCount64() reading.
        return new ScanFrame(Environment.TickCount64, points);
    }

    private void CloseConnection()
    {
        _reader?.Dispose();
        _writer?.Dispose();
        _client?.Dispose();
        _reader = null;
        _writer = null;
        _client = null;
    }

    public ValueTask DisposeAsync()
    {
        CloseConnection();
        return ValueTask.CompletedTask;
    }
}
