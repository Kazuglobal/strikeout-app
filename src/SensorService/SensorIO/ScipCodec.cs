using System.Text;

namespace StrikeOut.SensorService.SensorIO;

/// <summary>SCIP2.0 プロトコル処理中の異常 (書式不正・想定外応答)。</summary>
public class ScipProtocolException : Exception
{
    public ScipProtocolException(string message) : base(message) { }
    public ScipProtocolException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>SCIP2.0 行チェックサム検証の失敗。</summary>
public sealed class ScipChecksumException : ScipProtocolException
{
    public ScipChecksumException(string message) : base(message) { }
}

/// <summary>BM/QT 等の応答 (エコーバック行 + ステータス 2 文字)。</summary>
public sealed record ScipAck(string Echo, string Status);

/// <summary>
/// MD/GD 応答 1 走査分のデコード結果。
/// <see cref="SensorTimestamp"/> はセンサー内部の 24bit ミリ秒カウンタ (ホスト時刻ではない)。
/// </summary>
public sealed record ScipMdFrame(
    string Echo,
    string Status,
    long SensorTimestamp,
    int StartStep,
    int EndStep,
    ushort[] DistanceMm);

/// <summary>
/// 北陽 UST-10LX の SCIP2.0 コーデック (docs/03 §3.6)。
/// 文字エンコード / チェックサム / コマンド生成 / 応答パースをすべて純関数で提供する (状態を持たない)。
/// </summary>
public static class ScipCodec
{
    /// <summary>UST-10LX の最小ステップ番号。</summary>
    public const int MinStep = 0;

    /// <summary>UST-10LX の最大ステップ番号 (270° / 0.25°)。</summary>
    public const int MaxStep = 1080;

    /// <summary>1 データ行あたりの最大データ文字数 (チェックサム 1 文字を除く)。</summary>
    public const int MaxDataCharsPerLine = 64;

    /// <summary>SCIP 6bit 文字エンコードのオフセット。</summary>
    private const int CharBase = 0x30;

    // ---- 6bit 文字エンコード / デコード ----------------------------------

    /// <summary>
    /// 値を SCIP 文字エンコードする。6bit 毎に分割し各バイトへ 0x30 を加算する。
    /// 2 文字 = 12bit / 3 文字 = 18bit / 4 文字 = 24bit。MD/GD の距離データは 3 文字。
    /// </summary>
    /// <param name="value">エンコードする値 (0 〜 2^(6×charCount)−1)。</param>
    /// <param name="charCount">エンコード文字数 (2〜4)。</param>
    public static string EncodeValue(int value, int charCount)
    {
        if (charCount is < 2 or > 4)
        {
            throw new ArgumentOutOfRangeException(
                nameof(charCount), charCount, "SCIP エンコードは 2〜4 文字のみ対応です。");
        }

        int maxValue = (1 << (6 * charCount)) - 1;
        if (value < 0 || value > maxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(value), value, $"{charCount} 文字エンコードの値は 0〜{maxValue} の範囲で指定してください。");
        }

        Span<char> chars = stackalloc char[charCount];
        int rest = value;
        for (int i = charCount - 1; i >= 0; i--)
        {
            chars[i] = (char)((rest & 0x3F) + CharBase);
            rest >>= 6;
        }

        return new string(chars);
    }

    /// <summary>SCIP 文字エンコード列 (2〜4 文字) を値へ復号する。</summary>
    /// <exception cref="ScipProtocolException">長さまたは文字が SCIP エンコード範囲外の場合。</exception>
    public static int DecodeValue(ReadOnlySpan<char> encoded)
    {
        if (encoded.Length is < 2 or > 4)
        {
            throw new ScipProtocolException(
                $"SCIP デコード長が不正です: {encoded.Length} 文字 (2〜4 文字のみ対応)。");
        }

        int value = 0;
        foreach (char c in encoded)
        {
            if (c is < (char)0x30 or > (char)0x6F)
            {
                throw new ScipProtocolException($"SCIP エンコード文字が範囲外です: 0x{(int)c:X2}");
            }

            value = (value << 6) | (c - CharBase);
        }

        return value;
    }

    // ---- チェックサム ----------------------------------------------------

