#nullable enable
// OscHitSource のループバック実 UDP テスト。
// エフェメラルポート (port=0) でバインドし、実際に UDP 送信 → Pump() (メインスレッド) で発火を検証する。
// 時刻は FakeClock 注入 (heartbeat 途絶判定を決定的に制御)。受信スレッド到達待ちのみ短タイムアウトの
// ポーリングで吸収する (上限 2 秒。通常は数 ms で成立)。

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using NUnit.Framework;
using StrikeOut.Core;
using StrikeOut.Net;

namespace StrikeOut.Tests.Net
{
    public class OscHitSourceTests
    {
        private const int WaitTimeoutMs = 2000;

        /// <summary>テスト用の設定可能な単調時計 (受信スレッドからも読まれるため Interlocked)。</summary>
        private sealed class FakeClock : IMonotonicClock
        {
            private long _nowMs;

            public FakeClock(long initialMs)
            {
                _nowMs = initialMs;
            }

            public long NowMs => Interlocked.Read(ref _nowMs);

            public void Set(long nowMs) => Interlocked.Exchange(ref _nowMs, nowMs);
        }

        private static void SendTo(int port, byte[] datagram)
        {
            using (var tx = new UdpClient())
            {
                tx.Send(datagram, datagram.Length, new IPEndPoint(IPAddress.Loopback, port));
            }
        }

        /// <summary>条件成立までポンプ付きでポーリングする (上限 WaitTimeoutMs)。</summary>
        private static bool PumpUntil(OscHitSource source, Func<bool> condition)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < WaitTimeoutMs)
            {
                source.Pump();
                if (condition())
                {
                    return true;
                }

                Thread.Sleep(5);
            }

            return false;
        }

        [Test]
        public void ReceivesOneHit_ViaLoopbackUdp_FiredOnPump()
        {
            var clock = new FakeClock(10_000L);
            using (var source = new OscHitSource(clock, port: 0))
            {
                HitEventIn? received = null;
                source.OnHit += e => received = e;
                source.Start();

                var datagram = OscCodec.Encode(
                    "/hit", new object[] { 1, 9_500L, 960, 600, 2700, 1500, 4, 3, 0.9f });
                SendTo(source.LocalPort, datagram);

                Assert.That(PumpUntil(source, () => received.HasValue), Is.True, "2秒以内に /hit が発火するべき");

                var hit = received.Value;
                Assert.That(hit.Seq, Is.EqualTo(1));
                Assert.That(hit.TCaptureMs, Is.EqualTo(9_500L));
                Assert.That(hit.U, Is.EqualTo(960));
                Assert.That(hit.V, Is.EqualTo(600));
                Assert.That(hit.XWallMm, Is.EqualTo(2700));
                Assert.That(hit.YWallMm, Is.EqualTo(1500));
                Assert.That(hit.Cell, Is.EqualTo(4));
                Assert.That(hit.ClusterSize, Is.EqualTo(3));
                Assert.That(hit.Confidence, Is.EqualTo(0.9f));
                Assert.That(source.ReceivedHitCount, Is.EqualTo(1));
            }
        }

        [Test]
        public void Heartbeat_UpdatesSensorState_AndTimesOutDeterministically()
        {
            var clock = new FakeClock(10_000L);
            using (var source = new OscHitSource(clock, port: 0))
            {
                source.Start();
                Assert.That(source.SensorState, Is.EqualTo(SensorState.Disconnected), "heartbeat 未受信は Disconnected");

                SendTo(source.LocalPort, OscCodec.Encode("/heartbeat", new object[] { 1, 9_000L, 2 }));

                Assert.That(
                    PumpUntil(source, () => source.SensorState == SensorState.Streaming),
                    Is.True, "heartbeat 受信で Streaming になるべき");

                // 受信記録時刻 = 10_000 (FakeClock は不変)。1499ms 経過 → 維持、1500ms 経過 → 途絶。
                clock.Set(10_000L + 1499L);
                Assert.That(source.SensorState, Is.EqualTo(SensorState.Streaming));

                clock.Set(10_000L + 1500L);
                Assert.That(source.SensorState, Is.EqualTo(SensorState.Disconnected));
            }
        }

        [Test]
        public void MalformedAndUnknownPackets_AreDroppedButCounted()
        {
            var clock = new FakeClock(10_000L);
            using (var source = new OscHitSource(clock, port: 0))
            {
                var hits = 0;
                source.OnHit += _ => hits++;
                source.Start();

                SendTo(source.LocalPort, new byte[] { 0x01, 0x02, 0x03 });                          // 構造不正
                SendTo(source.LocalPort, OscCodec.Encode("/hit", new object[] { 1, 2 }));           // 引数不足の /hit
                SendTo(source.LocalPort, OscCodec.Encode("/unknown", Array.Empty<object>()));       // 未知アドレス

                Assert.That(
                    PumpUntil(source, () => source.MalformedPacketCount == 2 && source.UnknownAddressCount == 1),
                    Is.True, "不正 2 件 + 未知アドレス 1 件がカウントされるべき");
                Assert.That(hits, Is.EqualTo(0), "不正パケットで OnHit が発火してはならない");

                // 不正パケット後も正常受信は継続する
                SendTo(source.LocalPort, OscCodec.Encode(
                    "/hit", new object[] { 2, 9_600L, 100, 200, 300, 400, 5, 2, 0.8f }));
                Assert.That(PumpUntil(source, () => hits == 1), Is.True, "不正パケット後も /hit を受理し続けるべき");
            }
        }

        [Test]
        public void HeartbeatWithInvalidState_IsCountedMalformed_AndIgnored()
        {
            var clock = new FakeClock(10_000L);
            using (var source = new OscHitSource(clock, port: 0))
            {
                source.Start();

                SendTo(source.LocalPort, OscCodec.Encode("/heartbeat", new object[] { 1, 9_000L, 99 })); // 範囲外 state

                Assert.That(PumpUntil(source, () => source.MalformedPacketCount == 1), Is.True);
                Assert.That(source.SensorState, Is.EqualTo(SensorState.Disconnected), "不正 state で状態を更新しない");
            }
        }

        [Test]
        public void StartTwice_Throws()
        {
            var clock = new FakeClock(0L);
            using (var source = new OscHitSource(clock, port: 0))
            {
                source.Start();
                Assert.Throws<InvalidOperationException>(() => source.Start());
            }
        }

        [Test]
        public void Dispose_IsIdempotent_AndStartAfterDisposeThrows()
        {
            var clock = new FakeClock(0L);
            var source = new OscHitSource(clock, port: 0);
            source.Start();

            source.Dispose();
            Assert.DoesNotThrow(() => source.Dispose()); // 二重 Dispose 安全
            Assert.DoesNotThrow(() => source.Pump());    // Dispose 後の Pump は空振りで安全
            Assert.Throws<ObjectDisposedException>(() => source.Start());
        }

        [Test]
        public void DisposeWithoutStart_IsSafe()
        {
            var clock = new FakeClock(0L);
            var source = new OscHitSource(clock, port: 0);
            Assert.DoesNotThrow(() => source.Dispose());
        }
    }
}
