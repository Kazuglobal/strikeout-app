namespace Strikeout.Shared.Osc;

/// <summary>
/// OSC 1.0 argument type tags supported by this codec.
/// </summary>
public enum OscArgType
{
    Int32,
    Float32,
    Int64,
    String
}

/// <summary>
/// Immutable, typed OSC argument. Only one of the backing values is meaningful,
/// selected by <see cref="Type"/>; construct via the static factory methods.
/// </summary>
public readonly struct OscArgument
{
    private readonly int _intValue;
    private readonly float _floatValue;
    private readonly long _longValue;
    private readonly string? _stringValue;

    public OscArgType Type { get; }

    private OscArgument(OscArgType type, int intValue, float floatValue, long longValue, string? stringValue)
    {
        Type = type;
        _intValue = intValue;
        _floatValue = floatValue;
        _longValue = longValue;
        _stringValue = stringValue;
    }

    public static OscArgument Int32(int value) => new(OscArgType.Int32, value, 0f, 0L, null);

    public static OscArgument Float32(float value) => new(OscArgType.Float32, 0, value, 0L, null);

    public static OscArgument Int64(long value) => new(OscArgType.Int64, 0, 0f, value, null);

    public static OscArgument String(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new OscArgument(OscArgType.String, 0, 0f, 0L, value);
    }

    public int AsInt32() => Type == OscArgType.Int32
        ? _intValue
        : throw new InvalidOperationException($"OSC argument is {Type}, not Int32.");

    public float AsFloat32() => Type == OscArgType.Float32
        ? _floatValue
        : throw new InvalidOperationException($"OSC argument is {Type}, not Float32.");

    public long AsInt64() => Type == OscArgType.Int64
        ? _longValue
        : throw new InvalidOperationException($"OSC argument is {Type}, not Int64.");

    public string AsString() => Type == OscArgType.String
        ? _stringValue!
        : throw new InvalidOperationException($"OSC argument is {Type}, not String.");

    /// <summary>OSC type tag character ('i', 'f', 'h', 's') as used in the type-tag string.</summary>
    public char TypeTag => Type switch
    {
        OscArgType.Int32 => 'i',
        OscArgType.Float32 => 'f',
        OscArgType.Int64 => 'h',
        OscArgType.String => 's',
        _ => throw new InvalidOperationException($"Unknown OSC argument type '{Type}'.")
    };
}

/// <summary>
/// Immutable model of an OSC message: an address pattern plus an ordered,
/// typed argument list. OSC bundles (<c>#bundle</c>) are intentionally not modeled.
/// </summary>
public sealed record OscMessage
{
    public string Address { get; }

    public IReadOnlyList<OscArgument> Arguments { get; }

    public OscMessage(string address, IReadOnlyList<OscArgument> arguments)
    {
        if (string.IsNullOrEmpty(address) || address[0] != '/')
        {
            throw new ArgumentException("OSC address must be non-empty and start with '/'.", nameof(address));
        }

        ArgumentNullException.ThrowIfNull(arguments);

        Address = address;
        Arguments = arguments;
    }
}
