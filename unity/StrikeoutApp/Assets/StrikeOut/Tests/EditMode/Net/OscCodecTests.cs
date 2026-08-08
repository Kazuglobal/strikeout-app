#nullable enable
// OscCodec の仕様テスト。
// 正典: docs/10 §10.1 ICD (/hit 9引数, /heartbeat 3引数)、OSC 1.0 (ビッグエンディアン・4バイト整列)。
// 固定バイト列アサートにより、センサーサービス側 (src/SensorService/Osc/OscCodec.cs) と
// 同一のワイヤ形式であることを固定する。

using System;
using NUnit.Framework;
using StrikeOut.Net;

namespace StrikeOut.Tests.Net
{
    public class OscCodecTests
    {
        // ------------------------------------------------------------------
        // ICD メッセージの往復と固定バイト列 (docs/10 §10.1)
        // ------------------------------------------------------------------

        [Test]
        public void Hit_NineIcdArgs_RoundTrips()
        {
            // ICD 順: i seq, h t_capture_ms, i u, i v, i x_wall_mm, i y_wall_mm, i cell, i cluster_size, f confidence
            var args = new object[] { 7, 123_456_789L, 960, 600, 2700, 1500, 4, 3, 0.75f };

            var datagram = OscCodec.Encode("/hit", args);
            var msg = OscCodec.Decode(datagram);

            Assert.That(msg.Address, Is.EqualTo("/hit"));
            Assert.That(msg.Args.Count, Is.EqualTo(9));
            Assert.That(msg.Args[0], Is.EqualTo(7));
            Assert.That(msg.Args[1], Is.EqualTo(123_456_789L));
            Assert.That(msg.Args[2], Is.EqualTo(960));
            Assert.That(msg.Args[3], Is.EqualTo(600));
            Assert.That(msg.Args[4], Is.EqualTo(2700));
            Assert.That(msg.Args[5], Is.EqualTo(1500));
            Assert.That(msg.Args[6], Is.EqualTo(4));
            Assert.That(msg.Args[7], Is.EqualTo(3));
            Assert.That(msg.Args[8], Is.EqualTo(0.75f));
        }

        [Test]
        public void Hit_NineIcdArgs_ProducesExactServiceCompatibleBytes()
        {
            // サービス側と同一入力 → 同一バイト列 (ワイヤ互換の固定)
            var datagram = OscCodec.Encode(
                "/hit", new object[] { 7, 123_456_789L, 960, 600, 2700, 1500, 4, 3, 0.75f });

            var expected = new byte[]
            {
                0x2F, 0x68, 0x69, 0x74, 0x00, 0x00, 0x00, 0x00,             // "/hit\0" + 3パディング
                0x2C, 0x69, 0x68, 0x69, 0x69, 0x69, 0x69, 0x69,             // ",ihiiiiiif\0" + 1パディング
                0x69, 0x66, 0x00, 0x00,
                0x00, 0x00, 0x00, 0x07,                                     // seq = 7
                0x00, 0x00, 0x00, 0x00, 0x07, 0x5B, 0xCD, 0x15,             // t_capture_ms = 123456789 (int64 BE)
                0x00, 0x00, 0x03, 0xC0,                                     // u = 960
                0x00, 0x00, 0x02, 0x58,                                     // v = 600
                0x00, 0x00, 0x0A, 0x8C,                                     // x_wall_mm = 2700
                0x00, 0x00, 0x05, 0xDC,                                     // y_wall_mm = 1500
                0x00, 0x00, 0x00, 0x04,                                     // cell = 4
                0x00, 0x00, 0x00, 0x03,                                     // cluster_size = 3
                0x3F, 0x40, 0x00, 0x00,                                     // confidence = 0.75f (BE)
            };

            Assert.That(datagram, Is.EqualTo(expected));
        }

