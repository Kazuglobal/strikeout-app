using System.Net;
using System.Net.Sockets;
using Strikeout.Shared;
using Strikeout.Shared.Config;
using Strikeout.Shared.Osc;

namespace Strikeout.SensorService.Networking;

/// <summary>
/// Emits the canonical <c>/heartbeat</c> OSC message at the configured rate (docs/10_canonical_decisions.md,
/// 10.1/10.4: 1 Hz, args <c>i seq, h t_ms, i sensor_state</c>), reflecting whatever
/// <see cref="SensorState"/> was last reported via <see cref="UpdateState"/> (typically wired to
/// <see cref="Lidar.IScanSource.OnStateChanged"/>). Sent to the same <c>SensorToUnity</c>
/// destination as <see cref="HitEventPublisher"/>.
/// </summary>
public sealed class HeartbeatPublisher : IDisposable
{
    private readonly UdpClient _client = new();
    private readonly IPEndPoint _destination;
    private readonly int _intervalMs;
    private int _seq;
    private volatile SensorState _state = SensorState.Disconnected;

    public HeartbeatPublisher(NetworkEndpoint destination, SensorDetectionConfig detectionConfig)
    {
        ArgumentNullException.ThrowIfNull(detectionConfig);
        _destination = OscEndpointResolver.Resolve(destination);
        _intervalMs = detectionConfig.HeartbeatIntervalMs;
    }

    /// <summary>
    /// Updates the sensor state reported by subsequent heartbeats. Safe to call from any thread
    /// (e.g. an <see cref="Lidar.IScanSource.OnStateChanged"/> handler running on the scan
    /// source's own task).
    /// </summary>
    public void UpdateState(SensorState state) => _state = state;

    /// <summary>Runs the heartbeat loop at <see cref="SensorDetectionConfig.HeartbeatIntervalMs"/> until <paramref name="ct"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_intervalMs));

        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                SendOnce();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown path.
        }
    }

    private void SendOnce()
    {
        var heartbeat = new HeartbeatEvent(Seq: ++_seq, TMs: Environment.TickCount64, State: _state);
        var bytes = OscEncoder.Encode(heartbeat.ToOscMessage());

        try
        {
            _client.Send(bytes, bytes.Length, _destination);
        }
        catch (SocketException ex)
        {
            Console.Error.WriteLine($"[HeartbeatPublisher] Failed to send /heartbeat seq={heartbeat.Seq}: {ex.Message}");
        }
    }

    public void Dispose() => _client.Dispose();
}
