using Strikeout.SensorService.Lidar;
using Xunit;

namespace Strikeout.SensorService.Tests.LidarTests;

// Test vectors below are hand-derived from the SCIP2.0 encoding rule described in
// docs/10_canonical_decisions.md (10.7 implementation notes) and this project's task
// contract: each of 3 characters holds 6 bits (raw char code minus 0x30), most significant
// character first, combined into an 18-bit millimeter distance; each transmitted line ends
// with a checksum character equal to (sum of the raw char codes of the preceding characters,
// low 6 bits) + 0x30. Working through the bit math independently of the implementation:
//
//   1000mm = 0b00_0000_0011_1110_1000 (18 bits) split into three 6-bit groups:
//     000000=0, 001111=15, 101000=40  ->  chars '0'(0x30+0), '?'(0x30+15), 'X'(0x30+40)
//   so "0?X" decodes to 1000mm.
//
//   checksum of the 6-char data run "0?X0?X" (two 1000mm points back to back):
//     sum('0')+sum('?')+sum('X')+sum('0')+sum('?')+sum('X') = 48+63+88+48+63+88 = 398
//     398 & 0x3F = 14  ->  checksum char = 0x30+14 = '>'
//   so the full line "0?X0?X>" verifies and decodes to [1000, 1000].
public class Scip2DecoderTests
{
    [Theory]
    [InlineData("000", 0)]
    [InlineData("0?X", 1000)]
    [InlineData("ooo", 262143)] // all-63 (max 6-bit value per char) => max 18-bit distance
    public void DecodeDistanceMm_KnownEncodings_ReturnsExpectedMillimeters(string chars, int expectedMm)
    {
        Assert.Equal(expectedMm, Scip2Decoder.DecodeDistanceMm(chars));
    }

    [Fact]
    public void DecodeDistanceMm_WrongLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => Scip2Decoder.DecodeDistanceMm("0?"));
    }

    [Fact]
    public void VerifyChecksum_MatchingChecksumChar_ReturnsTrue()
    {
        Assert.True(Scip2Decoder.VerifyChecksum("0?X0?X>"));
    }

    [Fact]
    public void VerifyChecksum_TamperedChecksumChar_ReturnsFalse()
    {
        Assert.False(Scip2Decoder.VerifyChecksum("0?X0?X?"));
    }

    [Fact]
    public void DecodeDistanceLine_KnownTwoPointLine_ReturnsBothDistances()
    {
        var distances = Scip2Decoder.DecodeDistanceLine("0?X0?X>");

        Assert.Equal(new[] { 1000, 1000 }, distances);
    }

    [Fact]
    public void DecodeDistanceLine_EmptyLine_ReturnsEmpty()
    {
        Assert.Empty(Scip2Decoder.DecodeDistanceLine(string.Empty));
    }

    [Fact]
    public void DecodeDistanceLine_BadChecksum_Throws()
    {
        Assert.Throws<InvalidDataException>(() => Scip2Decoder.DecodeDistanceLine("0?X0?X?"));
    }

    [Fact]
    public void DecodeDistanceLine_DataLengthNotMultipleOfThree_Throws()
    {
        // 4 data chars (not a multiple of 3) + a checksum char computed for those 4 chars.
        const string data = "0?X0";
        var sum = data.Sum(c => c);
        var checksumChar = (char)((sum & 0x3F) + 0x30);
        var line = data + checksumChar;

        Assert.Throws<InvalidDataException>(() => Scip2Decoder.DecodeDistanceLine(line));
    }
}
