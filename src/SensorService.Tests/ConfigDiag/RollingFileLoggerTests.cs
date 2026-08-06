using StrikeOut.SensorService.Diagnostics;
using Xunit;

namespace StrikeOut.SensorService.Tests.ConfigDiag;

/// <summary>
/// RollingFileLogger のテスト。時刻は固定 Func 注入で決定的にし、
/// ローテーションは実測 1 行バイト数からの相対閾値で検証する (フォーマット変更に頑健)。
/// </summary>
public sealed class RollingFileLoggerTests : IDisposable
{
    private static readonly DateTimeOffset FixedTime =
        new(2026, 8, 5, 10, 0, 0, 123, TimeSpan.FromHours(9));

    private static DateTimeOffset FixedClock() => FixedTime;

    private readonly string _tempDir;

    public RollingFileLoggerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "strikeout-logger-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string NewLogPath() => Path.Combine(_tempDir, Guid.NewGuid().ToString("N") + ".log");

    private static string[] ReadLines(string path) =>
        File.ReadAllText(path).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>固定時刻・等長メッセージでの 1 行のバイト数を実測する。</summary>
    private long MeasureLineBytes(string message)
    {
        var path = NewLogPath();
        using (var logger = RollingFileLogger.WithByteLimit(path, LogLevel.Debug, long.MaxValue, FixedClock))
        {
            logger.Info(message);
        }
        return new FileInfo(path).Length;
    }

    // ---------------------------------------------------------------
    // フォーマット / レベル
    // ---------------------------------------------------------------

    [Fact]
    public void Info_WritesIso8601TimestampLevelAndMessage()
    {
        var path = NewLogPath();
        using (var logger = RollingFileLogger.WithByteLimit(path, LogLevel.Debug, 10_000, FixedClock))
        {
            logger.Info("起動しました");
        }

        var lines = ReadLines(path);
        Assert.Single(lines);
        Assert.Equal("2026-08-05T10:00:00.123+09:00 [INFO] 起動しました", lines[0]);
    }

    [Fact]
    public void Log_BelowMinLevel_IsDropped()
    {
        var path = NewLogPath();
        using (var logger = RollingFileLogger.WithByteLimit(path, LogLevel.Warn, 10_000, FixedClock))
        {
            logger.Debug("debug は捨てられる");
            logger.Info("info も捨てられる");
            logger.Warn("warn は残る");
            logger.Error("error も残る");
        }

        var lines = ReadLines(path);
        Assert.Equal(2, lines.Length);
        Assert.Contains("[WARN] warn は残る", lines[0]);
        Assert.Contains("[ERROR] error も残る", lines[1]);
    }

    [Fact]
    public void Log_MessageWithNewlines_IsEscapedToSingleLine()
    {
        var path = NewLogPath();
        using (var logger = RollingFileLogger.WithByteLimit(path, LogLevel.Debug, 10_000, FixedClock))
        {
            logger.Error("1行目\r\n2行目\n3行目");
        }

        var lines = ReadLines(path);
        Assert.Single(lines);
        Assert.Contains(@"1行目\n2行目\n3行目", lines[0]);
    }

    [Fact]
    public void Error_WithException_AppendsTypeAndMessage()
    {
        var path = NewLogPath();
        using (var logger = RollingFileLogger.WithByteLimit(path, LogLevel.Debug, 10_000, FixedClock))
        {
            logger.Error("送信失敗", new InvalidOperationException("boom"));
        }

        var lines = ReadLines(path);
        Assert.Single(lines);
        Assert.Contains("送信失敗 | InvalidOperationException: boom", lines[0]);
    }

    // ---------------------------------------------------------------
    // ローテーション (世代 1 つ: <path>.1)
    // ---------------------------------------------------------------

    [Fact]
    public void Log_ExceedingSizeLimit_RotatesToDot1()
    {
        var lineBytes = MeasureLineBytes("msg-0");
        var path = NewLogPath();
        // 2 行までは収まり、3 行目でローテーションする閾値
        var limit = (long)(lineBytes * 2.5);

        using (var logger = RollingFileLogger.WithByteLimit(path, LogLevel.Debug, limit, FixedClock))
        {
            logger.Info("msg-1");
            logger.Info("msg-2");
            logger.Info("msg-3"); // ここでローテーション
            logger.Info("msg-4");
            Assert.Equal(0L, logger.WriteErrorCount);
        }

        Assert.True(File.Exists(path + ".1"), ".1 世代が作られること");
        var rolled = ReadLines(path + ".1");
        var current = ReadLines(path);
        Assert.Equal(2, rolled.Length);
        Assert.Contains("msg-1", rolled[0]);
        Assert.Contains("msg-2", rolled[1]);
        Assert.Equal(2, current.Length);
        Assert.Contains("msg-3", current[0]);
        Assert.Contains("msg-4", current[1]);
    }

