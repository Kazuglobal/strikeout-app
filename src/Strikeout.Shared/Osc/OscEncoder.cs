using System.Buffers.Binary;
using System.Text;

namespace Strikeout.Shared.Osc;

/// <summary>
/// Encodes an <see cref="OscMessage"/> into OSC 1.0 binary wire format:
/// address (OSC-string) + type-tag string (OSC-string, starts with ',') + arguments
/// (big-endian, in the type-tag order). OSC-strings are ASCII, null-terminated, and
/// zero-padded so the total length is a multiple of 4 bytes.
/// </summary>
public static class OscEncoder
{
    public static byte[] Encode(OscMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        using var stream = new MemoryStream();

        WriteOscString(stream, message.Address);
        WriteOscString(stream, BuildTypeTagString(message.Arguments));

        foreach (var argument in message.Arguments)
        {
            WriteArgument(stream, argument);
        }

        return stream.ToArray();
    }

    private static string BuildTypeTagString(IReadOnlyList<OscArgument> arguments)
    {
        var tags = new StringBuilder(arguments.Count + 1);
        tags.Append(',');
        foreach (var argument in arguments)
        {
            tags.Append(argument.TypeTag);
        }

        return tags.ToString();
    }

    private static void WriteArgument(Stream stream, OscArgument argument)
    {
        switch (argument.Type)
        {
            case OscArgType.Int32:
                WriteInt32(stream, argument.AsInt32());
                break;
            case OscArgType.Float32:
                WriteFloat32(stream, argument.AsFloat32());
                break;
            case OscArgType.Int64:
                WriteInt64(stream, argument.AsInt64());
                break;
            case OscArgType.String:
                WriteOscString(stream, argument.AsString());
                break;
            default:
                throw new InvalidOperationException($"Unsupported OSC argument type '{argument.Type}'.");
        }
    }

    private static void WriteInt32(Stream stream, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        stream.Write(buffer);
    }

    private static void WriteInt64(Stream stream, long value)
    {
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(buffer, value);
        stream.Write(buffer);
    }

    private static void WriteFloat32(Stream stream, float value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, BitConverter.SingleToInt32Bits(value));
        stream.Write(buffer);
    }

    /// <summary>Writes an ASCII string, null-terminated and zero-padded to a 4-byte boundary.</summary>
    private static void WriteOscString(Stream stream, string value)
    {
        var bytes = Encoding.ASCII.GetBytes(value);
        var paddedLength = PadTo4(bytes.Length + 1); // +1 guarantees at least one null terminator
        var buffer = new byte[paddedLength]; // zero-initialized: remaining bytes are the null padding
        Array.Copy(bytes, buffer, bytes.Length);
        stream.Write(buffer, 0, buffer.Length);
    }

    private static int PadTo4(int length) => (length + 3) / 4 * 4;
}
