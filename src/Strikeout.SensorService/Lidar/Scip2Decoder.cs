namespace Strikeout.SensorService.Lidar;

/// <summary>
/// Decodes SCIP2.0 wire encoding shared by the "MD"/"MS"/"GD" family of Hokuyo range
/// commands: distance values are packed 3 characters per value (18-bit big-endian, each
/// character holding 6 bits by subtracting the 0x30 offset), and each transmitted line is
/// terminated by a checksum character validating the preceding characters on that line.
/// Pure bit/byte math only; no socket or protocol-sequencing concerns live here (see
/// <see cref="Scip2LidarSource"/> for that).
/// </summary>
public static class Scip2Decoder
{
    private const int CharOffset = 0x30;
    private const int SixBitMask = 0x3F;

    /// <summary>Decodes one SCIP2.0 3-character distance field into millimeters (0-262143mm, 18-bit).</summary>
    public static int DecodeDistanceMm(ReadOnlySpan<char> threeChars)
    {
        if (threeChars.Length != 3)
        {
            throw new ArgumentException("SCIP2.0 distance field must be exactly 3 characters.", nameof(threeChars));
        }

        var b0 = threeChars[0] - CharOffset;
        var b1 = threeChars[1] - CharOffset;
        var b2 = threeChars[2] - CharOffset;
        return (b0 << 12) | (b1 << 6) | b2;
    }

    /// <summary>
    /// Verifies a SCIP2.0 line checksum: the last character is the checksum for every
    /// preceding character on the line, computed as the low 6 bits of the sum of their raw
    /// (un-decoded) character codes, plus the 0x30 offset.
    /// </summary>
    public static bool VerifyChecksum(ReadOnlySpan<char> lineWithChecksum)
    {
        if (lineWithChecksum.Length < 1)
        {
            return false;
        }

        var data = lineWithChecksum[..^1];
        var expected = lineWithChecksum[^1];

        var sum = 0;
        foreach (var c in data)
        {
            sum += c;
        }

        var actual = (char)((sum & SixBitMask) + CharOffset);
        return actual == expected;
    }

    /// <summary>
    /// Decodes one full SCIP2.0 data line (a run of 3-character distance fields followed by
    /// a trailing checksum character) into its millimeter distance values, verifying the
    /// checksum first.
    /// </summary>
    /// <exception cref="InvalidDataException">The line's checksum does not match its content,
    /// or its data portion is not a whole number of 3-character fields.</exception>
    public static IReadOnlyList<int> DecodeDistanceLine(string lineWithChecksum)
    {
        ArgumentNullException.ThrowIfNull(lineWithChecksum);

        if (lineWithChecksum.Length == 0)
        {
            return Array.Empty<int>();
        }

        if (!VerifyChecksum(lineWithChecksum))
        {
            throw new InvalidDataException($"SCIP2.0 checksum mismatch for line '{lineWithChecksum}'.");
        }

        var data = lineWithChecksum.AsSpan(0, lineWithChecksum.Length - 1);
        if (data.Length % 3 != 0)
        {
            throw new InvalidDataException(
                $"SCIP2.0 data line length ({data.Length} chars, excluding checksum) is not a multiple of 3.");
        }

        var count = data.Length / 3;
        var result = new int[count];
        for (var i = 0; i < count; i++)
        {
            result[i] = DecodeDistanceMm(data.Slice(i * 3, 3));
        }

        return result;
    }
}
