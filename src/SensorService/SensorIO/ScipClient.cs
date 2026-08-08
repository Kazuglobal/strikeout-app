using System.Net.Sockets;
using System.Text;
using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.SensorIO;

/// <summary>
/// UST-10LX への SCIP2.0 TCP クライアント (<see cref="ISensorSource"/> 実装。docs/03 §3.6)。
/// ConnectAsync で TCP 接続 → BM → MD(無限) を購読し、走査毎に <see cref="OnScan"/> を発火する。
/// エラー時は State=Error とし、reconnectBackoffMs 配列に従って再接続する (最後の値で頭打ち)。
/// ReleaseAsync は QT を送ってから切断する (既存 PJM との排他 — センサーを掴みっぱなしにしない)。
/// OnScan 購読側の例外も受信ループ異常として扱う (握りつぶさず Error → 再接続)。
/// </summary>
public sealed class ScipClient : ISensorSource
{
    private const int QtSendTimeoutMs = 500;

    /// <summary>1 ブロックの行数上限 (正常な MD 全範囲フレーム ~54 行に対し十分な余裕)。</summary>
    private const int MaxBlockLines = 512;

    private readonly SensorNetConfig _config;
    private readonly int _startStep;
    private readonly int _endStep;
    private readonly Func<long> _tick;
    private readonly Func<int, CancellationToken, Task> _delay;
    private readonly Action<string>? _log;

    private readonly TaskCompletionSource _firstStreaming =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _stateInt = (int)SensorState.Disconnected;
    private int _started;
    private int _released;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private volatile NetworkStream? _activeStream;
    private readonly int _readTimeoutMs;

    /// <summary>
    /// 無データ・ウォッチドッグの既定タイムアウト [ms]。
    /// UST-10LX は 25ms 周期で必ずフレームを送るため、1000ms (40 周期) の無データは
    /// 「TCP は生きているがセンサーが止まっている」異常とみなし、再接続で回復を図る
    /// (docs/98 critical: これが無いと State=Streaming のまま永久に固まり、
    /// /heartbeat が sensor_state=2 を報告し続けて Unity 側の切断検知も働かない)。
    /// </summary>
    public const int DefaultReadTimeoutMs = 1000;

