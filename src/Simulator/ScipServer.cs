using System.Net;
using System.Net.Sockets;
using System.Text;
using StrikeOut.SensorService.SensorIO;

namespace StrikeOut.Simulator;

/// <summary>
/// UST-10LX を模擬する SCIP2.0 TCP サーバ (E2E 用)。
/// <list type="bullet">
/// <item>単一クライアント: 2 本目の接続は受理直後に切断する (実機の単一クライアント TCP と同挙動)。
/// アクティブ接続が閉じた後は次の接続を受け付ける (再接続テスト可)。</item>
/// <item>VV / PP / II: 妥当な固定応答。BM / QT: ステータス 00 応答。</item>
/// <item>MD: 受理応答後、25 ms 周期 (40 Hz) で <see cref="BallScenario"/> の距離列をストリーム。QT で停止。</item>
/// <item>文字エンコード / チェックサム / 行構成は SensorService の <see cref="ScipCodec"/> を再利用。</item>
/// </list>
/// フレーム内容はフレーム番号由来のシナリオ時刻 (frameIndex × 25ms) で決まるため壁時計に依存せず決定的。
/// 配信ペーシングの待機のみ delayAsync (既定 Task.Delay) で行う。
/// ライブラリ層は Console を使わない — 診断は log コールバックへ、投球は <see cref="OnThrowStreamed"/> へ通知する。
/// </summary>
public sealed class ScipServer : IAsyncDisposable
{
    /// <summary>走査周期 [ms] (40 Hz)。</summary>
    public const int ScanPeriodMs = 25;

    private readonly BallScenario _scenario;
    private readonly bool _loop;
    private readonly Func<int, CancellationToken, Task> _delay;
    private readonly Action<string>? _log;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();

    private Task? _acceptLoop;
    private volatile Task? _activeClientTask;
    private int _activeClients;
    private int _started;
    private int _stopped;

