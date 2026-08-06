using System.Net.Sockets;
using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.Osc;
using Xunit;

namespace StrikeOut.SensorService.Tests.Osc;

/// <summary>
/// OscUdpSender / OscUdpReceiver の実 UDP 疎通テスト (127.0.0.1、エフェメラルポート)。
/// タイミング依存を避けるため待機は TaskCompletionSource + WaitAsync (上限 5 秒) で行う。
/// </summary>
public class OscUdpTests
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task SenderToReceiver_Loopback_DeliversHitMessage()
    {
        using var receiver = new OscUdpReceiver(listenPort: 0); // ポート 0 = エフェメラル
        var received = NewSource<OscMessage>();
        receiver.OnMessage += m => received.TrySetResult(m);
        receiver.Start();

        using var sender = new OscUdpSender("127.0.0.1", receiver.Port);
        sender.Send("/hit", 1, 123_456_789L, 960, 600, 2700, 1500, 4, 3, 0.75f);

        var msg = await received.Task.WaitAsync(WaitLimit);
        Assert.Equal("/hit", msg.Address);
        Assert.Equal(9, msg.Args.Count);
        Assert.Equal(1, Assert.IsType<int>(msg.Args[0]));
        Assert.Equal(123_456_789L, Assert.IsType<long>(msg.Args[1]));
        Assert.Equal(4, Assert.IsType<int>(msg.Args[6]));
        Assert.Equal(0.75f, Assert.IsType<float>(msg.Args[8]));
    }

    [Fact]
    public async Task Receiver_InvalidDatagram_ReportsErrorAndKeepsReceiving()
    {
        using var receiver = new OscUdpReceiver(listenPort: 0);
        var error = NewSource<Exception>();
        var received = NewSource<OscMessage>();
        receiver.OnError += e => error.TrySetResult(e);
        receiver.OnMessage += m => received.TrySetResult(m);
        receiver.Start();

        // 不正データグラム (4 の倍数ですらない) を生 UDP で送る
        using var raw = new UdpClient();
        var garbage = new byte[] { 0xFF, 0xFE, 0xFD };
        await raw.SendAsync(garbage, garbage.Length, "127.0.0.1", receiver.Port);

        var ex = await error.Task.WaitAsync(WaitLimit);
        Assert.IsType<OscDecodeException>(ex);
        Assert.Equal(1, receiver.DecodeErrorCount);

        // 受信ループは継続しており、正常メッセージは引き続き届く
        using var sender = new OscUdpSender("127.0.0.1", receiver.Port);
        sender.Send("/heartbeat", 42, 987_654_321L, 2);

        var msg = await received.Task.WaitAsync(WaitLimit);
        Assert.Equal("/heartbeat", msg.Address);
        Assert.Equal(2, Assert.IsType<int>(msg.Args[2]));
    }

    [Fact]
    public void Receiver_DisposeAfterStart_IsSafeAndIdempotent()
    {
        var receiver = new OscUdpReceiver(listenPort: 0);
        receiver.Start();

        receiver.Dispose(); // ObjectDisposedException を漏らさず停止すること
        receiver.Dispose(); // 冪等
    }

    [Fact]
    public void Receiver_StartTwice_Throws()
    {
        using var receiver = new OscUdpReceiver(listenPort: 0);
        receiver.Start();

        Assert.Throws<InvalidOperationException>(receiver.Start);
    }

    [Fact]
    public void Receiver_StartAfterDispose_Throws()
    {
        var receiver = new OscUdpReceiver(listenPort: 0);
        receiver.Dispose();

        Assert.Throws<ObjectDisposedException>(receiver.Start);
    }

    [Fact]
    public void Receiver_InvalidPort_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OscUdpReceiver(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OscUdpReceiver(65536));
    }

    [Fact]
    public void Sender_SendAfterDispose_Throws()
    {
        var sender = new OscUdpSender("127.0.0.1", 9100);
        sender.Dispose();
        sender.Dispose(); // 冪等

        Assert.Throws<ObjectDisposedException>(() => sender.Send("/ping", 1));
    }

    [Fact]
    public void Sender_InvalidConstructorArgs_Throw()
    {
        Assert.Throws<ArgumentException>(() => new OscUdpSender("", 9100));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OscUdpSender("127.0.0.1", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OscUdpSender("127.0.0.1", 65536));
    }

    /// <summary>受信ループのスレッドでテスト継続コードを走らせないための TCS 生成。</summary>
    private static TaskCompletionSource<T> NewSource<T>() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
