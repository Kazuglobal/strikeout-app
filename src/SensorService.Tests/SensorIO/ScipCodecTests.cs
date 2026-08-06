using StrikeOut.SensorService.SensorIO;
using Xunit;

namespace StrikeOut.SensorService.Tests.SensorIO;

/// <summary>ScipCodec の単体テスト (エンコード / チェックサム / コマンド生成 / 応答パース)。</summary>
public class ScipCodecTests
{
    // ---- 6bit 文字エンコード / デコード ----------------------------------

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1234, 2)]
    [InlineData(4095, 2)]      // 2文字の最大値 (12bit)
    [InlineData(0, 3)]
    [InlineData(5008, 3)]
    [InlineData(65535, 3)]
    [InlineData(262143, 3)]    // 3文字の最大値 (18bit)
    [InlineData(0, 4)]
    [InlineData(123456, 4)]
    [InlineData(16777215, 4)]  // 4文字の最大値 (24bit)
    public void EncodeDecode_RoundTrips(int value, int charCount)
    {
        string encoded = ScipCodec.EncodeValue(value, charCount);

        Assert.Equal(charCount, encoded.Length);
        Assert.Equal(value, ScipCodec.DecodeValue(encoded));
    }

    [Fact]
    public void Encode_KnownVector_1234_Is_CB()
    {
        // SCIP2.0 仕様書の代表例: 1234 = 010011_010010 → 0x13+0x30='C', 0x12+0x30='B'
        Assert.Equal("CB", ScipCodec.EncodeValue(1234, 2));
        Assert.Equal(1234, ScipCodec.DecodeValue("CB"));
    }

    [Fact]
    public void Encode_KnownVector_5008_3Chars()
    {
        // 5008 = 000001_001110_010000 → '1' '>' '@'
        Assert.Equal("1>@", ScipCodec.EncodeValue(5008, 3));
        Assert.Equal(5008, ScipCodec.DecodeValue("1>@"));
    }

    [Theory]
    [InlineData(4096, 2)]      // 2文字の範囲超過
    [InlineData(262144, 3)]    // 3文字の範囲超過
    [InlineData(-1, 3)]
    public void Encode_OutOfRangeValue_Throws(int value, int charCount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ScipCodec.EncodeValue(value, charCount));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Encode_InvalidCharCount_Throws(int charCount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ScipCodec.EncodeValue(100, charCount));
    }

    [Theory]
    [InlineData("0/")]   // '/' = 0x2F は 0x30 未満
    [InlineData("0p")]   // 'p' = 0x70 は 0x6F 超過
    [InlineData("0")]    // 短すぎる
    [InlineData("00000")] // 長すぎる
    public void Decode_InvalidInput_ThrowsProtocolException(string encoded)
    {
        Assert.Throws<ScipProtocolException>(() => ScipCodec.DecodeValue(encoded));
    }

    // ---- チェックサム ----------------------------------------------------

    [Fact]
    public void ComputeChecksum_StatusLines_MatchScipSpec()
    {
        // "00" → 0x60 & 0x3F = 0x20 → +0x30 = 'P' / "99" → 0x72 & 0x3F = 0x32 → +0x30 = 'b'
        Assert.Equal('P', ScipCodec.ComputeChecksum("00"));
        Assert.Equal('b', ScipCodec.ComputeChecksum("99"));
    }

    [Theory]
    [InlineData("00P", "00")]
    [InlineData("99b", "99")]
    public void VerifyAndStripChecksum_ValidLine_ReturnsData(string line, string expectedData)
    {
        Assert.Equal(expectedData, ScipCodec.VerifyAndStripChecksum(line));
    }

    [Fact]
    public void VerifyAndStripChecksum_CorruptedChecksum_Throws()
    {
        Assert.Throws<ScipChecksumException>(() => ScipCodec.VerifyAndStripChecksum("00Q"));
    }

    [Fact]
    public void VerifyAndStripChecksum_CorruptedData_Throws()
    {
        // データ側 1 文字破損 ("00P" → "01P")
        Assert.Throws<ScipChecksumException>(() => ScipCodec.VerifyAndStripChecksum("01P"));
    }

    [Fact]
    public void VerifyAndStripChecksum_TooShortLine_Throws()
    {
        Assert.Throws<ScipProtocolException>(() => ScipCodec.VerifyAndStripChecksum("0"));
    }

    [Fact]
    public void AppendChecksum_RoundTripsWithVerify()
    {
        const string data = "0C0C0C0C";
        string line = ScipCodec.AppendChecksum(data);

        Assert.Equal(data, ScipCodec.VerifyAndStripChecksum(line));
    }

    // ---- コマンド生成 ----------------------------------------------------

    [Fact]
    public void BuildMd_MatchesDocs03Example()
    {
        // docs/03 §3.6.1: MD0180090000001 (開始180 / 終了900 / 間引き00 / 間隔0 / 回数01)
        Assert.Equal("MD0180090000001\n", ScipCodec.BuildMd(180, 900, 0, 0, 1));
    }

    [Fact]
    public void BuildMd_InfiniteScanCount_UsesDoubleZero()
    {
        Assert.Equal("MD0000108000000\n", ScipCodec.BuildMd(0, 1080, 0, 0, 0));
    }

    [Fact]
    public void BuildSimpleCommands_AreLfTerminated()
    {
        Assert.Equal("BM\n", ScipCodec.BuildBm());
        Assert.Equal("QT\n", ScipCodec.BuildQt());
        Assert.Equal("VV\n", ScipCodec.BuildVv());
        Assert.Equal("PP\n", ScipCodec.BuildPp());
        Assert.Equal("II\n", ScipCodec.BuildIi());
    }

    [Fact]
    public void BuildGd_FormatsStartEndGrouping()
    {
        Assert.Equal("GD0180090000\n", ScipCodec.BuildGd(180, 900, 0));
    }

    [Theory]
    [InlineData(-1, 900)]
    [InlineData(0, 1081)]
    [InlineData(900, 180)]  // 開始 > 終了
    [InlineData(540, 540)]  // 開始 = 終了
    public void BuildMd_InvalidStepRange_Throws(int start, int end)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ScipCodec.BuildMd(start, end, 0, 0, 0));
    }

    // ---- 応答パース (Ack) ------------------------------------------------

    [Fact]
    public void ParseAck_BmResponse_ReturnsEchoAndStatus()
    {
        var ack = ScipCodec.ParseAck(new[] { "BM", "00P" });

        Assert.Equal("BM", ack.Echo);
        Assert.Equal("00", ack.Status);
        Assert.True(ScipCodec.IsNormalStatus(ack.Status));
    }

    [Fact]
    public void ParseAck_CorruptedStatusChecksum_Throws()
    {
        Assert.Throws<ScipChecksumException>(() => ScipCodec.ParseAck(new[] { "BM", "00Q" }));
    }

    [Fact]
    public void ParseAck_TooFewLines_Throws()
    {
        Assert.Throws<ScipProtocolException>(() => ScipCodec.ParseAck(new[] { "BM" }));
    }

    [Theory]
    [InlineData("00", true)]
    [InlineData("99", true)]
    [InlineData("01", false)]
    [InlineData("10", false)]
    public void IsNormalStatus_Judges00And99(string status, bool expected)
    {
        Assert.Equal(expected, ScipCodec.IsNormalStatus(status));
    }

    // ---- 応答パース (MD データフレーム) ----------------------------------

    [Fact]
    public void ParseMdFrame_MultiLineData_ReassemblesDistances()
    {
        // 30 距離 × 3 文字 = 90 文字 → 64 文字 + 26 文字の 2 行に跨る
        ushort[] distances = BuildDistances(30, baseMm: 600, stepMm: 7);
        var lines = BuildMdFrameLines(100, 129, timestamp: 123456, distances);
        Assert.Equal(5, lines.Count); // echo + status + timestamp + データ2行

        var frame = ScipCodec.ParseMdFrame(lines);

        Assert.Equal(100, frame.StartStep);
        Assert.Equal(129, frame.EndStep);
        Assert.Equal("99", frame.Status);
        Assert.Equal(123456L, frame.SensorTimestamp);
        Assert.Equal(distances, frame.DistanceMm);
    }

    [Fact]
    public void ParseMdFrame_SingleLineData_Works()
    {
        ushort[] distances = BuildDistances(10, baseMm: 1000, stepMm: 100);
        var lines = BuildMdFrameLines(10, 19, timestamp: 25, distances);
        Assert.Equal(4, lines.Count); // データは 1 行 (30 文字)

        var frame = ScipCodec.ParseMdFrame(lines);

        Assert.Equal(distances, frame.DistanceMm);
        Assert.Equal(25L, frame.SensorTimestamp);
    }

    [Fact]
    public void ParseMdFrame_CorruptedDataLineChecksum_Throws()
    {
        var lines = BuildMdFrameLines(10, 19, timestamp: 25, BuildDistances(10, 1000, 100));
        string dataLine = lines[3];
        char corrupted = dataLine[^1] == '0' ? '1' : '0';
        lines[3] = dataLine[..^1] + corrupted;

        Assert.Throws<ScipChecksumException>(() => ScipCodec.ParseMdFrame(lines));
    }

    [Fact]
    public void ParseMdFrame_DistanceCountMismatch_Throws()
    {
        // echo は 30 ステップ (100..129) を宣言するが、データは 29 個しかない
        var lines = BuildMdFrameLines(100, 129, timestamp: 0, BuildDistances(29, 600, 7));

        var ex = Assert.Throws<ScipProtocolException>(() => ScipCodec.ParseMdFrame(lines));
        Assert.Contains("30", ex.Message);
    }

    [Fact]
    public void ParseMdFrame_DistanceAboveUShortMax_ClampsToMax()
    {
        // 3 文字エンコードの理論上限 262143 > ushort 上限。UST-10LX では発生しないが上限へ丸める。
        var lines = new List<string>
        {
            "MD0200020100000",
            ScipCodec.AppendChecksum("99"),
            ScipCodec.AppendChecksum(ScipCodec.EncodeValue(0, 4)),
            ScipCodec.AppendChecksum(
                ScipCodec.EncodeValue(70000, 3) + ScipCodec.EncodeValue(500, 3)),
        };

        var frame = ScipCodec.ParseMdFrame(lines);

        Assert.Equal(new ushort[] { 65535, 500 }, frame.DistanceMm);
    }

    [Fact]
    public void ParseMdFrame_NonMdEcho_Throws()
    {
        var lines = new List<string> { "QT", ScipCodec.AppendChecksum("00"), ScipCodec.AppendChecksum("0000") };

        Assert.Throws<ScipProtocolException>(() => ScipCodec.ParseMdFrame(lines));
    }

    [Fact]
    public void ParseMdFrame_DataLengthNotMultipleOf3_Throws()
    {
        var lines = new List<string>
        {
            "MD0010001100000",
            ScipCodec.AppendChecksum("99"),
            ScipCodec.AppendChecksum(ScipCodec.EncodeValue(0, 4)),
            ScipCodec.AppendChecksum("0000"), // 4 文字 = 3 の倍数でない
        };

        Assert.Throws<ScipProtocolException>(() => ScipCodec.ParseMdFrame(lines));
    }

    // ---- テストデータ生成 ------------------------------------------------

    private static ushort[] BuildDistances(int count, int baseMm, int stepMm)
    {
        var distances = new ushort[count];
        for (int i = 0; i < count; i++)
        {
            distances[i] = (ushort)(baseMm + (i * stepMm));
        }

        return distances;
    }

    /// <summary>MD 応答 1 ブロック分の行群 (空行終端は含まない) を SCIP 仕様どおりに組み立てる。</summary>
    internal static List<string> BuildMdFrameLines(int start, int end, int timestamp, ushort[] distances)
    {
        var lines = new List<string>
        {
            $"MD{start:D4}{end:D4}00000",
            ScipCodec.AppendChecksum("99"),
            ScipCodec.AppendChecksum(ScipCodec.EncodeValue(timestamp, 4)),
        };

        string data = string.Concat(distances.Select(d => ScipCodec.EncodeValue(d, 3)));
        for (int i = 0; i < data.Length; i += ScipCodec.MaxDataCharsPerLine)
        {
            int chunkLength = Math.Min(ScipCodec.MaxDataCharsPerLine, data.Length - i);
            lines.Add(ScipCodec.AppendChecksum(data.Substring(i, chunkLength)));
        }

        return lines;
    }
}
