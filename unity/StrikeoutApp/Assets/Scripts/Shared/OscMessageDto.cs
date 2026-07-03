// /hit・/heartbeatスキーマは docs/10_canonical_decisions.md (10.1) の契約と一致させること。
// Unity側の独立実装（Strikeout.Shared は別ランタイムのため参照不可）。OSC 1.0 のワイヤ形式
// （アドレス＋型タグ ","+"i"/"f"/"h"/"s"＋ビッグエンディアン引数、4バイトパディング）に厳密に従う。
using System;
using System.Collections.Generic;

namespace Strikeout.Networking.Osc
{
    /// <summary>OSC 1.0 argument type tags supported by this codec.</summary>
    public enum OscArgTypeDto
    {
        Int32,
        Float32,
        Int64,
        String
    }

    /// <summary>
    /// Immutable, typed OSC argument. Only one of the backing values is meaningful, selected by
    /// <see cref="Type"/>; construct via the static factory methods.
    /// </summary>
    public readonly struct OscArgumentDto
    {
        private readonly int _intValue;
        private readonly float _floatValue;
        private readonly long _longValue;
        private readonly string _stringValue;

        public OscArgTypeDto Type { get; }

        private OscArgumentDto(OscArgTypeDto type, int intValue, float floatValue, long longValue, string stringValue)
        {
            Type = type;
            _intValue = intValue;
            _floatValue = floatValue;
            _longValue = longValue;
            _stringValue = stringValue;
        }

        public static OscArgumentDto Int32(int value) => new OscArgumentDto(OscArgTypeDto.Int32, value, 0f, 0L, null);

        public static OscArgumentDto Float32(float value) => new OscArgumentDto(OscArgTypeDto.Float32, 0, value, 0L, null);

        public static OscArgumentDto Int64(long value) => new OscArgumentDto(OscArgTypeDto.Int64, 0, 0f, value, null);

        public static OscArgumentDto String(string value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            return new OscArgumentDto(OscArgTypeDto.String, 0, 0f, 0L, value);
        }

        public int AsInt32() => Type == OscArgTypeDto.Int32
            ? _intValue
            : throw new InvalidOperationException($"OSC argument is {Type}, not Int32.");

        public float AsFloat32() => Type == OscArgTypeDto.Float32
            ? _floatValue
            : throw new InvalidOperationException($"OSC argument is {Type}, not Float32.");

        public long AsInt64() => Type == OscArgTypeDto.Int64
            ? _longValue
            : throw new InvalidOperationException($"OSC argument is {Type}, not Int64.");

        public string AsString() => Type == OscArgTypeDto.String
            ? _stringValue
            : throw new InvalidOperationException($"OSC argument is {Type}, not String.");

        /// <summary>OSC type tag character ('i', 'f', 'h', 's') as used in the type-tag string.</summary>
        public char TypeTag => Type switch
        {
            OscArgTypeDto.Int32 => 'i',
            OscArgTypeDto.Float32 => 'f',
            OscArgTypeDto.Int64 => 'h',
            OscArgTypeDto.String => 's',
            _ => throw new InvalidOperationException($"Unknown OSC argument type '{Type}'.")
        };
    }

    /// <summary>
    /// Immutable model of an OSC message: an address pattern plus an ordered, typed argument list.
    /// OSC bundles (<c>#bundle</c>) are intentionally not modeled.
    /// </summary>
    public sealed class OscMessageDto
    {
        public string Address { get; }

        public IReadOnlyList<OscArgumentDto> Arguments { get; }

        public OscMessageDto(string address, IReadOnlyList<OscArgumentDto> arguments)
        {
            if (string.IsNullOrEmpty(address) || address[0] != '/')
            {
                throw new ArgumentException("OSC address must be non-empty and start with '/'.", nameof(address));
            }

            Arguments = arguments ?? throw new ArgumentNullException(nameof(arguments));
            Address = address;
        }
    }
}
