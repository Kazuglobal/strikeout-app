using System.Buffers.Binary;
using System.Text;
using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.Osc;

/// <summary>
/// OSC データグラムのデコード失敗 (不正データグラム・未対応型タグ) を表す例外。
/// 受信側はこの例外を握りつぶさず、エラーコールバック/カウンタで可視化すること。
/// </summary>
public sealed class OscDecodeException : Exception
{
    public OscDecodeException(string message) : base(message)
    {
    }

    public OscDecodeException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// OSC 1.0 バイナリ形式の自前コーデック (外部 NuGet 不使用 — Deviation D-1)。
/// 正典 = docs/10 §10.1 ICD。対応型タグ: i (int32) / h (int64) / f (float32) / s (ASCII 文字列)。
/// すべてビッグエンディアン。文字列は NUL 終端 + 4 バイト境界パディング。
/// バンドル (#bundle) は仕様外 (単一メッセージのみ)。
/// </summary>
public static class OscCodec
{
    /// <summary>
    /// 単一 OSC メッセージをエンコードする。
    /// </summary>
    /// <param name="address">'/' で始まる ASCII アドレスパターン。</param>
    /// <param name="args">引数列。対応 CLR 型: int / long / float / string のみ。</param>
    /// <exception cref="ArgumentException">アドレス不正、または未対応型の引数が含まれる場合。</exception>
    public static byte[] Encode(string address, IReadOnlyList<object> args)
    {
        ValidateAddress(address);
        ArgumentNullException.ThrowIfNull(args);

        // 1パス目: 型タグ確定とサイズ計算 (未対応型はここで明確に拒否)
        var tags = new char[args.Count];
        var argsSize = 0;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case int:
                    tags[i] = 'i';
                    argsSize += 4;
                    break;
                case long:
                    tags[i] = 'h';
                    argsSize += 8;
                    break;
                case float:
                    tags[i] = 'f';
                    argsSize += 4;
                    break;
                case string s:
                    ValidateAsciiString(s, $"args[{i}]");
                    tags[i] = 's';
                    argsSize += PaddedLength(s.Length);
                    break;
                case null:
                    throw new ArgumentException(
                        $"args[{i}] が null です。OSC 引数に null は使用できません。", nameof(args));
                default:
                    throw new ArgumentException(
                        $"args[{i}] は未対応の引数型 {args[i].GetType().FullName} です " +
                        "(対応型: int=i / long=h / float=f / string=s)。", nameof(args));
            }
        }

        var typeTag = "," + new string(tags);
        var buffer = new byte[PaddedLength(address.Length) + PaddedLength(typeTag.Length) + argsSize];
        var offset = 0;

        WriteOscString(buffer, ref offset, address);
        WriteOscString(buffer, ref offset, typeTag);