    [Fact]
    public void Log_SecondRotation_OverwritesDot1_SingleGenerationOnly()
    {
        var lineBytes = MeasureLineBytes("msg-0");
        var path = NewLogPath();
        var limit = (long)(lineBytes * 2.5);

        using (var logger = RollingFileLogger.WithByteLimit(path, LogLevel.Debug, limit, FixedClock))
        {
            for (var i = 1; i <= 6; i++) logger.Info($"msg-{i}");
        }

        // 2 回目のローテーションで .1 は上書きされ、初期分 (msg-1/2) は失われる (世代 1 つの仕様)
        var rolled = ReadLines(path + ".1");
        Assert.Contains("msg-3", rolled[0]);
        Assert.DoesNotContain(rolled, l => l.Contains("msg-1"));
        Assert.False(File.Exists(path + ".2"), "世代は 1 つのみであること");

        var current = ReadLines(path);
        Assert.Contains("msg-6", current[^1]);
    }

    // ---------------------------------------------------------------
    // スレッド並行書き込み
    // ---------------------------------------------------------------

    [Fact]
    public async Task Log_ConcurrentWriters_AllLinesIntactAndUnmixed()
    {
        const int Writers = 4;
        const int LinesPerWriter = 50;
        var path = NewLogPath();

        using (var logger = RollingFileLogger.WithByteLimit(path, LogLevel.Debug, 10L * 1024 * 1024, FixedClock))
        {
            var tasks = Enumerable.Range(0, Writers)
                .Select(w => Task.Run(() =>
                {
                    for (var i = 0; i < LinesPerWriter; i++)
                        logger.Info($"writer-{w}-line-{i:D3}");
                }))
                .ToArray();
            // 5 秒以内に完了しない場合は TimeoutException で失敗する (xUnit1031: ブロッキング待機の回避)
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0L, logger.WriteErrorCount);
        }

        var lines = ReadLines(path);
        Assert.Equal(Writers * LinesPerWriter, lines.Length);

        // 各行が「タイムスタンプ [レベル] メッセージ」の完全な形で交錯していないこと
        foreach (var line in lines)
            Assert.StartsWith("2026-08-05T10:00:00.123+09:00 [INFO] writer-", line);

        // 全メッセージが欠落なく揃っていること
        var messages = lines.Select(l => l[l.IndexOf("writer-", StringComparison.Ordinal)..]).ToHashSet();
        for (var w = 0; w < Writers; w++)
            for (var i = 0; i < LinesPerWriter; i++)
                Assert.Contains($"writer-{w}-line-{i:D3}", messages);
    }

    // ---------------------------------------------------------------
    // 書き込み失敗の耐性 / Dispose
    // ---------------------------------------------------------------

    [Fact]
    public void Log_WhenFilePathIsADirectory_DoesNotThrowAndCountsErrors()
    {
        // ディレクトリをファイルパスとして渡す → オープン失敗を毎回計上し、例外は投げない
        var dirAsFile = Path.Combine(_tempDir, "iam-a-directory");
        Directory.CreateDirectory(dirAsFile);

        using var logger = RollingFileLogger.WithByteLimit(dirAsFile, LogLevel.Debug, 10_000, FixedClock);
        logger.Info("書けないが落ちない");
        logger.Error("これも落ちない");

        Assert.Equal(2L, logger.WriteErrorCount);
    }

    [Fact]
    public void Dispose_IsIdempotent_AndLogAfterDisposeIsDropped()
    {
        var path = NewLogPath();
        var logger = RollingFileLogger.WithByteLimit(path, LogLevel.Debug, 10_000, FixedClock);
        logger.Info("最後の行");
        logger.Dispose();
        logger.Dispose(); // 多重 Dispose 可

        logger.Info("Dispose 後は破棄される"); // 例外を投げない

        var lines = ReadLines(path);
        Assert.Single(lines);
        Assert.Contains("最後の行", lines[0]);
    }
}
