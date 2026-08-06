#nullable enable
// /hit・/heartbeat の OSC/UDP 受信 (A→B, 既定 127.0.0.1:9100。正典 = docs/10 §10.1 ICD)。
// 受信はバックグラウンドスレッド → スレッドセーフキュー → Pump() (メインスレッド) で OnHit 発火。
// 不正パケットは破棄するがカウンタで可視化する (握りつぶし禁止)。
// SensorState は /heartbeat 由来。最終受信から heartbeatLostMs (既定 1500ms, docs/10 §10.4) 途絶で Disconnected。

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using StrikeOut.Core;

namespace StrikeOut.Net
{
    /// <summary><see cref="IHitSource"/> の OSC/UDP 実装。</summary>
    public sealed class OscHitSource : IHitSource
    {
        /// <summary>既定受信ポート (docs/10 §10.1: A→B = 9100/UDP)。</summary>
        public const int DefaultPort = 9100;

        /// <summary>heartbeat 喪失閾値 (docs/10 §10.4 heartbeatLostMs = 1500ms)。</summary>
        public const int DefaultHeartbeatLostMs = 1500;

        /// <summary>Pump 未消化時のキュー上限 (超過分は破棄しカウンタ計上。無制限成長の防止)。</summary>
        private const int MaxQueuedEvents = 4096;

        private readonly IMonotonicClock _clock;
        private readonly int _port;
        private readonly int _heartbeatLostMs;
        private readonly ConcurrentQueue<HitEventIn> _queue = new ConcurrentQueue<HitEventIn>();

        private UdpClient? _udp;
        private Thread? _rxThread;
        private volatile bool _disposed;
        private bool _started;

        // /heartbeat 状態 (受信スレッドが書き、メインスレッドが読む)
        private readonly object _hbGate = new object();
        private SensorState _hbState = SensorState.Disconnected;
        private long _hbLastRxMs = long.MinValue; // long.MinValue = 未受信

        // 可視化カウンタ (Interlocked 更新)
        private long _pendingCount;
        private long _malformedCount;
        private long _unknownAddressCount;
        private long _queueOverflowCount;
        private long _receivedHitCount;
        private long _receivedHeartbeatCount;

        /// <inheritdoc/>
        public event Action<HitEventIn>? OnHit;

        /// <param name="clock">単調時計 (heartbeat 途絶判定に使用。テストでは擬似時計を注入)。</param>
        /// <param name="port">受信ポート。0 でエフェメラル (テスト用。実ポートは <see cref="LocalPort"/>)。</param>
        /// <param name="heartbeatLostMs">heartbeat 途絶判定閾値 [ms]。</param>
        public OscHitSource(IMonotonicClock clock, int port = DefaultPort, int heartbeatLostMs = DefaultHeartbeatLostMs)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            if (port < 0 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(port), port, "ポートは 0..65535 で指定してください。");
            }

