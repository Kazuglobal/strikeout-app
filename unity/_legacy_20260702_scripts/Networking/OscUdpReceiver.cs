// /hit・/heartbeatスキーマは docs/10_canonical_decisions.md (10.1) の契約と一致させること。
// A->B（センサーサービス->Unity）チャンネル: 127.0.0.1:9100/UDP、アドレス /hit(9引数) と
// /heartbeat(3引数, 1Hz)。順序保証なし・欠番許容（UDP）。
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;
using Strikeout.Networking.Osc;

namespace Strikeout.Networking
{
    /// <summary>
    /// Listens for the canonical <c>/hit</c>/<c>/heartbeat</c> OSC messages on the A-&gt;B channel
    /// (default 127.0.0.1:9100/UDP, network.json) and republishes them via <see cref="HitEventBus"/>.
    ///
    /// Threading: <see cref="StartListening(int)"/> spins up a dedicated background thread that
    /// blocks on <see cref="UdpClient.Receive"/>, decodes each packet, and pushes the already-decoded
    /// DTO onto a lock-protected queue. <see cref="Update"/> (Unity main thread) drains that queue and
    /// invokes <see cref="HitEventBus"/> there, so subscribers never observe a callback from a
    /// non-Unity thread.
    /// </summary>
    public sealed class OscUdpReceiver : MonoBehaviour
    {
        private const string HitAddress = "/hit";
        private const string HeartbeatAddress = "/heartbeat";
        private const int HitArgumentCount = 9;
        private const int HeartbeatArgumentCount = 3;

        private readonly object _queueLock = new object();
        private readonly Queue<HitEventDto> _hitQueue = new Queue<HitEventDto>();
        private readonly Queue<HeartbeatEventDto> _heartbeatQueue = new Queue<HeartbeatEventDto>();

        private UdpClient _udpClient;
        private Thread _receiveThread;
        private volatile bool _running;

        public bool IsListening { get; private set; }
        public string BindHost { get; private set; } = "127.0.0.1";
        public int Port { get; private set; }

        /// <summary>Starts listening on 127.0.0.1:&lt;port&gt; (the canonical A-&gt;B bind host).</summary>
        public void StartListening(int port) => StartListening("127.0.0.1", port);

        public void StartListening(string bindHost, int port)
        {
            StopListening();

            BindHost = string.IsNullOrWhiteSpace(bindHost) ? "127.0.0.1" : bindHost;
            Port = port;

            try
            {
                _udpClient = new UdpClient(new IPEndPoint(IPAddress.Parse(BindHost), Port));
            }
            catch (Exception ex)
            {
                Debug.LogError($"OscUdpReceiver: failed to bind {BindHost}:{Port}. {ex.Message}");
                _udpClient = null;
                return;
            }

            _running = true;
            IsListening = true;

            _receiveThread = new Thread(ReceiveLoop)
            {
                IsBackground = true,
                Name = "OscUdpReceiver"
            };
            _receiveThread.Start();
        }

        /// <summary>Stops the receive thread and closes the socket. Safe to call multiple times.</summary>
        public void StopListening()
        {
            _running = false;
            IsListening = false;

            _udpClient?.Close();
            _udpClient = null;

            if (_receiveThread != null && _receiveThread.IsAlive)
            {
                _receiveThread.Join(200);
            }
            _receiveThread = null;

            lock (_queueLock)
            {
                _hitQueue.Clear();
                _heartbeatQueue.Clear();
            }
        }

        private void Update()
        {
            DrainHitQueue();
            DrainHeartbeatQueue();
        }

        private void DrainHitQueue()
        {
            while (true)
            {
                HitEventDto hit;
                lock (_queueLock)
                {
                    if (_hitQueue.Count == 0)
                    {
                        return;
                    }

                    hit = _hitQueue.Dequeue();
                }

                HitEventBus.PublishHit(hit);
            }
        }

