using StrikeOut.SensorService.Osc;
using Xunit;

namespace StrikeOut.SensorService.Tests.Osc;

/// <summary>
/// OscCodec のエンコード/デコード仕様テスト。
/// 正典: docs/10 §10.1 ICD (/hit 9引数、/heartbeat 3引数)、OSC 1.0 (ビッグエンディアン・4バイト境界)。
/// </summary>
public class OscCodecTests
{
    // ------------------------------------------------------------------
    // ICD メッセージの往復 (docs/10 §10.1)
    // ------------------------------------------------------------------

    [Fact]
    public void Hit_NineIcdArgs_RoundTrips()
    {
        // ICD 順: i seq, h t_capture_ms, i u, i v, i x_wall_mm, i y_wall_mm, i cell, i cluster_size, f confidence
        var args = new object[] { 7, 123_456_789L, 960, 600, 2700, 1500, 4, 3, 0.75f };

        var datagram = OscCodec.Encode("/hit", args);
        var msg = OscCodec.Decode(datagram);

        Assert.Equal("/hit", msg.Address);
        Assert.Equal(9, msg.Args.Count);
        Assert.Equal(7, Assert.IsType<int>(msg.Args[0]));
        Assert.Equal(123_456_789L, Assert.IsType<long>(msg.Args[1]));
        Assert.Equal(960, Assert.IsType<int>(msg.Args[2]));
        Assert.Equal(600, Assert.IsType<int>(msg.Args[3]));
        Assert.Equal(2700, Assert.IsType<int>(msg.Args[4]));
        Assert.Equal(1500, Assert.IsType<int>(msg.Args[5]));
        Assert.Equal(4, Assert.IsType<int>(msg.Args[6]));
        Assert.Equal(3, Assert.IsType<int>(msg.Args[7]));
        Assert.Equal(0.75f, Assert.IsType<float>(msg.Args[8]));
    }

    [Fact]
    public void Heartbeat_ThreeIcdArgs_RoundTrips()
    {
        // docs/10 §10.1: /heartbeat 引数順 = i seq, h t_ms, i sensor_state (2 = Streaming)
        var datagram = OscCodec.Encode("/heartbeat", new object[] { 42, 987_654_321L, 2 });
        var msg = OscCodec.Decode(datagram);

        Assert.Equal("/heartbeat", msg.Address);
        Assert.Equal(3, msg.Args.Count);
        Assert.Equal(42, Assert.IsType<int>(msg.Args[0]));
        Assert.Equal(987_654_321L, Assert.IsType<long>(msg.Args[1]));
        Assert.Equal(2, Assert.IsType<int>(msg.Args[2]));
    }

    // ------------------------------------------------------------------
    // バイト列の正確性 (ビッグエンディアン / パディング)
    // ------------------------------------------------------------------

    [Fact]
    public void Encode_Int32_ProducesBigEndianWithPadding()
    {
        // "/ab" = 3文字 + NUL = 4 (追加パディングなし)、",i" = 2文字 + NUL + 1パディング = 4
        var datagram = OscCodec.Encode("/ab", new object[] { 0x01020304 });

        Assert.Equal(
            new byte[]
            {
                0x2F, 0x61, 0x62, 0x00,             // "/ab\0"
                0x2C, 0x69, 0x00, 0x00,             // ",i\0\0"
                0x01, 0x02, 0x03, 0x04,             // int32 BE
            },
            datagram);
    }

    [Fact]
    public void Encode_Float32_ProducesBigEndian()
    {
        // 1.5f = 0x3FC00000
        var datagram = OscCodec.Encode("/f", new object[] { 1.5f });

        Assert.Equal(
            new byte[]
            {
                0x2F, 0x66, 0x00, 0x00,             // "/f\0\0"
                0x2C, 0x66, 0x00, 0x00,             // ",f\0\0"
                0x3F, 0xC0, 0x00, 0x00,             // float32 BE
            },
            datagram);
    }

    [Fact]
    public void Encode_Int64_ProducesBigEndian()
    {
        var datagram = OscCodec.Encode("/h", new object[] { 0x0102030405060708L });

        Assert.Equal(
            new byte[]
            {
                0x2F, 0x68, 0x00, 0x00,             // "/h\0\0"
                0x2C, 0x68, 0x00, 0x00,             // ",h\0\0"
                0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
            },
            datagram);
    }

    [Fact]
    public void Encode_StringArg_IsNulTerminatedAndPadded()
    {
        var datagram = OscCodec.Encode("/s", new object[] { "ab" });

        Assert.Equal(
            new byte[]
            {
                0x2F, 0x73, 0x00, 0x00,             // "/s\0\0"
                0x2C, 0x73, 0x00, 0x00,             // ",s\0\0"
                0x61, 0x62, 0x00, 0x00,             // "ab\0" + 1パディング
            },
            datagram);
    }

