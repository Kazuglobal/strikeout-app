#nullable enable
// OscCommandSender のループバック実 UDP テスト。
// エフェメラルポートで受信側をバインドし、正典アドレス (/mode, /bg/relearn — docs/10 §10.1) と
// 引数のワイヤ形式を検証する。受信は短タイムアウト付きブロッキング。

using System;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using StrikeOut.Net;

namespace StrikeOut.Tests.Net
{
    public class OscCommandSenderTests
    {
        private const int ReceiveTimeoutMs = 2000;

        private static UdpClient BindLoopbackReceiver(out int port)
        {
            var rx = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            rx.Client.ReceiveTimeout = ReceiveTimeoutMs;
            port = ((IPEndPoint)rx.Client.LocalEndPoint!).Port;
            return rx;
        }

        private static OscMessage ReceiveOne(UdpClient rx)
        {
            var remote = new IPEndPoint(IPAddress.Any, 0);
            var datagram = rx.Receive(ref remote); // タイムアウト時は SocketException でテスト失敗
            return OscCodec.Decode(datagram);
        }

        [Test]
        public void SetMode_SendsCanonicalModeAddress_WithLayoutIdAndSizePct()
        {
            using (var rx = BindLoopbackReceiver(out var port))
            using (var sender = new OscCommandSender(port))
            {
                sender.SetMode("grid3x3", 0.70f); // Hard = 0.70× (docs/10 正典)

                var msg = ReceiveOne(rx);
                Assert.That(msg.Address, Is.EqualTo("/mode")); // /cmd/mode ではない (正典 = /mode)
                Assert.That(msg.Args.Count, Is.EqualTo(2));
                Assert.That(msg.Args[0], Is.EqualTo("grid3x3"));
                Assert.That(msg.Args[1], Is.EqualTo(0.70f));
            }
        }

        [Test]
        public void Relearn_NoArgs_SendsCanonicalBgRelearnAddress()
        {
            using (var rx = BindLoopbackReceiver(out var port))
            using (var sender = new OscCommandSender(port))
            {
                sender.Relearn();

                var msg = ReceiveOne(rx);
                Assert.That(msg.Address, Is.EqualTo("/bg/relearn")); // /cmd/relearn ではない (正典 = /bg/relearn)
                Assert.That(msg.Args, Is.Empty); // frames 省略 → サービス側既定値
            }
        }

        [Test]
        public void Relearn_WithFrames_SendsSingleIntArg()
        {
            using (var rx = BindLoopbackReceiver(out var port))
            using (var sender = new OscCommandSender(port))
            {
                sender.Relearn(60);

                var msg = ReceiveOne(rx);
                Assert.That(msg.Address, Is.EqualTo("/bg/relearn"));
                Assert.That(msg.Args.Count, Is.EqualTo(1));
                Assert.That(msg.Args[0], Is.EqualTo(60));
            }
        }

        [Test]
        public void SetMode_InvalidArgs_Throw()
        {
            using (var sender = new OscCommandSender(9101))
            {
                Assert.Throws<ArgumentNullException>(() => sender.SetMode(null!, 1.0f));
                Assert.Throws<ArgumentException>(() => sender.SetMode("", 1.0f));
                Assert.Throws<ArgumentOutOfRangeException>(() => sender.SetMode("grid3x3", 0f));
                Assert.Throws<ArgumentOutOfRangeException>(() => sender.SetMode("grid3x3", float.NaN));
            }
        }

        [Test]
        public void Relearn_InvalidFrames_Throws()
        {
            using (var sender = new OscCommandSender(9101))
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => sender.Relearn(0));
            }
        }

        [Test]
        public void Dispose_IsIdempotent_AndSendAfterDisposeThrows()
        {
            var sender = new OscCommandSender(9101);
            sender.Dispose();

            Assert.DoesNotThrow(() => sender.Dispose());
            Assert.Throws<ObjectDisposedException>(() => sender.Relearn());
        }

        [Test]
        public void Send_WithoutListener_DoesNotThrow()
        {
            // UDP ファイア&フォーゲット: 受信側不在でも例外を投げず継続する
            using (var rx = BindLoopbackReceiver(out var port))
            {
                rx.Close(); // ポートだけ確保してすぐ閉じる → 確実に未リッスン
                using (var sender = new OscCommandSender(port))
                {
                    Assert.DoesNotThrow(() => sender.SetMode("grid3x3", 1.0f));
                    Assert.DoesNotThrow(() => sender.Relearn());
                }
            }
        }
    }
}