            if (heartbeatLostMs <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(heartbeatLostMs), heartbeatLostMs, "heartbeat 途絶閾値は正の値で指定してください。");
            }

            _port = port;
            _heartbeatLostMs = heartbeatLostMs;
        }

        /// <inheritdoc/>
        public SensorState SensorState
        {
            get
            {
                lock (_hbGate)
                {
                    if (_hbLastRxMs == long.MinValue)
                    {
                        return SensorState.Disconnected; // 一度も heartbeat を受けていない
                    }

                    if (_clock.NowMs - _hbLastRxMs >= _heartbeatLostMs)
                    {
                        return SensorState.Disconnected; // 途絶
                    }

                    return _hbState;
                }
            }
        }

        /// <summary>実際にバインドされたローカルポート (Start 後のみ有効。port=0 指定時のテスト用)。</summary>
        public int LocalPort
        {
            get
            {
                var udp = _udp ?? throw new InvalidOperationException("Start() 前はポートが確定していません。");
                return ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
            }
        }

        /// <summary>デコード失敗・引数不一致で破棄したパケット数。</summary>
        public long MalformedPacketCount => Interlocked.Read(ref _malformedCount);

        /// <summary>未知アドレスで破棄したメッセージ数。</summary>
        public long UnknownAddressCount => Interlocked.Read(ref _unknownAddressCount);

        /// <summary>キュー上限超過で破棄した /hit 数 (Pump 停滞の兆候)。</summary>
        public long QueueOverflowCount => Interlocked.Read(ref _queueOverflowCount);

        /// <summary>受理した /hit 数。</summary>
        public long ReceivedHitCount => Interlocked.Read(ref _receivedHitCount);

        /// <summary>受理した /heartbeat 数。</summary>
        public long ReceivedHeartbeatCount => Interlocked.Read(ref _receivedHeartbeatCount);

        /// <inheritdoc/>
        /// <exception cref="SocketException">ポートバインド失敗 (競合等)。呼び出し側で運用エラー表示する。</exception>
        public void Start()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(OscHitSource));
            }

            if (_started)
            {
                throw new InvalidOperationException("OscHitSource は既に Start 済みです。");
            }

            // 127.0.0.1 のみへバインド (docs/10 §10.1: localhost 限定。外部からの受信を受けない)
            _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, _port));
            _rxThread = new Thread(ReceiveLoop)
            {
                IsBackground = true,
                Name = "StrikeOut.OscHitSource",
            };
            _started = true;
            _rxThread.Start();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// ハンドラ例外はそのまま伝播する (残りのイベントはキューに留まり次フレームで再試行される)。
        /// </remarks>
        public void Pump()
        {
            while (_queue.TryDequeue(out var e))
            {
                Interlocked.Decrement(ref _pendingCount);
                OnHit?.Invoke(e);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            var udp = _udp;
            if (udp != null)
            {
                try
                {
                    udp.Close(); // ブロッキング Receive を例外で解除する
                }
                catch (Exception)
                {
                    // 解放中の Close 失敗は無視 (以降使用しない)
                }
            }

            var thread = _rxThread;
            if (thread != null && thread.IsAlive && thread != Thread.CurrentThread)
            {
                // IsBackground=true のためプロセス終了は妨げないが、通常はここで即時終了する
                thread.Join(1000);
            }

            _udp = null;
            _rxThread = null;
        }

        // ------------------------------------------------------------------
        // 受信スレッド
        // ------------------------------------------------------------------

        private void ReceiveLoop()
        {
            var udp = _udp;
            if (udp == null)
            {
                return;
            }

            var remote = new IPEndPoint(IPAddress.Any, 0);
            while (!_disposed)
            {
                byte[] datagram;
                try
                {
                    datagram = udp.Receive(ref remote);
                }
                catch (SocketException)
                {
                    // Dispose による Close、または一時的なソケットエラー。破棄済みなら終了、それ以外は継続。
                    if (_disposed)
                    {
                        return;
                    }

                    continue;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                HandleDatagram(datagram);
            }
        }

        private void HandleDatagram(byte[] datagram)
        {
            OscMessage msg;
            try
            {
                msg = OscCodec.Decode(datagram);
            }
            catch (OscDecodeException)
            {
                Interlocked.Increment(ref _malformedCount);
                return;
            }

            switch (msg.Address)
            {
                case "/hit":
                    HandleHit(msg);
                    break;
                case "/heartbeat":
                    HandleHeartbeat(msg);
                    break;
                default:
                    Interlocked.Increment(ref _unknownAddressCount);
                    break;
            }
        }

        /// <summary>/hit 9引数 (i seq, h t_capture_ms, i u, i v, i x_wall_mm, i y_wall_mm, i cell, i cluster_size, f confidence)。</summary>
        private void HandleHit(OscMessage msg)
        {
            var a = msg.Args;
            if (a.Count != 9
                || a[0] is not int seq
                || a[1] is not long tCaptureMs
                || a[2] is not int u
                || a[3] is not int v
                || a[4] is not int xWallMm
                || a[5] is not int yWallMm
                || a[6] is not int cell
                || a[7] is not int clusterSize
                || a[8] is not float confidence)
            {
                Interlocked.Increment(ref _malformedCount);
                return;
            }

            if (Interlocked.Read(ref _pendingCount) >= MaxQueuedEvents)
            {
                Interlocked.Increment(ref _queueOverflowCount);
                return;
            }

            _queue.Enqueue(new HitEventIn(seq, tCaptureMs, u, v, xWallMm, yWallMm, cell, clusterSize, confidence));
            Interlocked.Increment(ref _pendingCount);
            Interlocked.Increment(ref _receivedHitCount);
        }

        /// <summary>/heartbeat 3引数 (i seq, h t_ms, i sensor_state 0..3)。</summary>
        private void HandleHeartbeat(OscMessage msg)
        {
            var a = msg.Args;
            if (a.Count != 3
                || a[0] is not int
                || a[1] is not long
                || a[2] is not int state
                || state < (int)SensorState.Disconnected
                || state > (int)SensorState.Error)
            {
                Interlocked.Increment(ref _malformedCount);
                return;
            }

            lock (_hbGate)
            {
                _hbState = (SensorState)state;
                _hbLastRxMs = _clock.NowMs;
            }

            Interlocked.Increment(ref _receivedHeartbeatCount);
        }
    }
}
