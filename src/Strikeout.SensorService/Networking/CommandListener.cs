using System.Net.Sockets;
using Strikeout.Shared.Config;
using Strikeout.Shared.Osc;

namespace Strikeout.SensorService.Networking;

/// <summary>
/// Listens for inbound OSC/UDP commands from Unity (docs/10_canonical_decisions.md, 10.1:
/// Unity -&gt; SensorService on <c>network.json</c>'s <c>UnityToSensor</c> endpoint, default
/// 127.0.0.1:9101): <c>/calib/*</c> calibration commands, <c>/mode</c> mode switches, and
/// <c>/ping</c> liveness checks. This is a minimal dispatcher -- it logs every recognized
/// command and exposes an event per address family so a future phase can wire e.g.
/// <c>/calib/set</c> into a live, persisted <see cref="CalibrationConfig"/> update without
/// touching the listening/decoding plumbing here.
/// </summary>
public sealed class CommandListener : IDisposable
{
    private const string CalibAddressPrefix = "/calib/";
    private const string ModeAddress = "/mode";
    private const string PingAddress = "/ping";

    private readonly UdpClient _client;

    /// <summary>Raised for every <c>/calib/*</c> command, with the sub-path after "/calib/" (e.g. "set") and the raw message.</summary>
    public event Action<string, OscMessage>? OnCalibCommand;

    /// <summary>Raised for every <c>/mode</c> command.</summary>
    public event Action<OscMessage>? OnModeCommand;

    /// <summary>Raised for every <c>/ping</c> command.</summary>
    public event Action<OscMessage>? OnPing;

    public CommandListener(NetworkEndpoint listenEndpoint)
    {
        var localEndpoint = OscEndpointResolver.Resolve(listenEndpoint);
        _client = new UdpClient(localEndpoint);
    }

    /// <summary>Receives and dispatches commands until <paramref name="ct"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await _client.ReceiveAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            Dispatch(result.Buffer);
        }
    }

    private void Dispatch(byte[] buffer)
    {
        OscMessage message;
        try
        {
            message = OscDecoder.Decode(buffer);
        }
        catch (FormatException ex)
        {
            Console.Error.WriteLine($"[CommandListener] Ignoring malformed OSC packet: {ex.Message}");
            return;
        }

        if (message.Address.StartsWith(CalibAddressPrefix, StringComparison.Ordinal))
        {
            var subPath = message.Address[CalibAddressPrefix.Length..];
            Console.WriteLine($"[CommandListener] /calib/{subPath} received ({message.Arguments.Count} args)");
            OnCalibCommand?.Invoke(subPath, message);
        }
        else if (message.Address == ModeAddress)
        {
            Console.WriteLine($"[CommandListener] /mode received ({message.Arguments.Count} args)");
            OnModeCommand?.Invoke(message);
        }
        else if (message.Address == PingAddress)
        {
            Console.WriteLine("[CommandListener] /ping received");
            OnPing?.Invoke(message);
        }
        else
        {
            Console.WriteLine($"[CommandListener] Ignoring unrecognized address '{message.Address}'");
        }
    }

    public void Dispose() => _client.Dispose();
}