    /// <param name="port">待受ポート (0 = エフェメラル。実ポートは <see cref="Port"/>)。</param>
    /// <param name="scenario">配信する投球シナリオ。</param>
    /// <param name="loop">true ならシナリオ時刻を <see cref="BallScenario.DurationMs"/> で折り返し繰り返す。</param>
    /// <param name="delayAsync">配信ペーシング待機 (既定 Task.Delay。テストで注入可)。</param>
    /// <param name="log">診断ログのコールバック (ライブラリ内で Console は使わない)。</param>
    public ScipServer(
        int port,
        BallScenario scenario,
        bool loop = false,
        Func<int, CancellationToken, Task>? delayAsync = null,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "ポートは 0〜65535 で指定してください。");
        }

        _scenario = scenario;
        _loop = loop;
        _delay = delayAsync ?? (static (ms, ct) => Task.Delay(ms, ct));
        _log = log;
        _listener = new TcpListener(IPAddress.Loopback, port);
    }

    /// <summary>待受中の実ポート (Start 後に確定)。</summary>
    public int Port { get; private set; }

    /// <summary>投球がストリームへ最初に載ったフレームの配信時に発火する (--loop 時は周回毎)。</summary>
    public event Action<BallThrow>? OnThrowStreamed;

    /// <summary>待受を開始する。1 回のみ呼び出せる。</summary>
    /// <exception cref="InvalidOperationException">二重開始。</exception>
    /// <exception cref="ObjectDisposedException">停止後の開始。</exception>
    /// <exception cref="SocketException">ポートが使用中など bind 失敗。</exception>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _stopped) == 1, this);
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            throw new InvalidOperationException("Start は一度だけ呼び出せます。");
        }

        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
        _log?.Invoke($"SCIP サーバ待受開始 port={Port}");
    }

    /// <summary>待受・アクティブ接続を停止する。冪等。</summary>
    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
        {
            return;
        }

        _cts.Cancel();
        try
        {
            _listener.Stop();
        }
        catch (SocketException)
        {
            // 未開始・停止済みの Stop は無害
        }

        await AwaitIgnoringShutdownErrorsAsync(_acceptLoop).ConfigureAwait(false);
        await AwaitIgnoringShutdownErrorsAsync(_activeClientTask).ConfigureAwait(false);
        _cts.Dispose();
        _log?.Invoke("SCIP サーバ停止");
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => new(StopAsync());

    // ---- 接続受付 --------------------------------------------------------

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient tcp = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                string remote = DescribeRemote(tcp);

                // 実機同様の単一クライアント制限: 2 本目は受理直後に切断する
                if (Interlocked.CompareExchange(ref _activeClients, 1, 0) != 0)
                {
                    _log?.Invoke($"接続拒否 (単一クライアント制限): {remote}");
                    tcp.Dispose();
                    continue;
                }

                _log?.Invoke($"クライアント接続: {remote}");
                _activeClientTask = Task.Run(async () =>
                {
                    try
                    {
                        await ServeClientAsync(tcp, _cts.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        Volatile.Write(ref _activeClients, 0);
                        _log?.Invoke($"クライアント切断: {remote}");
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
            // 停止要求
        }
        catch (SocketException)
        {
            // リスナー停止に伴う中断
        }
    }

    // ---- 1 接続の応対 ----------------------------------------------------

    private async Task ServeClientAsync(TcpClient tcp, CancellationToken ct)
    {
        using TcpClient client = tcp;
        client.NoDelay = true;
        NetworkStream stream = client.GetStream();
        using var reader = new StreamReader(
            stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        using var writeLock = new SemaphoreSlim(1, 1);

        CancellationTokenSource? streamCts = null;
        Task? streamTask = null;

        async Task StopStreamingAsync()
        {
            if (streamCts is null)
            {
                return;
            }

            streamCts.Cancel();
            if (streamTask is not null)
            {
                try
                {
                    await streamTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // 停止要求による正常終了
                }
                catch (Exception ex)
                {
                    // 配信タスクの想定外例外でも停止処理 (finally 経由含む) を完遂させる。内容はログへ残す
                    _log?.Invoke($"配信タスク終了時例外: {ex.GetType().Name}: {ex.Message}");
                }
            }

            streamCts.Dispose();
            streamCts = null;
            streamTask = null;
        }

        try
        {
            while (!ct.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                {
                    break; // クライアント側 EOF
                }

                if (line.Length == 0)
                {
                    continue;
                }

                if (line == "QT")
                {
                    // 実機同様: 配信を止めてから応答する
                    await StopStreamingAsync().ConfigureAwait(false);
                    await WriteBlockAsync(stream, writeLock, AckBlock("QT", "00"), ct).ConfigureAwait(false);
                }
                else if (line == "BM")
                {
                    await WriteBlockAsync(stream, writeLock, AckBlock("BM", "00"), ct).ConfigureAwait(false);
                }
                else if (line == "SCIP2.0")
                {
                    await WriteBlockAsync(stream, writeLock, AckBlock(line, "00"), ct).ConfigureAwait(false);
                }
                else if (line == "VV")
                {
                    await WriteBlockAsync(stream, writeLock, InfoBlock("VV", VvLines), ct).ConfigureAwait(false);
                }
                else if (line == "PP")
                {
                    await WriteBlockAsync(stream, writeLock, InfoBlock("PP", PpLines), ct).ConfigureAwait(false);
                }
                else if (line == "II")
                {
                    await WriteBlockAsync(stream, writeLock, InfoBlock("II", IiLines), ct).ConfigureAwait(false);
                }
                else if (line.StartsWith("MD", StringComparison.Ordinal))
                {
                    if (!TryParseMd(line, out int start, out int end, out int skip, out int count))
                    {
                        // 書式・パラメータ不正 (グルーピング >1 の未対応含む) は簡易エラーステータス
                        await WriteBlockAsync(stream, writeLock, AckBlock(line, "0C"), ct).ConfigureAwait(false);
                        continue;
                    }

                    await StopStreamingAsync().ConfigureAwait(false);
                    await WriteBlockAsync(stream, writeLock, AckBlock(line, "00"), ct).ConfigureAwait(false);
                    streamCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    CancellationToken streamToken = streamCts.Token;
                    streamTask = Task.Run(
                        () => StreamFramesAsync(stream, writeLock, start, end, skip, count, streamToken),
                        CancellationToken.None);
                }
                else
                {
                    // 未対応コマンド (GD/ME/TM/RS 等は本シミュレータのスコープ外)
                    _log?.Invoke($"未対応コマンド: \"{line}\"");
                    await WriteBlockAsync(stream, writeLock, AckBlock(line, "0E"), ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // サーバ停止
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // クライアント切断に伴う異常はこの接続の終了として扱う (サーバ全体は継続)
            _log?.Invoke($"接続異常終了: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            await StopStreamingAsync().ConfigureAwait(false);
        }
    }

    // ---- MD ストリーミング -----------------------------------------------

    private async Task StreamFramesAsync(
        NetworkStream stream,
        SemaphoreSlim writeLock,
        int startStep,
        int endStep,
        int skipInterval,
        int scanCount,
        CancellationToken token)
    {
        int periodMs = ScanPeriodMs * (skipInterval + 1);
        long frameIndex = 0;
        try
        {
            while (!token.IsCancellationRequested && (scanCount == 0 || frameIndex < scanCount))
            {
                await _delay(periodMs, token).ConfigureAwait(false);

                long tStream = frameIndex * periodMs;
                long tScenario = _loop ? tStream % _scenario.DurationMs : tStream;
                ushort[] distances = _scenario.ComposeDistances(tScenario);
                RaiseThrowEvents(tScenario, periodMs);

                string block = BuildFrameBlock(
                    distances, startStep, endStep, skipInterval, scanCount, frameIndex, tStream);
                await WriteBlockAsync(stream, writeLock, block, token).ConfigureAwait(false);
                frameIndex++;
            }
        }
        catch (OperationCanceledException)
        {
            // QT / 停止要求による正常終了
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // 配信中のクライアント切断。読み取りループ側が EOF で接続を畳むのに任せる
            _log?.Invoke($"配信中断 (クライアント切断): {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>このフレームで初めてストリームに載った投球 (シナリオ時刻が当該周期の窓に入ったもの) を通知する。</summary>
    private void RaiseThrowEvents(long tScenario, int periodMs)
    {
        Action<BallThrow>? handler = OnThrowStreamed;
        if (handler is null)
        {
            return;
        }

        foreach (BallThrow t in _scenario.Throws)
        {
            if (tScenario >= t.TimeMs && tScenario - t.TimeMs < periodMs)
            {
                try
                {
                    handler(t);
                }
                catch (Exception ex)
                {
                    // 購読側の例外で配信を止めない (シミュレータの責務はストリーム維持)。ログには残す
                    _log?.Invoke($"OnThrowStreamed 購読側例外: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
    }

    /// <summary>MD データ応答 1 ブロックを組み立てる (エコー / ステータス 99 / タイムスタンプ / データ行群 / 空行)。</summary>
    private static string BuildFrameBlock(
        ushort[] distances,
        int startStep,
        int endStep,
        int skipInterval,
        int scanCount,
        long frameIndex,
        long tStreamMs)
    {
        long remaining = scanCount == 0 ? 0 : Math.Max(scanCount - frameIndex - 1, 0);
        var block = new StringBuilder(4096);
        block.Append($"MD{startStep:D4}{endStep:D4}00{skipInterval:D1}{remaining:D2}").Append('\n');
        block.Append(ScipCodec.AppendChecksum("99")).Append('\n');
        block.Append(ScipCodec.AppendChecksum(
            ScipCodec.EncodeValue((int)(tStreamMs & 0xFFFFFF), 4))).Append('\n');

        var data = new StringBuilder((endStep - startStep + 1) * 3);
        for (int step = startStep; step <= endStep; step++)
        {
            data.Append(ScipCodec.EncodeValue(distances[step], 3));
        }

        string dataStr = data.ToString();
        for (int i = 0; i < dataStr.Length; i += ScipCodec.MaxDataCharsPerLine)
        {
            int chunk = Math.Min(ScipCodec.MaxDataCharsPerLine, dataStr.Length - i);
            block.Append(ScipCodec.AppendChecksum(dataStr.Substring(i, chunk))).Append('\n');
        }

        block.Append('\n');
        return block.ToString();
    }

    // ---- 応答組み立て / 書き込み -----------------------------------------

    private static readonly (string Tag, string Value)[] VvLines =
    {
        ("VEND", "Hokuyo Automatic Co., Ltd. (simulated)"),
        ("PROD", "UST-10LX (StrikeOut simulator)"),
        ("FIRM", "1.0.0"),
        ("PROT", "SCIP 2.0"),
        ("SERI", "SIM00001"),
    };

    private static readonly (string Tag, string Value)[] PpLines =
    {
        ("MODL", "UST-10LX"),
        ("DMIN", "60"),
        ("DMAX", "10000"),
        ("ARES", "1440"),
        ("AMIN", "0"),
        ("AMAX", "1080"),
        ("AFRT", "540"),
        ("SCAN", "2400"),
    };

    private static readonly (string Tag, string Value)[] IiLines =
    {
        ("MODL", "UST-10LX"),
        ("LASR", "ON"),
        ("SCSP", "2400"),
        ("MESM", "Measuring by simulator"),
        ("STAT", "Sensor works well."),
    };

    /// <summary>エコーバック + ステータス (チェックサム付き) + 空行の応答ブロック。</summary>
    private static string AckBlock(string echo, string status)
        => echo + "\n" + ScipCodec.AppendChecksum(status) + "\n\n";

    /// <summary>
    /// VV/PP/II の情報応答ブロック。情報行は SCIP2.0 慣例の「TAG:value;チェックサム」形式
    /// (チェックサムは ';' より前の部分に対して計算)。
    /// </summary>
    private static string InfoBlock(string echo, IReadOnlyList<(string Tag, string Value)> fields)
    {
        var block = new StringBuilder();
        block.Append(echo).Append('\n');
        block.Append(ScipCodec.AppendChecksum("00")).Append('\n');
        foreach ((string tag, string value) in fields)
        {
            string data = $"{tag}:{value}";
            block.Append(data).Append(';').Append(ScipCodec.ComputeChecksum(data)).Append('\n');
        }

        block.Append('\n');
        return block.ToString();
    }

    /// <summary>
    /// MD コマンド行 (MD + 開始4 + 終了4 + 間引き2 + スキップ1 + 回数2 = 15 文字) を検証・分解する。
    /// 間引き (グルーピング) は 0/1 (= 間引きなし) のみ対応。
    /// </summary>
    private static bool TryParseMd(string line, out int startStep, out int endStep, out int skipInterval, out int scanCount)
    {
        startStep = endStep = skipInterval = scanCount = 0;
        if (line.Length != 15)
        {
            return false;
        }

        if (!int.TryParse(line.AsSpan(2, 4), out startStep)
            || !int.TryParse(line.AsSpan(6, 4), out endStep)
            || !int.TryParse(line.AsSpan(10, 2), out int grouping)
            || !int.TryParse(line.AsSpan(12, 1), out skipInterval)
            || !int.TryParse(line.AsSpan(13, 2), out scanCount))
        {
            return false;
        }

        return startStep >= ScipCodec.MinStep
               && endStep <= ScipCodec.MaxStep
               && startStep < endStep
               && grouping <= 1
               && skipInterval is >= 0 and <= 9
               && scanCount is >= 0 and <= 99;
    }

    /// <summary>ブロック単位の書き込み (writeLock で直列化し、MD 配信と応答の行交錯を防ぐ)。</summary>
    private static async Task WriteBlockAsync(
        NetworkStream stream, SemaphoreSlim writeLock, string block, CancellationToken ct)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(block);
        await writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            writeLock.Release();
        }
    }

    private static string DescribeRemote(TcpClient tcp)
    {
        try
        {
            return tcp.Client.RemoteEndPoint?.ToString() ?? "(unknown)";
        }
        catch (ObjectDisposedException)
        {
            return "(closed)";
        }
    }

    private async Task AwaitIgnoringShutdownErrorsAsync(Task? task)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // 停止過程での接続断・キャンセルの再浮上。停止自体は妨げない
            _log?.Invoke($"停止時例外: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
