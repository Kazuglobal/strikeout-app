using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.Diagnostics;
using Xunit;

namespace StrikeOut.SensorService.Tests.ConfigDiag;

/// <summary>
/// HeartbeatService のテスト。フェイク IOscSender と手動 Tick 可能な ITickSource を注入し、
/// docs/10 §10.1 の /heartbeat スキーマ (i seq, h t_ms, i sensor_state) 通りの送出を検証する。
/// 実タイマー・Thread.Sleep には依存しない (決定的)。
/// </summary>
public sealed class HeartbeatServiceTests
{
    private sealed class FakeOscSender : IOscSender
    {
        public List<(string Address, object[] Args)> Sent { get; } = new();
        public Exception? ThrowOnSend { get; set; }
        public bool Disposed { get; private set; }

        public void Send(string address, params object[] args)
        {
            if (ThrowOnSend is not null) throw ThrowOnSend;
            Sent.Add((address, args));
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class ManualTickSource : ITickSource
    {
        public TimeSpan? StartedInterval { get; private set; }
        public Action? OnTick { get; private set; }
        public bool Stopped { get; private set; }
        public bool Disposed { get; private set; }

        public void Start(TimeSpan interval, Action onTick)
        {
            StartedInterval = interval;
            OnTick = onTick;
        }

        public void Stop()
        {
            Stopped = true;
            OnTick = null;
        }

        public void Dispose() => Disposed = true;

        /// <summary>テストからの手動 Tick。</summary>
        public void Fire() => OnTick?.Invoke();
    }

    [Fact]
    public void Start_UsesDefaultInterval1000Ms()
    {
        var sender = new FakeOscSender();
        var tick = new ManualTickSource();
        using var service = new HeartbeatService(sender, () => SensorState.Streaming, tick, clockMs: () => 0L);

        service.Start();

        Assert.Equal(TimeSpan.FromMilliseconds(1000), tick.StartedInterval);
    }

    [Fact]
    public void Start_CustomInterval_IsPassedToTickSource()
    {
        var sender = new FakeOscSender();
        var tick = new ManualTickSource();
        using var service = new HeartbeatService(
            sender, () => SensorState.Streaming, tick,
            clockMs: () => 0L, interval: TimeSpan.FromMilliseconds(250));

        service.Start();

        Assert.Equal(TimeSpan.FromMilliseconds(250), tick.StartedInterval);
    }

    [Fact]
    public void Tick_SendsHeartbeatWithSchemaArgs()
    {
        // docs/10 §10.1: /heartbeat = i seq, h t_ms, i sensor_state
        var sender = new FakeOscSender();
        var tick = new ManualTickSource();
        using var service = new HeartbeatService(
            sender, () => SensorState.Streaming, tick, clockMs: () => 111_222L);
        service.Start();

        tick.Fire();

        var (address, args) = Assert.Single(sender.Sent);
        Assert.Equal("/heartbeat", address);
        Assert.Equal(3, args.Length);
        Assert.Equal(0, Assert.IsType<int>(args[0]));            // seq (int32 → OSC i)
        Assert.Equal(111_222L, Assert.IsType<long>(args[1]));    // t_ms (int64 → OSC h)
        Assert.Equal(2, Assert.IsType<int>(args[2]));            // sensor_state (Streaming = 2)
    }

    [Fact]
    public void Tick_SeqIncrementsAndClockIsEvaluatedEachTick()
    {
        var sender = new FakeOscSender();
        var tick = new ManualTickSource();
        var now = 1_000L;
        using var service = new HeartbeatService(
            sender, () => SensorState.Streaming, tick, clockMs: () => now);
        service.Start();

        tick.Fire();
        now += 1000;
        tick.Fire();
        now += 1000;
        tick.Fire();

        Assert.Equal(3, sender.Sent.Count);
        Assert.Equal(new[] { 0, 1, 2 }, sender.Sent.Select(m => (int)m.Args[0]).ToArray());
        Assert.Equal(new[] { 1_000L, 2_000L, 3_000L }, sender.Sent.Select(m => (long)m.Args[1]).ToArray());
        Assert.Equal(3L, service.SentCount);
    }

    [Fact]
    public void Tick_StateProviderChange_IsReflectedPerTick()
    {
        var sender = new FakeOscSender();
        var tick = new ManualTickSource();
        var state = SensorState.Disconnected;
        using var service = new HeartbeatService(sender, () => state, tick, clockMs: () => 0L);
        service.Start();

        tick.Fire();                       // Disconnected = 0
        state = SensorState.Connecting;
        tick.Fire();                       // Connecting = 1
        state = SensorState.Error;
        tick.Fire();                       // Error = 3

        Assert.Equal(new[] { 0, 1, 3 }, sender.Sent.Select(m => (int)m.Args[2]).ToArray());
    }

    [Fact]
    public void Tick_SenderThrows_CountsErrorAndContinues_SeqShowsGap()
    {
        var sender = new FakeOscSender();
        var tick = new ManualTickSource();
        Exception? reported = null;
        using var service = new HeartbeatService(
            sender, () => SensorState.Streaming, tick,
            clockMs: () => 0L, onSendError: ex => reported = ex);
        service.Start();

        sender.ThrowOnSend = new IOException("boom");
        tick.Fire();                       // 失敗しても例外は伝播しない

        Assert.Equal(1L, service.SendErrorCount);
        Assert.Empty(sender.Sent);
        Assert.IsType<IOException>(reported);

        sender.ThrowOnSend = null;
        tick.Fire();                       // 継続して送出できる

        var (_, args) = Assert.Single(sender.Sent);
        Assert.Equal(1, (int)args[0]);     // 失敗分も seq を進める = 受信側には欠番として見える
        Assert.Equal(1L, service.SentCount);
    }

    [Fact]
    public void Start_Twice_Throws()
    {
        var sender = new FakeOscSender();
        var tick = new ManualTickSource();
        using var service = new HeartbeatService(sender, () => SensorState.Streaming, tick, clockMs: () => 0L);
        service.Start();

        Assert.Throws<InvalidOperationException>(service.Start);
    }

    [Fact]
    public void Dispose_StopsAndDisposesTickSource_ButNotSender()
    {
        var sender = new FakeOscSender();
        var tick = new ManualTickSource();
        var service = new HeartbeatService(sender, () => SensorState.Streaming, tick, clockMs: () => 0L);
        service.Start();
        tick.Fire();

        service.Dispose();

        Assert.True(tick.Stopped);
        Assert.True(tick.Disposed);
        Assert.False(sender.Disposed, "共有資源の IOscSender は Dispose しないこと");

        tick.Fire();                       // Stop 済み + サービス側ガードの二重防御
        Assert.Single(sender.Sent);

        service.Dispose();                 // 多重 Dispose 可
    }

    [Fact]
    public void Constructor_NonPositiveInterval_Throws()
    {
        var sender = new FakeOscSender();
        var tick = new ManualTickSource();

        Assert.Throws<ArgumentOutOfRangeException>(() => new HeartbeatService(
            sender, () => SensorState.Streaming, tick,
            clockMs: () => 0L, interval: TimeSpan.Zero));
    }
}
