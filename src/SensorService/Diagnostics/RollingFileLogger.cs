using System.Globalization;
using System.Text;

namespace StrikeOut.SensorService.Diagnostics;

/// <summary>ログレベル (数値が大きいほど重要)。</summary>
public enum LogLevel
{
    Debug = 0,
    Info = 1,
    Warn = 2,
    Error = 3,
}

/// <summary>
/// ローリングファイルロガー。
/// - 1 行 1 エントリ: 「ISO8601 タイムスタンプ + [レベル] + メッセージ」(メッセージ内改行は "\n" にエスケープ)。
/// - サイズ上限超過で現行ファイルを「&lt;path&gt;.1」へ退避 (世代は 1 つのみ。既存 .1 は上書き)。
/// - スレッドセーフ (内部ロックで直列化)。
/// - 書き込み失敗でアプリを落とさない: 例外は投げず <see cref="WriteErrorCount"/> に計上して続行する
///   (ロガー自身が障害源になってはならないという設計判断。呼び出し側は必要ならカウンタを監視する)。
/// - <see cref="Dispose"/> でフラッシュしてクローズ。Dispose 後の書き込みは黙って破棄する
///   (シャットダウン競合でクラッシュさせないため)。
/// 時刻は Func 注入 (既定 = <see cref="DateTimeOffset.Now"/>)。テストでは固定時刻を注入する。
/// </summary>
public sealed class RollingFileLogger : IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _filePath;
    private readonly string _rolledFilePath;
    private readonly LogLevel _minLevel;
    private readonly long _maxSizeBytes;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();

    private FileStream? _stream;
    private long _writeErrorCount;
    private bool _disposed;

    /// <summary>サイズ上限を MB で指定する通常コンストラクタ (app.json の logging.rollingMb に対応)。</summary>
    /// <param name="filePath">ログファイルパス。親ディレクトリは初回書き込み時に作成する。</param>
    /// <param name="minLevel">この未満のレベルは破棄する。</param>
    /// <param name="maxSizeMb">ローテーション閾値 (MB, 1 以上)。</param>
    /// <param name="clock">時刻源 (テスト注入用)。null なら <see cref="DateTimeOffset.Now"/>。</param>
    public RollingFileLogger(string filePath, LogLevel minLevel, int maxSizeMb, Func<DateTimeOffset>? clock = null)
        : this(filePath, minLevel, checked(maxSizeMb * 1024L * 1024L), clock)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSizeMb, 1);
    }

    private RollingFileLogger(string filePath, LogLevel minLevel, long maxSizeBytes, Func<DateTimeOffset>? clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSizeBytes, 1);

        _filePath = filePath;
        _rolledFilePath = filePath + ".1";
        _minLevel = minLevel;
        _maxSizeBytes = maxSizeBytes;
        _clock = clock ?? (static () => DateTimeOffset.Now);
    }

    /// <summary>サイズ上限をバイト単位で指定するファクトリ (テストで小さな閾値を使うため)。</summary>
    public static RollingFileLogger WithByteLimit(
        string filePath, LogLevel minLevel, long maxSizeBytes, Func<DateTimeOffset>? clock = null) =>
        new(filePath, minLevel, maxSizeBytes, clock);

    /// <summary>現行ログファイルのパス。</summary>
    public string FilePath => _filePath;

    /// <summary>ローテーション退避先 (&lt;path&gt;.1) のパス。</summary>
    public string RolledFilePath => _rolledFilePath;

    /// <summary>書き込み・ローテーション・フラッシュの失敗回数 (例外は投げない設計のため監視用)。</summary>
    public long WriteErrorCount
    {
        get { lock (_gate) return _writeErrorCount; }
    }

    public void Debug(string message) => Log(LogLevel.Debug, message);

    public void Info(string message) => Log(LogLevel.Info, message);

    public void Warn(string message) => Log(LogLevel.Warn, message);

    public void Error(string message) => Log(LogLevel.Error, message);

    /// <summary>例外情報付きエラー (型・メッセージを 1 行に併記)。</summary>
    public void Error(string message, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Log(LogLevel.Error, $"{message} | {exception.GetType().Name}: {exception.Message}");
    }

    /// <summary>
    /// 1 エントリを書き込む。minLevel 未満・Dispose 後は何もしない。
    /// I/O 失敗は例外にせず <see cref="WriteErrorCount"/> へ計上する。
    /// </summary>
    public void Log(LogLevel level, string message)
    {
        if (level < _minLevel) return;

        // フォーマットはロック外で実施 (clock 呼び出し含む)。message null は空文字として扱う
        // (ロガーは呼び出し側の誤りでも落とさない方針)。
        var line = FormatLine(_clock(), level, message ?? string.Empty);
        var bytes = Utf8NoBom.GetBytes(line);

        lock (_gate)
        {
            if (_disposed) return;
            try
            {
                EnsureStreamOpen();
                RotateIfNeeded(bytes.Length);
                _stream!.Write(bytes);
                _stream.Flush();
            }
            catch (Exception)
            {
                // 書き込み失敗でアプリを落とさない (仕様)。原因は WriteErrorCount で表面化させる。
                _writeErrorCount++;
            }
        }
    }

    /// <summary>フラッシュしてクローズする。多重呼び出し可。以後の書き込みは破棄される。</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                _stream?.Flush();
                _stream?.Dispose();
            }
            catch (Exception)
            {
                _writeErrorCount++;
            }
            finally
            {
                _stream = null;
            }
        }
    }

    // ---------------------------------------------------------------
    // 内部処理 (すべて _gate 保持下で呼ぶこと)
    // ---------------------------------------------------------------

    /// <summary>「ISO8601(ミリ秒+オフセット) [LEVEL] メッセージ\n」形式の 1 行を組み立てる。</summary>
    private static string FormatLine(DateTimeOffset timestamp, LogLevel level, string message)
    {
        var ts = timestamp.ToString("yyyy-MM-dd'T'HH:mm:ss.fffK", CultureInfo.InvariantCulture);
        return $"{ts} [{LevelLabel(level)}] {Sanitize(message)}\n";
    }

    private static string LevelLabel(LogLevel level) => level switch
    {
        LogLevel.Debug => "DEBUG",
        LogLevel.Info => "INFO",
        LogLevel.Warn => "WARN",
        LogLevel.Error => "ERROR",
        _ => level.ToString().ToUpperInvariant(),
    };

    /// <summary>1 行 1 エントリを守るため、メッセージ内の改行をリテラル "\n" へエスケープする。</summary>
    private static string Sanitize(string message) =>
        message.Replace("\r\n", "\\n").Replace("\r", "\\n").Replace("\n", "\\n");

    private void EnsureStreamOpen()
    {
        if (_stream is not null) return;
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _stream = new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.Read);
    }

    /// <summary>
    /// 追記後にサイズ上限を超える場合、現行ファイルを .1 へ退避して新規ファイルへ切り替える (世代 1 つ)。
    /// 退避 (File.Move) に失敗した場合はエラー計上のうえ現行ファイルへの追記を継続する (ログ喪失より上限超過を許容)。
    /// </summary>
    private void RotateIfNeeded(int incomingBytes)
    {
        if (_stream is null) return;
        if (_stream.Length == 0 || _stream.Length + incomingBytes <= _maxSizeBytes) return;

        _stream.Flush();
        _stream.Dispose();
        _stream = null;
        try
        {
            File.Move(_filePath, _rolledFilePath, overwrite: true);
        }
        catch (Exception)
        {
            // 退避失敗 (例: .1 が他プロセスにロックされている)。現行ファイルに追記を続ける。
            _writeErrorCount++;
        }
        EnsureStreamOpen();
    }
}