        [Test]
        public void Heartbeat_ThreeIcdArgs_RoundTrips()
        {
            // docs/10 §10.1: /heartbeat 引数順 = i seq, h t_ms, i sensor_state (2 = Streaming)
            var datagram = OscCodec.Encode("/heartbeat", new object[] { 42, 987_654_321L, 2 });
            var msg = OscCodec.Decode(datagram);

            Assert.That(msg.Address, Is.EqualTo("/heartbeat"));
            Assert.That(msg.Args.Count, Is.EqualTo(3));
            Assert.That(msg.Args[0], Is.EqualTo(42));
            Assert.That(msg.Args[1], Is.EqualTo(987_654_321L));
            Assert.That(msg.Args[2], Is.EqualTo(2));
        }

        [Test]
        public void Mode_StringAndFloat_ProducesExactBytes()
        {
            // /mode (s layoutId, f targetSizePct) — docs/10 §10.1 / docs/03 §3.9.1
            var datagram = OscCodec.Encode("/mode", new object[] { "grid3x3", 1.0f });

            var expected = new byte[]
            {
                0x2F, 0x6D, 0x6F, 0x64, 0x65, 0x00, 0x00, 0x00,             // "/mode\0" + 2パディング
                0x2C, 0x73, 0x66, 0x00,                                     // ",sf\0"
                0x67, 0x72, 0x69, 0x64, 0x33, 0x78, 0x33, 0x00,             // "grid3x3\0"
                0x3F, 0x80, 0x00, 0x00,                                     // 1.0f (BE)
            };

            Assert.That(datagram, Is.EqualTo(expected));
        }

        // ------------------------------------------------------------------
        // パディング境界ケース
        // ------------------------------------------------------------------

        [TestCase("/ab")]   // 3文字 → 4バイト (パディング0)
        [TestCase("/abc")]  // 4文字 → 8バイト (NUL含めて次境界へ)
        [TestCase("/abcd")] // 5文字 → 8バイト
        public void AddressPaddingBoundaries_RoundTrip(string address)
        {
            var datagram = OscCodec.Encode(address, new object[] { 1 });

            Assert.That(datagram.Length % 4, Is.EqualTo(0));
            var msg = OscCodec.Decode(datagram);
            Assert.That(msg.Address, Is.EqualTo(address));
            Assert.That(msg.Args[0], Is.EqualTo(1));
        }

        [TestCase("")]          // 0 = 4n
        [TestCase("abc")]       // 3 = 4n-1
        [TestCase("abcd")]      // 4 = 4n
        [TestCase("abcde")]     // 5 = 4n+1
        [TestCase("abcdefgh")]  // 8 = 4n
        [TestCase("abcdefghi")] // 9 = 4n+1
        public void StringArgPaddingBoundaries_RoundTrip(string value)
        {
            var datagram = OscCodec.Encode("/s", new object[] { value });

            Assert.That(datagram.Length % 4, Is.EqualTo(0));
            var msg = OscCodec.Decode(datagram);
            Assert.That(msg.Args[0], Is.EqualTo(value));
        }

        [Test]
        public void MixedArgs_PreserveOrderAndTypes()
        {
            var datagram = OscCodec.Encode("/mix", new object[] { 1, 2L, 3.5f, "ok", -4 });
            var msg = OscCodec.Decode(datagram);

            Assert.That(msg.Args, Is.EqualTo(new object[] { 1, 2L, 3.5f, "ok", -4 }));
        }

        [Test]
        public void NoArgs_RoundTrips()
        {
            var msg = OscCodec.Decode(OscCodec.Encode("/ping", Array.Empty<object>()));

            Assert.That(msg.Address, Is.EqualTo("/ping"));
            Assert.That(msg.Args, Is.Empty);
        }

        [Test]
        public void NegativeValues_RoundTripBigEndian()
        {
            var msg = OscCodec.Decode(OscCodec.Encode("/neg", new object[] { -1, long.MinValue, -0.5f }));

            Assert.That(msg.Args[0], Is.EqualTo(-1));
            Assert.That(msg.Args[1], Is.EqualTo(long.MinValue));
            Assert.That(msg.Args[2], Is.EqualTo(-0.5f));
        }

        // ------------------------------------------------------------------
        // エンコード時の明確な例外
        // ------------------------------------------------------------------