    /// <param name="config">接続設定 (config/network.json の sensor 節)。</param>
    /// <param name="startStep">MD 要求の開始ステップ (既定 0)。</param>
    /// <param name="endStep">MD 要求の終了ステップ (既定 1080)。</param>
    /// <param name="tickProvider">
    /// ScanFrame.TMs の時刻源。既定は Environment.TickCount64 (OS 起動後 ms。docs/10 §10.1 時刻契約)。
    /// テストでは決定的な値を注入する。
    /// </param>
    /// <param name="delayAsync">再接続バックオフ待機。既定は Task.Delay。テストでは無待機の記録用を注入する。</param>
    /// <param name="log">診断ログのコールバック (ライブラリ内で Console は使わない)。</param>
    /// <param name="readTimeoutMs">無データ・ウォッチドッグ [ms]。この時間フレームが来なければ切断扱いで再接続する。</param>
    public ScipClient(
        SensorNetConfig config,
        int startStep = ScipCodec.MinStep,
        int endStep = ScipCodec.MaxStep,
        Func<long>? tickProvider = null,
        Func<int, CancellationToken, Task>? delayAsync = null,
        Action<string>? log = null,
        int readTimeoutMs = DefaultReadTimeoutMs)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(config.Host))
        {
            throw new ArgumentException("sensor.host が未設定です。", nameof(config));
        }

        if (config.Port is < 1 or > 65535)
        {
            throw new ArgumentException($"sensor.port が不正です: {config.Port}", nameof(config));
        }

        if (config.ConnectTimeoutMs <= 0)
        {
            throw new ArgumentException($"connectTimeoutMs は正の値が必要です: {config.ConnectTimeoutMs}", nameof(config));
        }

        if (config.ReconnectBackoffMs is not { Length: > 0 })
        {
            throw new ArgumentException("reconnectBackoffMs が空です。", nameof(config));
        }

        if (Array.Exists(config.ReconnectBackoffMs, ms => ms <= 0))
        {
            throw new ArgumentException("reconnectBackoffMs に 0 以下の値が含まれています。", nameof(config));
        }

        if (startStep is < ScipCodec.MinStep or > ScipCodec.MaxStep
            || endStep is < ScipCodec.MinStep or > ScipCodec.MaxStep
            || startStep >= endStep)
        {
            throw new ArgumentOutOfRangeException(
                nameof(startStep), $"ステップ範囲が不正です: {startStep}..{endStep}");
        }

        if (readTimeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(readTimeoutMs), readTimeoutMs, "無データタイムアウトは正の値が必要です。");
        }

        _config = config;
        _startStep = startStep;
        _endStep = endStep;
        _tick = tickProvider ?? (static () => Environment.TickCount64);
        _delay = delayAsync ?? (static (ms, ct) => Task.Delay(ms, ct));
        _log = log;
        _readTimeoutMs = readTimeoutMs;
    }

    /// <inheritdoc/>
    public event Action<ScanFrame>? OnScan;

    /// <inheritdoc/>
    public SensorState State => (SensorState)Volatile.Read(ref _stateInt);

    /// <summary>
    /// 接続・購読を開始し、最初のハンドシェイク (BM → MD 受理) 完了まで待つ。
    /// 初回接続に失敗した場合もバックオフしながら再試行を続け、成功するか ct が取り消されるまで戻らない。
    /// 受信ループは本メソッド復帰後もバックグラウンドで継続する。
    /// </summary>
    public async Task ConnectAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _released) == 1, this);
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            throw new InvalidOperationException("ConnectAsync は一度だけ呼び出せます。");
        }

        // 受信ループの寿命は ReleaseAsync / DisposeAsync のみが制御する (ct には連結しない)。
        // ct に連結すると Ctrl+C 時にループの finally がストリームを破棄してしまい、
        // その後の ReleaseAsync が QT を送れず、センサーを発光状態で掴んだまま終了する
        // (既存 PJM との排他・「既存環境を元のまま返す」要件に違反する)。
        _loopCts = new CancellationTokenSource();
        CancellationToken token = _loopCts.Token;
        _loopTask = Task.Run(() => RunLoopAsync(token), CancellationToken.None);

        // ct は「初回ストリーミング到達を待つ処理」のみを打ち切る。
        await _firstStreaming.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>QT 送信 (ベストエフォート) → 受信ループ停止 → 切断。冪等。</summary>
    public async Task ReleaseAsync()
    {
        if (Interlocked.Exchange(ref _released, 1) == 1)
        {
            await AwaitLoopEndAsync().ConfigureAwait(false);
            return;
        }

        await TrySendQtAsync().ConfigureAwait(false);
        _loopCts?.Cancel();
        await AwaitLoopEndAsync().ConfigureAwait(false);
        _loopCts?.Dispose();
        _loopCts = null;
        SetState(SensorState.Disconnected);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await ReleaseAsync().ConfigureAwait(false);
    }

    // ---- 受信ループ ------------------------------------------------------

    private async Task RunLoopAsync(CancellationToken token)
    {
        try
        {
            IReadOnlyList<int> backoff = _config.ReconnectBackoffMs;
            int failureCount = 0;

            while (!token.IsCancellationRequested)
            {
                TcpClient? tcp = null;
                try
                {
                    SetState(SensorState.Connecting);
                    tcp = new TcpClient();
                    using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        timeoutCts.CancelAfter(_config.ConnectTimeoutMs);
                        await tcp.ConnectAsync(_config.Host, _config.Port, timeoutCts.Token)
                            .ConfigureAwait(false);
                    }

                    NetworkStream stream = tcp.GetStream();
                    _activeStream = stream;
                    var reader = new LineReader(stream);

                    await HandshakeAsync(stream, reader, token).ConfigureAwait(false);

                    SetState(SensorState.Streaming);
                    failureCount = 0;
                    _firstStreaming.TrySetResult();

                    await ReceiveFramesAsync(reader, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    SetState(SensorState.Error);
                    _log?.Invoke($"[ScipClient] 受信ループ異常: {ex.GetType().Name}: {ex.Message}");

                    int delayMs = backoff[Math.Min(failureCount, backoff.Count - 1)];
                    failureCount++;
                    try
                    {
                        await _delay(delayMs, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
                finally
                {
                    _activeStream = null;
                    tcp?.Dispose();
                }
            }
        }
        catch (Exception fatal)
        {
            // ループ骨格自体の想定外例外 (バグ)。Error のまま停止し、ConnectAsync 待機者へ伝搬する。
            SetState(SensorState.Error);
            _log?.Invoke($"[ScipClient] 致命的例外で受信ループ停止: {fatal}");
            _firstStreaming.TrySetException(fatal);
            return;
        }

        _firstStreaming.TrySetCanceled();
        SetState(SensorState.Disconnected);
    }

    private async Task HandshakeAsync(NetworkStream stream, LineReader reader, CancellationToken token)
    {
        await WriteAsync(stream, ScipCodec.BuildBm(), token).ConfigureAwait(false);
        ScipAck bmAck = ScipCodec.ParseAck(await ReadBlockGuardedAsync(reader, token).ConfigureAwait(false));
        // BM は既に発光中の場合 02 を返す (再接続時の正常系) ため許容する。
        if (!ScipCodec.IsNormalStatus(bmAck.Status) && bmAck.Status != "02")
        {
            throw new ScipProtocolException($"BM 応答異常: status={bmAck.Status}");
        }

        await WriteAsync(stream, ScipCodec.BuildMd(_startStep, _endStep, 0, 0, 0), token)
            .ConfigureAwait(false);
        ScipAck mdAck = ScipCodec.ParseAck(await ReadBlockGuardedAsync(reader, token).ConfigureAwait(false));
        if (!ScipCodec.IsNormalStatus(mdAck.Status))
        {
            throw new ScipProtocolException($"MD 応答異常: status={mdAck.Status}");
        }
    }

    private async Task ReceiveFramesAsync(LineReader reader, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            List<string> block = await ReadBlockGuardedAsync(reader, token).ConfigureAwait(false);
            ScipMdFrame frame = ScipCodec.ParseMdFrame(block);
            if (!ScipCodec.IsNormalStatus(frame.Status))
            {
                throw new ScipProtocolException($"MD データ応答異常: status={frame.Status}");
            }

            OnScan?.Invoke(new ScanFrame(_tick(), frame.StartStep, frame.EndStep, frame.DistanceMm));
        }
    }

    /// <summary>
    /// 無データ・ウォッチドッグ付きブロック読取。
    /// TCP が生きたままデータだけ止まる異常 (センサー電源断・ケーブル半断・既存PJMによる占有など) を
    /// <see cref="_readTimeoutMs"/> で検知し、ScipProtocolException として外側の再接続ループへ渡す
    /// (Error → バックオフ → 再接続)。これが無いと State=Streaming のまま永久に固まる (docs/98 critical)。
    /// </summary>
    private async Task<List<string>> ReadBlockGuardedAsync(LineReader reader, CancellationToken token)
    {
        Task<List<string>> readTask = ReadNonEmptyBlockAsync(reader, token);
        try
        {
            return await readTask
                .WaitAsync(TimeSpan.FromMilliseconds(_readTimeoutMs), CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // 放棄した読取タスクは接続破棄で後から失敗する。例外を観測済みにして
            // UnobservedTaskException を防ぐ (再接続処理自体は本例外で駆動される)。
            _ = readTask.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw new ScipProtocolException(
                $"センサーからの無データが {_readTimeoutMs}ms 続きました (接続は生存)。再接続します。");
        }
    }

    /// <summary>空行 (ブロック終端) までの行群を読む。連続する空行はスキップし、非空ブロックのみ返す。</summary>
    private static async Task<List<string>> ReadNonEmptyBlockAsync(LineReader reader, CancellationToken token)
    {
        while (true)
        {
            var lines = new List<string>();
            while (true)
            {
                string? line = await reader.ReadLineAsync(token).ConfigureAwait(false);
                if (line is null)
                {
                    throw new ScipProtocolException("センサー接続が相手側から閉じられました (EOF)。");
                }

                if (line.Length == 0)
                {
                    break;
                }

                // 誤った接続先・暴走デバイス対策の上限 (docs/98 low)。
                // 正常な MD 全範囲フレームは ~54 行 (ヘッダ3 + 1081点×3文字/64文字行)。
                if (lines.Count >= MaxBlockLines)
                {
                    throw new ScipProtocolException(
                        $"1 ブロックの行数が上限 {MaxBlockLines} を超えました (SCIP 応答として不正)。");
                }

                lines.Add(line);
            }

            if (lines.Count > 0)
            {
                return lines;
            }
        }
    }

    private static async Task WriteAsync(NetworkStream stream, string command, CancellationToken token)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(command);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    private async Task TrySendQtAsync()
    {
        NetworkStream? stream = _activeStream;
        if (stream is null)
        {
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(QtSendTimeoutMs);
            await WriteAsync(stream, ScipCodec.BuildQt(), cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // 切断途中の QT 失敗は続行可能 (ソケットは直後に閉じる) — ログにのみ残す。
            _log?.Invoke($"[ScipClient] QT 送信失敗 (切断は続行): {ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task AwaitLoopEndAsync()
    {
        if (_loopTask is not { } task)
        {
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // ループ内で報告済みの例外の再浮上。Release の完了は妨げない。
            _log?.Invoke($"[ScipClient] 受信ループ終了時例外: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void SetState(SensorState state) => Interlocked.Exchange(ref _stateInt, (int)state);

    // ---- 逐次行パーサ ----------------------------------------------------

    /// <summary>
    /// ストリームからの LF 区切り逐次行読み取り。部分受信・行跨ぎに頑健。
    /// EOF はバッファが空なら null、行の途中なら <see cref="ScipProtocolException"/>。CR は除去する。
    /// </summary>
    private sealed class LineReader
    {
        private readonly Stream _stream;
        private byte[] _buffer = new byte[4096];
        private int _length;

        public LineReader(Stream stream) => _stream = stream;

        public async Task<string?> ReadLineAsync(CancellationToken token)
        {
            while (true)
            {
                int lfIndex = Array.IndexOf(_buffer, (byte)'\n', 0, _length);
                if (lfIndex >= 0)
                {
                    int lineLength = lfIndex;
                    if (lineLength > 0 && _buffer[lineLength - 1] == (byte)'\r')
                    {
                        lineLength--;
                    }

                    string line = Encoding.ASCII.GetString(_buffer, 0, lineLength);
                    int rest = _length - (lfIndex + 1);
                    Buffer.BlockCopy(_buffer, lfIndex + 1, _buffer, 0, rest);
                    _length = rest;
                    return line;
                }

                if (_length == _buffer.Length)
                {
                    Array.Resize(ref _buffer, _buffer.Length * 2);
                }

                int read = await _stream
                    .ReadAsync(_buffer.AsMemory(_length, _buffer.Length - _length), token)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    return _length == 0
                        ? null
                        : throw new ScipProtocolException("行の途中で EOF に達しました。");
                }

                _length += read;
            }
        }
    }
}
