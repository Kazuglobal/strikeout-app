namespace Strikeout.Shared.Osc;

/// <summary>
/// Converts between the canonical <see cref="HitEvent"/> / <see cref="HeartbeatEvent"/>
/// domain types and their <see cref="OscMessage"/> wire representation, per the
/// <c>/hit</c> and <c>/heartbeat</c> contracts in docs/10_canonical_decisions.md (10.1).
/// </summary>
public static class OscHitCodec
{
    public const string HitAddress = "/hit";
    public const string HeartbeatAddress = "/heartbeat";

    private const int HitArgumentCount = 9;
    private const int HeartbeatArgumentCount = 3;

    public static OscMessage ToOscMessage(this HitEvent hit)
    {
        var arguments = new[]
        {
            OscArgument.Int32(hit.Seq),
            OscArgument.Int64(hit.TCaptureMs),
            OscArgument.Int32(hit.U),
            OscArgument.Int32(hit.V),
            OscArgument.Int32(hit.XWallMm),
            OscArgument.Int32(hit.YWallMm),
            OscArgument.Int32(hit.Cell),
            OscArgument.Int32(hit.ClusterSize),
            OscArgument.Float32(hit.Confidence)
        };

        return new OscMessage(HitAddress, arguments);
    }

    public static HitEvent ToHitEvent(this OscMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Address != HitAddress)
        {
            throw new ArgumentException($"Expected OSC address '{HitAddress}' but got '{message.Address}'.", nameof(message));
        }

        if (message.Arguments.Count != HitArgumentCount)
        {
            throw new ArgumentException(
                $"Expected {HitArgumentCount} arguments for '{HitAddress}' but got {message.Arguments.Count}.",
                nameof(message));
        }

        return new HitEvent(
            Seq: message.Arguments[0].AsInt32(),
            TCaptureMs: message.Arguments[1].AsInt64(),
            U: message.Arguments[2].AsInt32(),
            V: message.Arguments[3].AsInt32(),
            XWallMm: message.Arguments[4].AsInt32(),
            YWallMm: message.Arguments[5].AsInt32(),
            Cell: message.Arguments[6].AsInt32(),
            ClusterSize: message.Arguments[7].AsInt32(),
            Confidence: message.Arguments[8].AsFloat32());
    }

    public static OscMessage ToOscMessage(this HeartbeatEvent heartbeat)
    {
        var arguments = new[]
        {
            OscArgument.Int32(heartbeat.Seq),
            OscArgument.Int64(heartbeat.TMs),
            OscArgument.Int32((int)heartbeat.State)
        };

        return new OscMessage(HeartbeatAddress, arguments);
    }

    public static HeartbeatEvent ToHeartbeatEvent(this OscMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Address != HeartbeatAddress)
        {
            throw new ArgumentException($"Expected OSC address '{HeartbeatAddress}' but got '{message.Address}'.", nameof(message));
        }

        if (message.Arguments.Count != HeartbeatArgumentCount)
        {
            throw new ArgumentException(
                $"Expected {HeartbeatArgumentCount} arguments for '{HeartbeatAddress}' but got {message.Arguments.Count}.",
                nameof(message));
        }

        return new HeartbeatEvent(
            Seq: message.Arguments[0].AsInt32(),
            TMs: message.Arguments[1].AsInt64(),
            State: (SensorState)message.Arguments[2].AsInt32());
    }
}
