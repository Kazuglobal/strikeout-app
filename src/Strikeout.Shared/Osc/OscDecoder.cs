using System.Buffers.Binary;
using System.Text;

namespace Strikeout.Shared.Osc;

/// <summary>
/// Decodes OSC 1.0 binary wire format into an <see cref="OscMessage"/>.
/// OSC bundles (<c>#bundle</c>) are intentionally not supported; the input
/// is always interpreted as a single message.
/// </summary>
public static class OscDecoder
{
    /// <summary>Decodes a single OSC message from its binary wire representation.</summary>
    public static OscMessage Decode(ReadOnlySpan<byte> data)
    {
        var offset = 0;

        var address = ReadOscString(data, ref offset);
        if (address.Length == 0 || address[0] != '/')
        {
            throw new FormatException("OSC message address must be non-empty and start with '/'.");
        }

        var typeTagString = ReadOscString(data, ref offset);
        if (typeTagString.Length == 0 || typeTagString[0] != ',')
        {
            throw new FormatException("OSC message is missing a valid type-tag string (must start with ',').");
        }

        var tags = typeTagString.AsSpan(1);
        var arguments = new List<OscArgument>(tags.Length);
        foreach (var tag in tags)
        {
            arguments.Add(ReadArgument(data, ref offset, tag));
        }

        return new OscMessage(address, arguments);
    }

    /// <summary>
    /// Decodes the buffer into a list of messages. Bundles are unsupported, so this
    /// always yields exactly one message parsed from the whole buffer.
    /// </summary>
    public static IReadOnlyList<OscMessage> DecodeMessages(ReadOnlySpan<byte> data)
    {
        return new[] { Decode(data) };
    }

    private static OscArgument ReadArgument(ReadOnlySpan<byte> data, ref int offset, char tag) => tag switch
    {
        'i' => OscArgument.Int32(ReadInt32(data, ref offset)),
        'f' => OscArgument.Float32(ReadFloat32(data, ref offset)),
        'h' => OscArgument.Int64(ReadInt64(data, ref offset)),
        's' => OscArgument.String(ReadOscString(data, ref offset)),
        _ => throw new FormatException($"Unsupported OSC type tag '{tag}'.")
    };

    private static int ReadInt32(ReadOnlySpan<byte> data, ref int offset)
    {
        RequireBytes(data, offset, 4);
        var value = BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4));
        offset += 4;
        return value;
    }

    private static long ReadInt64(ReadOnlySpan<byte> data, ref int offset)
    {
        RequireBytes(data, offset, 8);
        var value = BinaryPrimitives.ReadInt64BigEndian(data.Slice(offset, 8));
        offset += 8;
        return value;
    }

    private static float ReadFloat32(ReadOnlySpan<byte> data, ref int offset)
    {
        RequireBytes(data, offset, 4);
        var bits = BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4));
        offset += 4;
        return BitConverter.Int32BitsToSingle(bits);
    }

    private static string ReadOscString(ReadOnlySpan<byte> data, ref int offset)
    {
        var start = offset;
        var end = start;
        while (end < data.Length && data[end] != 0)
        {
            end++;
        }

        if (end >= data.Length)
        {
            throw new FormatException("OSC string is not null-terminated within the buffer.");
        }

        var value = Encoding.ASCII.GetString(data.Slice(start, end - start));
        var totalLength = PadTo4(end - start + 1);
        RequireBytes(data, start, totalLength);
        offset = start + totalLength;
        return value;
    }

    private static void RequireBytes(ReadOnlySpan<byte> data, int offset, int count)
    {
        if (offset + count > data.Length)
        {
            throw new FormatException("OSC message is truncated: not enough bytes remain to decode the next field.");
        }
    }

    private static int PadTo4(int length) => (length + 3) / 4 * 4;
}