    /// <summary>行データ部のバイト和の下位 6bit + 0x30 をチェックサム文字として返す。</summary>
    public static char ComputeChecksum(ReadOnlySpan<char> data)
    {
        int sum = 0;
        foreach (char c in data)
        {
            sum += (byte)c;
        }

        return (char)((sum & 0x3F) + CharBase);
    }

    /// <summary>データ部にチェックサム文字を付加した行文字列を返す (送信側・テストスタブ用)。</summary>
    public static string AppendChecksum(string data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data + ComputeChecksum(data);
    }

    /// <summary>
    /// 「データ部 + チェックサム 1 文字」の行を検証し、データ部のみを返す。
    /// </summary>
    /// <exception cref="ScipChecksumException">チェックサムが一致しない場合。</exception>
    /// <exception cref="ScipProtocolException">行が短すぎる場合。</exception>
    public static string VerifyAndStripChecksum(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Length < 2)
        {
            throw new ScipProtocolException($"チェックサム付き行が短すぎます: \"{line}\"");
        }

        string data = line[..^1];
        char expected = ComputeChecksum(data);
        char actual = line[^1];
        if (actual != expected)
        {
            throw new ScipChecksumException(
                $"チェックサム不一致: 行=\"{line}\" 期待='{expected}' 実際='{actual}'");
        }

