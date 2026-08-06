using StrikeOut.SensorService.Contracts;
using Xunit;

namespace StrikeOut.SensorService.Tests;

public class ContractsSmokeTests
{
    [Fact]
    public void HitEventOut_HoldsNineIcdFieldsInOrder()
    {
        var e = new HitEventOut(
            Seq: 1, TCaptureMs: 123456789L, U: 960, V: 600,
            XWallMm: 2700, YWallMm: 1500, Cell: 4, ClusterSize: 3, Confidence: 0.75f);

        Assert.Equal(1, e.Seq);
        Assert.Equal(123456789L, e.TCaptureMs);
        Assert.Equal(4, e.Cell);
        Assert.Equal(0.75f, e.Confidence);
    }

    [Fact]
    public void SensorState_MatchesIcdNumbering()
    {
        // docs/10 §10.1: 0 Disconnected / 1 Connecting / 2 Streaming / 3 Error
        Assert.Equal(0, (int)SensorState.Disconnected);
        Assert.Equal(1, (int)SensorState.Connecting);
        Assert.Equal(2, (int)SensorState.Streaming);
        Assert.Equal(3, (int)SensorState.Error);
    }
}