        foreach (var arg in args)
        {
            switch (arg)
            {
                case int v:
                    BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(offset, 4), v);
                    offset += 4;
                    break;
                case long v:
                    BinaryPrimitives.WriteInt64BigEndian(buffer.AsSpan(offset, 8), v);
                    offset += 8;
                    break;
                case float v:
                    BinaryPrimitives.WriteSingleBigEndian(buffer.AsSpan(offset, 4), v);
                    offset += 4;
                    break;
                case string v:
                    WriteOscString(buffer, ref offset, v);
                    break;
                default:
                    // 1パス目の検証と食い違う型はコーデック内部バグ。静かにスキップせず即座に失敗させる。
                    throw new InvalidOperationException(
                        $"内部不整合: 検証済みのはずの引数型 {arg?.GetType().FullName ?? "null"} を書き込めません。");
            }
        }

        return buffer;
    }

    /// <summary>
    /// 単一 OSC メッセージをデコードする。
    /// </summary>
    /// <exception cref="ArgumentNullException">datagram が null の場合。</exception>
    /// <exception cref="OscDecodeException">
    /// 構造不正 (空・4バイト非境界・NUL 終端欠落・型タグ欠落・引数不足・余分バイト)、
    /// バンドル、未対応型タグの場合。
    /// </exception>
    public static OscMessage Decode(byte[] datagram)
    {
        ArgumentNullException.ThrowIfNull(datagram);
        if (datagram.Length == 0)
        {
            throw new OscDecodeException("空の OSC データグラムです。");
        }

        if (datagram.Length % 4 != 0)
        {
            throw new OscDecodeException(
                $"OSC データグラム長 {datagram.Length} が 4 の倍数ではありません (切り詰め/破損の疑い)。");
        }

        var offset = 0;
        var address = ReadOscString(datagram, ref offset, "アドレスパターン");
        if (address == "#bundle")
        {
            throw new OscDecodeException("OSC バンドルは未対応です (単一メッセージのみ受理)。");
        }

        if (address.Length == 0 || address[0] != '/')
        {
            throw new OscDecodeException($"アドレスパターンが '/' で始まっていません: \"{address}\"");
        }

        if (offset >= datagram.Length)
        {
            throw new OscDecodeException($"型タグ文字列がありません (アドレス \"{address}\" の直後で終端)。");
        }

        var typeTag = ReadOscString(datagram, ref offset, "型タグ文字列");
        if (typeTag.Length == 0 || typeTag[0] != ',')
        {
            throw new OscDecodeException($"型タグ文字列が ',' で始まっていません: \"{typeTag}\"");
        }

        var values = new List<object>(typeTag.Length - 1);
        for (var i = 1; i < typeTag.Length; i++)
        {
            var tag = typeTag[i];
            switch (tag)
            {
                case 'i':
                    values.Add(ReadInt32(datagram, ref offset));
                    break;
                case 'h':
                    values.Add(ReadInt64(datagram, ref offset));
                    break;
                case 'f':
                    values.Add(ReadFloat32(datagram, ref offset));
                    break;
                case 's':
                    values.Add(ReadOscString(datagram, ref offset, $"文字列引数 (型タグ位置 {i})"));
                    break;
                default:
                    throw new OscDecodeException(
                        $"未対応の型タグ '{tag}' です (対応: i / h / f / s)。型タグ文字列=\"{typeTag}\"");
            }
        }

        if (offset != datagram.Length)
        {
            throw new OscDecodeException(
                $"引数列の後に余分な {datagram.Length - offset} バイトがあります (型タグ文字列=\"{typeTag}\")。");
        }

        return new OscMessage(address, values.AsReadOnly());
    }

    /// <summary>文字列バイト数 → NUL 終端込みで 4 バイト境界へ切り上げた占有バイト数。</summary>
    private static int PaddedLength(int byteCount) => (byteCount + 4) & ~3;

    private static void ValidateAddress(string address)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        if (address[0] != '/')
        {
            throw new ArgumentException(
                $"OSC アドレスは '/' で始まる必要があります: \"{address}\"", nameof(address));
        }

        ValidateAsciiString(address, nameof(address));
    }

    /// <summary>OSC 1.0 の文字列は ASCII のみ (NUL は終端専用のため不可)。</summary>
    private static void ValidateAsciiString(string value, string name)
    {
        foreach (var c in value)
        {
            if (c == '\0' || c > 0x7F)
            {
                throw new ArgumentException(
                    $"OSC 文字列 ({name}) に使用できない文字 U+{(int)c:X4} が含まれています " +
                    "(ASCII のみ、NUL 不可)。", name);
            }
        }
    }

    /// <summary>ASCII 文字列 + NUL 終端 + パディングを書き込む (buffer は 0 初期化済み前提)。</summary>
    private static void WriteOscString(byte[] buffer, ref int offset, string value)
    {
        var written = Encoding.ASCII.GetBytes(value, 0, value.Length, buffer, offset);
        offset += PaddedLength(written);
    }

    /// <summary>
    /// NUL 終端 ASCII 文字列を読み、offset をパディング込みで進める。
    /// パディングバイトの内容は検証しない (構造のみ厳格)。
    /// </summary>
    private static string ReadOscString(byte[] datagram, ref int offset, string what)
    {
        var nulIndex = Array.IndexOf(datagram, (byte)0, offset);
        if (nulIndex < 0)
        {
            throw new OscDecodeException($"{what} に NUL 終端がありません (offset={offset})。");
        }

        for (var i = offset; i < nulIndex; i++)
        {
            if (datagram[i] >= 0x80)
            {
                throw new OscDecodeException(
                    $"{what} に非 ASCII バイト 0x{datagram[i]:X2} が含まれています (offset={i})。");
            }
        }

        var length = nulIndex - offset;
        var value = Encoding.ASCII.GetString(datagram, offset, length);
        var next = offset + PaddedLength(length);
        if (next > datagram.Length)
        {
            throw new OscDecodeException(
                $"{what} のパディングがデータグラム終端を超えています (必要 {next} / 実長 {datagram.Length})。");
        }

        offset = next;
        return value;
    }

    private static int ReadInt32(byte[] datagram, ref int offset)
    {
        EnsureRemaining(datagram, offset, 4, "int32 (i)");
        var value = BinaryPrimitives.ReadInt32BigEndian(datagram.AsSpan(offset, 4));
        offset += 4;
        return value;
    }

    private static long ReadInt64(byte[] datagram, ref int offset)
    {
        EnsureRemaining(datagram, offset, 8, "int64 (h)");
        var value = BinaryPrimitives.ReadInt64BigEndian(datagram.AsSpan(offset, 8));
        offset += 8;
        return value;
    }

    private static float ReadFloat32(byte[] datagram, ref int offset)
    {
        EnsureRemaining(datagram, offset, 4, "float32 (f)");
        var value = BinaryPrimitives.ReadSingleBigEndian(datagram.AsSpan(offset, 4));
        offset += 4;
        return value;
    }

    private static void EnsureRemaining(byte[] datagram, int offset, int need, string what)
    {
        if (datagram.Length - offset < need)
        {
            throw new OscDecodeException(
                $"{what} の読取りに {need} バイト必要ですが、残りは {datagram.Length - offset} バイトです " +
                $"(offset={offset})。");
        }
    }
}
