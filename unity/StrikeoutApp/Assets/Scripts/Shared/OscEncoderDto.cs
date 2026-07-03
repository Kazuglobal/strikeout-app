// /hit・/heartbeatスキーマは docs/10_canonical_decisions.md (10.1) の契約と一致させること。
// Unity側の独立実装。SensorService側 (Strikeout.Shared.Osc.OscEncoder) と別実装だが、同一のOSC 1.0
// ワイヤ形式（アドレス(OSC-string) + 型タグ文字列(","始まり) + ビッグエンディアン引数、4バイト境界へ
// ゼロパディング）になるよう仕様書の契約に厳密に従う。
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Strikeout.Networking.Osc
{
    /// <summary>
    /// Encodes an <see cref="OscMessageDto"/> into OSC 1.0 binary wire format. Used by
    /// <see cref="OscCommandSender"/> for the B-&gt;A control channel (/calib/*, /mode, /ping).
    /// </summary>
    public static class OscEncoderDto
    {
        public static byte[] Encode(OscMessageDto message)
        {
            if (message == null)
            {
                throw new ArgumentNullException(nameof(message));
            }

            using var stream = new MemoryStream();

            WriteOscString(stream, message.Address);
            WriteOscString(stream, BuildTypeTagString(message));

            foreach (var argument in message.Arguments)
            {
                WriteArgument(stream, argument);
            }

            return stream.ToArray();
        }

        private static string BuildTypeTagString(OscMessageDto message)
        {
            var tags = new StringBuilder(message.Arguments.Count + 1);
            tags.Append(',');
            foreach (var argument in message.Arguments)
            {
                tags.Append(argument.TypeTag);
            }

            return tags.ToString();
        }

        private static void WriteArgument(Stream stream, OscArgumentDto argument)
        {
            switch (argument.Type)
            {
                case OscArgTypeDto.Int32:
                    WriteInt32(stream, argument.AsInt32());
                    break;
                case OscArgTypeDto.Float32:
                    WriteFloat32(stream, argument.AsFloat32());
                    break;
                case OscArgTypeDto.Int64:
                    WriteInt64(stream, argument.AsInt64());
                    break;
                case OscArgTypeDto.String:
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
            var bytes = Encoding.ASCII.GetBytes(value ?? string.Empty);
            var paddedLength = PadTo4(bytes.Length + 1); // +1 guarantees at least one null terminator
            var buffer = new byte[paddedLength]; // zero-initialized: remaining bytes are the null padding
            Array.Copy(bytes, buffer, bytes.Length);
            stream.Write(buffer, 0, buffer.Length);
        }

        private static int PadTo4(int length) => (length + 3) / 4 * 4;
    }
}
