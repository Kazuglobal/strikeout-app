using Strikeout.Shared;
using Strikeout.Shared.Osc;
using Xunit;

namespace Strikeout.SensorService.Tests.SharedTests;

public class OscCodecTests
{
    [Theory]
    [InlineData(0.0f)]
    [InlineData(1.0f)]
    [InlineData(0.5f)]
    [InlineData(0.30f)]
    public void HitEvent_RoundTripsThroughOscBytes_AtConfidenceBoundaries(float confidence)
    {
        var original = new HitEvent(
            Seq: 42,
            TCaptureMs: 123456789012L,
            U: 960,
            V: 600,
            XWallMm: -1500,
            YWallMm: 2500,
            Cell: -1,
            ClusterSize: 3,
            Confidence: confidence);

        var decoded = RoundTrip(original);

        Assert.Equal(original, decoded);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(24)]
    [InlineData(-1)]
    public void HitEvent_RoundTripsThroughOscBytes_AtCellBoundaries(int cell)
    {
        var original = new HitEvent(
            Seq: 0,
            TCaptureMs: 0,
            U: 0,
            V: 0,
            XWallMm: 0,
            YWallMm: 0,
            Cell: cell,
            ClusterSize: 1,
            Confidence: 0.30f);

        var decoded = RoundTrip(original);

        Assert.Equal(original, decoded);
    }

    [Fact]
    public void HitEvent_OscMessage_HasCanonicalAddressAndArgumentOrder()
    {
        var hit = new HitEvent(1, 2, 3, 4, 5, 6, 7, 8, 0.9f);
        var message = hit.ToOscMessage();

        Assert.Equal("/hit", message.Address);
        Assert.Equal(9, message.Arguments.Count);
        Assert.Equal(1, message.Arguments[0].AsInt32());
        Assert.Equal(2L, message.Arguments[1].AsInt64());
        Assert.Equal('f', message.Arguments[8].TypeTag);
    }

    [Theory]
    [InlineData(SensorState.Disconnected)]
    [InlineData(SensorState.Connecting)]
    [InlineData(SensorState.Streaming)]
    [InlineData(SensorState.Error)]
    public void HeartbeatEvent_RoundTripsThroughOscBytes(SensorState state)
    {
        var original = new HeartbeatEvent(Seq: 7, TMs: 987654321L, State: state);

        var bytes = OscEncoder.Encode(original.ToOscMessage());
        var decoded = OscDecoder.Decode(bytes).ToHeartbeatEvent();

        Assert.Equal(original, decoded);
    }

    [Fact]
    public void HeartbeatEvent_OscMessage_HasCanonicalAddressAndArgumentOrder()
    {
        var heartbeat = new HeartbeatEvent(1, 2, SensorState.Streaming);
        var message = heartbeat.ToOscMessage();

        Assert.Equal("/heartbeat", message.Address);
        Assert.Equal(3, message.Arguments.Count);
    }

    [Fact]
    public void ToHitEvent_WithWrongAddress_Throws()
    {
        var message = new OscMessage("/heartbeat", new[]
        {
            OscArgument.Int32(1), OscArgument.Int64(2), OscArgument.Int32(3),
            OscArgument.Int32(4), OscArgument.Int32(5), OscArgument.Int32(6),
            OscArgument.Int32(7), OscArgument.Int32(8), OscArgument.Float32(0.5f)
        });

        Assert.Throws<ArgumentException>(() => message.ToHitEvent());
    }

    [Fact]
    public void DecodeMessages_ReturnsSingleMessage()
    {
        var original = new HeartbeatEvent(3, 100, SensorState.Streaming);
        var bytes = OscEncoder.Encode(original.ToOscMessage());

        var messages = OscDecoder.DecodeMessages(bytes);

        Assert.Single(messages);
        Assert.Equal("/heartbeat", messages[0].Address);
    }

    private static HitEvent RoundTrip(HitEvent original)
    {
        var bytes = OscEncoder.Encode(original.ToOscMessage());
        return OscDecoder.Decode(bytes).ToHitEvent();
    }
}