        private void DrainHeartbeatQueue()
        {
            while (true)
            {
                HeartbeatEventDto heartbeat;
                lock (_queueLock)
                {
                    if (_heartbeatQueue.Count == 0)
                    {
                        return;
                    }

                    heartbeat = _heartbeatQueue.Dequeue();
                }

                HitEventBus.PublishHeartbeat(heartbeat);
            }
        }

        /// <summary>Background-thread receive loop. Exits cleanly once the socket is closed by
        /// <see cref="StopListening"/> (Receive throws, which ends the loop).</summary>
        private void ReceiveLoop()
        {
            var remoteEndPoint = new IPEndPoint(IPAddress.Any, 0);

            while (_running)
            {
                byte[] data;
                try
                {
                    data = _udpClient.Receive(ref remoteEndPoint);
                }
                catch (SocketException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                OscMessageDto message;
                try
                {
                    message = OscDecoderDto.Decode(data);
                }
                catch (FormatException ex)
                {
                    Debug.LogWarning($"OscUdpReceiver: dropping malformed OSC packet: {ex.Message}");
                    continue;
                }

                DispatchDecoded(message);
            }
        }

        private void DispatchDecoded(OscMessageDto message)
        {
            switch (message.Address)
            {
                case HitAddress:
                    if (TryConvertHit(message, out var hit))
                    {
                        lock (_queueLock)
                        {
                            _hitQueue.Enqueue(hit);
                        }
                    }

                    break;

                case HeartbeatAddress:
                    if (TryConvertHeartbeat(message, out var heartbeat))
                    {
                        lock (_queueLock)
                        {
                            _heartbeatQueue.Enqueue(heartbeat);
                        }
                    }

                    break;

                default:
                    // Unknown address on the A->B channel: ignore (forward-compatible no-op).
                    break;
            }
        }

        private static bool TryConvertHit(OscMessageDto message, out HitEventDto hit)
        {
            hit = null;

            if (message.Arguments.Count != HitArgumentCount)
            {
                Debug.LogWarning(
                    $"OscUdpReceiver: '{HitAddress}' expected {HitArgumentCount} args, got {message.Arguments.Count}; dropping.");
                return false;
            }

            try
            {
                hit = new HitEventDto
                {
                    Seq = message.Arguments[0].AsInt32(),
                    TCaptureMs = message.Arguments[1].AsInt64(),
                    U = message.Arguments[2].AsInt32(),
                    V = message.Arguments[3].AsInt32(),
                    XWallMm = message.Arguments[4].AsInt32(),
                    YWallMm = message.Arguments[5].AsInt32(),
                    Cell = message.Arguments[6].AsInt32(),
                    ClusterSize = message.Arguments[7].AsInt32(),
                    Confidence = message.Arguments[8].AsFloat32()
                };
                return true;
            }
            catch (InvalidOperationException ex)
            {
                Debug.LogWarning($"OscUdpReceiver: malformed '{HitAddress}' argument types; dropping. {ex.Message}");
                return false;
            }
        }

        private static bool TryConvertHeartbeat(OscMessageDto message, out HeartbeatEventDto heartbeat)
        {
            heartbeat = null;

            if (message.Arguments.Count != HeartbeatArgumentCount)
            {
                Debug.LogWarning(
                    $"OscUdpReceiver: '{HeartbeatAddress}' expected {HeartbeatArgumentCount} args, got {message.Arguments.Count}; dropping.");
                return false;
            }

            try
            {
                heartbeat = new HeartbeatEventDto
                {
                    Seq = message.Arguments[0].AsInt32(),
                    TMs = message.Arguments[1].AsInt64(),
                    State = (SensorState)message.Arguments[2].AsInt32()
                };
                return true;
            }
            catch (InvalidOperationException ex)
            {
                Debug.LogWarning($"OscUdpReceiver: malformed '{HeartbeatAddress}' argument types; dropping. {ex.Message}");
                return false;
            }
        }

        private void OnDestroy() => StopListening();

        private void OnApplicationQuit() => StopListening();
    }
}