        [Test]
        public void Encode_UnsupportedArgType_Throws()
        {
            Assert.Throws<ArgumentException>(() => OscCodec.Encode("/x", new object[] { 1.0 }));    // double 非対応
            Assert.Throws<ArgumentException>(() => OscCodec.Encode("/x", new object[] { true }));   // bool 非対応
            Assert.Throws<ArgumentException>(() => OscCodec.Encode("/x", new object?[] { null }!)); // null 非対応
        }

        [Test]
        public void Encode_InvalidAddress_Throws()
        {
            Assert.Throws<ArgumentException>(() => OscCodec.Encode("hit", Array.Empty<object>())); // '/' 始まりでない
            Assert.Throws<ArgumentException>(() => OscCodec.Encode("", Array.Empty<object>()));
            Assert.Throws<ArgumentException>(() => OscCodec.Encode("/あ", Array.Empty<object>())); // 非ASCII
        }

        [Test]
        public void Encode_NonAsciiStringArg_Throws()
        {
            Assert.Throws<ArgumentException>(() => OscCodec.Encode("/s", new object[] { "あいう" }));
        }

        // ------------------------------------------------------------------
        // デコード時の明確な例外 (不正データグラムの握りつぶし禁止)
        // ------------------------------------------------------------------

        [Test]
        public void Decode_EmptyOrUnalignedDatagram_Throws()
        {
            Assert.Throws<OscDecodeException>(() => OscCodec.Decode(Array.Empty<byte>()));
            Assert.Throws<OscDecodeException>(() => OscCodec.Decode(new byte[] { 0xFF, 0xFE, 0xFD })); // 4の倍数でない
        }

        [Test]
        public void Decode_MissingTypeTagString_Throws()
        {
            // "/a\0\0" のみで型タグ文字列がない
            var raw = new byte[] { 0x2F, 0x61, 0x00, 0x00 };
            var ex = Assert.Throws<OscDecodeException>(() => OscCodec.Decode(raw));
            Assert.That(ex!.Message, Does.Contain("型タグ"));
        }

        [Test]
        public void Decode_UnknownTypeTag_Throws()
        {
            // ",d" (float64) は非対応型タグ
            var raw = new byte[]
            {
                0x2F, 0x61, 0x00, 0x00,                         // "/a\0\0"
                0x2C, 0x64, 0x00, 0x00,                         // ",d\0\0"
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            };
            var ex = Assert.Throws<OscDecodeException>(() => OscCodec.Decode(raw));
            Assert.That(ex!.Message, Does.Contain("d"));
        }

        [Test]
        public void Decode_TruncatedArgument_Throws()
        {
            // ",ii" は引数 8 バイト必要だが 4 バイトしかない
            var raw = new byte[]
            {
                0x2F, 0x61, 0x00, 0x00, // "/a\0\0"
                0x2C, 0x69, 0x69, 0x00, // ",ii\0"
                0x00, 0x00, 0x00, 0x01,
            };
            Assert.Throws<OscDecodeException>(() => OscCodec.Decode(raw));
        }

        [Test]
        public void Decode_TrailingBytes_Throws()
        {
            var raw = new byte[]
            {
                0x2F, 0x61, 0x00, 0x00, // "/a\0\0"
                0x2C, 0x69, 0x00, 0x00, // ",i\0\0"
                0x00, 0x00, 0x00, 0x01, // int32
                0x00, 0x00, 0x00, 0x00, // 余分な 4 バイト
            };
            Assert.Throws<OscDecodeException>(() => OscCodec.Decode(raw));
        }

        [Test]
        public void Decode_Bundle_Throws()
        {
            // "#bundle\0" — バンドルは仕様外 (単一メッセージのみ)
            var raw = new byte[] { 0x23, 0x62, 0x75, 0x6E, 0x64, 0x6C, 0x65, 0x00 };
            var ex = Assert.Throws<OscDecodeException>(() => OscCodec.Decode(raw));
            Assert.That(ex!.Message, Does.Contain("バンドル"));
        }

        [Test]
        public void Decode_NullDatagram_ThrowsArgumentNull()
        {
            Assert.Throws<ArgumentNullException>(() => OscCodec.Decode(null!));
        }
    }
}