        return data;
    }

    // ---- コマンド生成 (LF 終端) ------------------------------------------

    /// <summary>BM (発光開始) コマンド。</summary>
    public static string BuildBm() => "BM\n";

    /// <summary>QT (発光停止・測距停止) コマンド。</summary>
    public static string BuildQt() => "QT\n";

    /// <summary>VV (バージョン情報取得) コマンド。</summary>
    public static string BuildVv() => "VV\n";

    /// <summary>PP (仕様パラメータ取得: step 数・θ_start 等) コマンド。</summary>
    public static string BuildPp() => "PP\n";

    /// <summary>II (状態取得) コマンド。</summary>
    public static string BuildIi() => "II\n";

    /// <summary>
    /// MD (連続測距) コマンドを組み立てる。書式: MD + 開始step(4桁) + 終了step(4桁)
    /// + 間引き(2桁) + フレーム間隔(1桁) + 取得回数(2桁, 00=無限)。
    /// 例: BuildMd(180, 900, 0, 0, 1) → "MD0180090000001\n" (docs/03 §3.6.1)。
    /// </summary>
    public static string BuildMd(int startStep, int endStep, int grouping, int skipInterval, int scanCount)
    {
        ValidateStepRange(startStep, endStep);
        if (grouping is < 0 or > 99)
        {
            throw new ArgumentOutOfRangeException(nameof(grouping), grouping, "間引き数は 0〜99 で指定してください。");
        }

        if (skipInterval is < 0 or > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(skipInterval), skipInterval, "フレーム間隔は 0〜9 で指定してください。");
        }

        if (scanCount is < 0 or > 99)
        {
            throw new ArgumentOutOfRangeException(nameof(scanCount), scanCount, "取得回数は 0〜99 (00=無限) で指定してください。");
        }

        return $"MD{startStep:D4}{endStep:D4}{grouping:D2}{skipInterval:D1}{scanCount:D2}\n";
    }

    /// <summary>
    /// GD (単発測距) コマンドを組み立てる。書式: GD + 開始step(4桁) + 終了step(4桁) + 間引き(2桁)。
    /// </summary>
    public static string BuildGd(int startStep, int endStep, int grouping)
    {
        ValidateStepRange(startStep, endStep);
        if (grouping is < 0 or > 99)
        {
            throw new ArgumentOutOfRangeException(nameof(grouping), grouping, "間引き数は 0〜99 で指定してください。");
        }

        return $"GD{startStep:D4}{endStep:D4}{grouping:D2}\n";
    }

    // ---- 応答パース ------------------------------------------------------

    /// <summary>ステータス 2 文字が正常 (00=受理 / 99=連続配信中) かどうか。</summary>
    public static bool IsNormalStatus(string status) => status is "00" or "99";

    /// <summary>
    /// エコーバック行 + ステータス行からなる応答ブロック (BM/QT/MD 受理応答等) をパースする。
    /// </summary>
    /// <param name="lines">空行 (ブロック終端) を除いた応答行群。</param>
    public static ScipAck ParseAck(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count < 2)
        {
            throw new ScipProtocolException($"応答ブロックの行数が不足しています: {lines.Count} 行。");
        }

        string status = VerifyAndStripChecksum(lines[1]);
        if (status.Length != 2)
        {
            throw new ScipProtocolException($"ステータスが 2 文字ではありません: \"{status}\"");
        }

        return new ScipAck(lines[0], status);
    }

    /// <summary>
    /// MD/GD の測距データ応答 1 ブロックをパースし距離配列へ復元する。
    /// 構成: エコーバック行 / ステータス行 (2文字+チェックサム) / タイムスタンプ行 (4文字+チェックサム)
    /// / データ行群 (最大 64 データ文字 + チェックサム、複数行は連結)。
    /// 距離は 3 文字エンコード。ushort 上限 (65535mm) を超える値は上限へ丸める (UST-10LX の測距上限 10m では発生しない)。
    /// </summary>
    /// <param name="lines">空行 (ブロック終端) を除いた応答行群。</param>
    public static ScipMdFrame ParseMdFrame(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count < 3)
        {
            throw new ScipProtocolException($"MD 応答ブロックの行数が不足しています: {lines.Count} 行。");
        }

        string echo = lines[0];
        bool isMdOrGd = echo.StartsWith("MD", StringComparison.Ordinal)
                        || echo.StartsWith("GD", StringComparison.Ordinal);
        if (!isMdOrGd || echo.Length < 12)
        {
            throw new ScipProtocolException($"MD/GD エコーバックとして解釈できません: \"{echo}\"");
        }

        if (!int.TryParse(echo.AsSpan(2, 4), out int startStep)
            || !int.TryParse(echo.AsSpan(6, 4), out int endStep)
            || !int.TryParse(echo.AsSpan(10, 2), out int grouping))
        {
            throw new ScipProtocolException($"エコーバックのステップ指定を解釈できません: \"{echo}\"");
        }

        string status = VerifyAndStripChecksum(lines[1]);
        if (status.Length != 2)
        {
            throw new ScipProtocolException($"ステータスが 2 文字ではありません: \"{status}\"");
        }

        string tsChars = VerifyAndStripChecksum(lines[2]);
        if (tsChars.Length != 4)
        {
            throw new ScipProtocolException($"タイムスタンプ行が 4 文字ではありません: \"{lines[2]}\"");
        }

        long sensorTimestamp = DecodeValue(tsChars);

        var dataBuilder = new StringBuilder();
        for (int i = 3; i < lines.Count; i++)
        {
            dataBuilder.Append(VerifyAndStripChecksum(lines[i]));
        }

        if (dataBuilder.Length % 3 != 0)
        {
            throw new ScipProtocolException($"距離データ長が 3 の倍数ではありません: {dataBuilder.Length} 文字。");
        }

        string data = dataBuilder.ToString();
        var distances = new ushort[data.Length / 3];
        for (int i = 0; i < distances.Length; i++)
        {
            int raw = DecodeValue(data.AsSpan(i * 3, 3));
            distances[i] = raw > ushort.MaxValue ? ushort.MaxValue : (ushort)raw;
        }

        if (grouping <= 1)
        {
            int expected = endStep - startStep + 1;
            if (distances.Length != expected)
            {
                throw new ScipProtocolException(
                    $"距離データ数が不一致です: 期待={expected} 実際={distances.Length} (echo=\"{echo}\")");
            }
        }

        return new ScipMdFrame(echo, status, sensorTimestamp, startStep, endStep, distances);
    }

    // ---- 内部ヘルパ ------------------------------------------------------

    private static void ValidateStepRange(int startStep, int endStep)
    {
        if (startStep is < MinStep or > MaxStep)
        {
            throw new ArgumentOutOfRangeException(
                nameof(startStep), startStep, $"開始ステップは {MinStep}〜{MaxStep} で指定してください。");
        }

        if (endStep is < MinStep or > MaxStep)
        {
            throw new ArgumentOutOfRangeException(
                nameof(endStep), endStep, $"終了ステップは {MinStep}〜{MaxStep} で指定してください。");
        }

        if (startStep >= endStep)
        {
            throw new ArgumentOutOfRangeException(
                nameof(endStep), endStep, "終了ステップは開始ステップより大きい必要があります。");
        }
    }
}
