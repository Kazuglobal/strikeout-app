// /hit・/heartbeatスキーマは docs/10_canonical_decisions.md (10.1) の契約と一致させること。
// Unity側の独立実装。SensorService側 (Strikeout.Shared.Osc.OscDecoder) と別実装だが同一のOSC 1.0
// ワイヤ形式をデコードする。OSCバンドル(#bundle)は非対応（本契約では単一メッセージのみ使用）。
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Strikeout.Networking.Osc
{
    /// <summary>
    /// Decodes OSC 1.0 binary wire format into an <see cref="OscMessageDto"/>. Used by
    /// <see cref="OscUdpReceiver"/> to decode incoming <c>/hit</c>/<c>/heartbeat</c> packets on the
    /// A-&gt;B channel (127.0.0.1:9100).
    /// </summary>
    public static class OscDecoderDto
    {
        /// <summary>Decodes a single OSC message from its binary wire representation.</summary>
        public static OscMessageDto Decode(ReadOnlySpan<byte> data)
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
            var arguments = new List<OscArgumentDto>(tags.Length);
            foreach (var tag in tags)
            {
                arguments.Add(ReadArgument(data, ref offset, tag));
            }

            return new OscMessageDto(address, arguments);
        }

        public static OscMessageDto Decode(byte[] data) => Decode((ReadOnlySpan<byte>)data);

        private static OscArgumentDto ReadArgument(ReadOnlySpan<byte> data, ref int offset, char tag) => tag switch
        {
            'i' => OscArgumentDto.Int32(ReadInt32(data, ref offset)),
            'f' => OscArgumentDto.Float32(ReadFloat32(data, ref offset)),
            'h' => OscArgumentDto.Int64(ReadInt64(data, ref offset)),
            's' => OscArgumentDto.String(ReadOscString(data, ref offset)),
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
}