    // ------------------------------------------------------------------
    // パディング境界ケース
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("/ab")]   // 3文字 → 4バイト (パディング0)
    [InlineData("/abc")]  // 4文字 → 8バイト (NUL含めて次境界へ)
    [InlineData("/abcd")] // 5文字 → 8バイト
    public void AddressPaddingBoundaries_RoundTrip(string address)
    {
        var datagram = OscCodec.Encode(address, new object[] { 1 });

        Assert.Equal(0, datagram.Length % 4);
        var msg = OscCodec.Decode(datagram);
        Assert.Equal(address, msg.Address);
        Assert.Equal(1, Assert.IsType<int>(msg.Args[0]));
    }

    [Theory]
    [InlineData("")]          // 0 = 4n
    [InlineData("abc")]       // 3 = 4n-1
    [InlineData("abcd")]      // 4 = 4n
    [InlineData("abcde")]     // 5 = 4n+1
    [InlineData("abcdefg")]   // 7 = 4n-1
    [InlineData("abcdefgh")]  // 8 = 4n
    [InlineData("abcdefghi")] // 9 = 4n+1
    public void StringArgPaddingBoundaries_RoundTrip(string value)
    {
        var datagram = OscCodec.Encode("/s", new object[] { value });

        Assert.Equal(0, datagram.Length % 4);
        var msg = OscCodec.Decode(datagram);
        Assert.Equal(value, Assert.IsType<string>(msg.Args[0]));
    }

    [Fact]
    public void MixedArgs_PreserveOrderAndTypes()
    {
        var datagram = OscCodec.Encode("/mix", new object[] { 1, 2L, 3.5f, "ok", -4 });
        var msg = OscCodec.Decode(datagram);

        Assert.Equal(new object[] { 1, 2L, 3.5f, "ok", -4 }, msg.Args);
    }

    [Fact]
    public void NoArgs_RoundTrips()
    {
        var msg = OscCodec.Decode(OscCodec.Encode("/ping", Array.Empty<object>()));

        Assert.Equal("/ping", msg.Address);
        Assert.Empty(msg.Args);
    }

    // ------------------------------------------------------------------
    // エンコード時の明確な例外
    // ------------------------------------------------------------------

    [Fact]
    public void Encode_UnsupportedArgType_Throws()
    {
        Assert.Throws<ArgumentException>(() => OscCodec.Encode("/x", new object[] { 1.0 }));    // double 非対応
        Assert.Throws<ArgumentException>(() => OscCodec.Encode("/x", new object[] { true }));   // bool 非対応
        Assert.Throws<ArgumentException>(() => OscCodec.Encode("/x", new object?[] { null }!)); // null 非対応
    }

    [Fact]
    public void Encode_InvalidAddress_Throws()
    {
        Assert.Throws<ArgumentException>(() => OscCodec.Encode("hit", Array.Empty<object>())); // '/' 始まりでない
        Assert.Throws<ArgumentException>(() => OscCodec.Encode("", Array.Empty<object>()));
        Assert.Throws<ArgumentException>(() => OscCodec.Encode("/あ", Array.Empty<object>())); // 非ASCII
    }

    [Fact]
    public void Encode_NonAsciiStringArg_Throws()
    {
        Assert.Throws<ArgumentException>(() => OscCodec.Encode("/s", new object[] { "あいう" }));
    }

    // ------------------------------------------------------------------
    // デコード時の明確な例外 (不正データグラムの握りつぶし禁止)
    // ------------------------------------------------------------------

    [Fact]
    public void Decode_EmptyOrUnalignedDatagram_Throws()
    {
        Assert.Throws<OscDecodeException>(() => OscCodec.Decode(Array.Empty<byte>()));
        Assert.Throws<OscDecodeException>(() => OscCodec.Decode(new byte[] { 0xFF, 0xFE, 0xFD })); // 4の倍数でない
    }

    [Fact]
    public void Decode_MissingTypeTagString_Throws()
    {
        // "/a\0\0" のみで型タグ文字列がない
        var raw = new byte[] { 0x2F, 0x61, 0x00, 0x00 };
        var ex = Assert.Throws<OscDecodeException>(() => OscCodec.Decode(raw));
        Assert.Contains("型タグ", ex.Message);
    }

    [Fact]
    public void Decode_TypeTagWithoutComma_Throws()
    {
        // 型タグ文字列 "i" (',' 始まりでない)
        var raw = new byte[]
        {
            0x2F, 0x61, 0x00, 0x00, // "/a\0\0"
            0x69, 0x00, 0x00, 0x00, // "i\0\0\0"
        };
        Assert.Throws<OscDecodeException>(() => OscCodec.Decode(raw));
    }

    [Fact]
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
        Assert.Contains("d", ex.Message);
    }

    [Fact]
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

    [Fact]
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

    [Fact]
    public void Decode_Bundle_Throws()
    {
        // "#bundle\0" — バンドルは仕様外 (単一メッセージのみ)
        var raw = new byte[] { 0x23, 0x62, 0x75, 0x6E, 0x64, 0x6C, 0x65, 0x00 };
        var ex = Assert.Throws<OscDecodeException>(() => OscCodec.Decode(raw));
        Assert.Contains("バンドル", ex.Message);
    }

    [Fact]
    public void Decode_AddressNotStartingWithSlash_Throws()
    {
        var raw = new byte[]
        {
            0x61, 0x62, 0x63, 0x00, // "abc\0"
            0x2C, 0x00, 0x00, 0x00, // ",\0\0\0"
        };
        Assert.Throws<OscDecodeException>(() => OscCodec.Decode(raw));
    }

    [Fact]
    public void Decode_NullDatagram_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() => OscCodec.Decode(null!));
    }
}
