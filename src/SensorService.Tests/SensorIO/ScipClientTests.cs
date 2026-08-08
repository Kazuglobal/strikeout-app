using System.Net;
using System.Net.Sockets;
using System.Text;
using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.SensorIO;
using Xunit;

namespace StrikeOut.SensorService.Tests.SensorIO;

/// <summary>
/// ScipClient の統合テスト。127.0.0.1 のエフェメラルポートに立てた最小 SCIP スタブ
/// (本ファイル内 <see cref="ScipTcpStub"/>) に対し 接続→BM→MD→フレーム受信→ReleaseAsync を検証する。
/// 時刻・バックオフ待機は注入し、実時間待ちに依存しない。
/// </summary>
public class ScipClientTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    private static SensorNetConfig MakeConfig(int port, int[]? backoffMs = null) =>
        new(
            Host: "127.0.0.1",
            Port: port,
            ConnectTimeoutMs: 2000,
            ReconnectBackoffMs: backoffMs ?? new[] { 5, 10, 20 },
            ReconnectTargetMs: 5000);

    [Fact]
    public async Task NoDataWatchdog_ReconnectsWhenSensorGoesSilent()
    {
        // 無データ・ウォッチドッグ (docs/98 critical) の回帰テスト:
        // スタブは 2 フレーム送出後、接続を開いたまま無送信になる (TCP は生存)。
        // 従来はここで State=Streaming のまま永久に固まっていた。
        // ウォッチドッグ (本テストでは 200ms) が発火し、再接続 → 2 回目の MD 要求 → 追加フレーム
        // 受信に至ることを検証する。
        using var stub = new ScipTcpStub(frameCount: 2, startStep: 0, endStep: 9);
        stub.Start();

        var frames = new List<ScanFrame>();
        var fourFramesReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var client = new ScipClient(
            MakeConfig(stub.Port),
            startStep: 0,
            endStep: 9,
            tickProvider: () => 0,
            delayAsync: (_, _) => Task.CompletedTask,
            readTimeoutMs: 200);

        client.OnScan += frame =>
        {
            lock (frames)
            {
                frames.Add(frame);
                if (frames.Count >= 4)
                {
                    fourFramesReceived.TrySetResult();
                }
            }
        };

        await client.ConnectAsync(CancellationToken.None).WaitAsync(TestTimeout);

        // 沈黙 → ウォッチドッグ → 再接続 → 2 回目の接続で追加 2 フレーム (計 4 フレーム以上)
        await fourFramesReceived.Task.WaitAsync(TestTimeout);

        int mdRequests = stub.ReceivedCommands.Count(c => c.StartsWith("MD", StringComparison.Ordinal));
        Assert.True(mdRequests >= 2, $"再接続による 2 回目の MD 要求が観測されるはず (実際 {mdRequests} 回)");

        await client.ReleaseAsync().WaitAsync(TestTimeout);
        Assert.Equal(SensorState.Disconnected, client.State);
    }

    [Fact]
    public async Task Connect_Bm_Md_TwoFrames_Release_FullCycle()
    {
        using var stub = new ScipTcpStub(frameCount: 2, startStep: 10, endStep: 19);
        stub.Start();

        var frames = new List<ScanFrame>();
        var twoFramesReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long tick = 1000;

        await using var client = new ScipClient(
            MakeConfig(stub.Port),
            startStep: 10,
            endStep: 19,
            tickProvider: () => tick,
            delayAsync: (_, _) => Task.CompletedTask);

        client.OnScan += frame =>
        {
            lock (frames)
            {
                frames.Add(frame);
                if (frames.Count == 2)
                {
                    twoFramesReceived.TrySetResult();
                }
            }
        };

        Assert.Equal(SensorState.Disconnected, client.State);

        await client.ConnectAsync(CancellationToken.None).WaitAsync(TestTimeout);
        Assert.Equal(SensorState.Streaming, client.State);

        await twoFramesReceived.Task.WaitAsync(TestTimeout);
        lock (frames)
        {
            Assert.Equal(2, frames.Count);
            Assert.Equal(1000L, frames[0].TMs);
            Assert.Equal(10, frames[0].StartStep);
            Assert.Equal(19, frames[0].EndStep);
            Assert.Equal(ScipTcpStub.ExpectedDistances(0, 10), frames[0].DistanceMm);
            Assert.Equal(ScipTcpStub.ExpectedDistances(1, 10), frames[1].DistanceMm);
            Assert.Null(frames[0].IntensityQ);
        }

        await client.ReleaseAsync().WaitAsync(TestTimeout);
        Assert.Equal(SensorState.Disconnected, client.State);

        // ReleaseAsync が QT を送っていること (既存 PJM との排他 — 掴みっぱなし禁止)
        await stub.QtReceived.WaitAsync(TestTimeout);
        Assert.Contains("BM", stub.ReceivedCommands);
        Assert.Contains("MD0010001900000", stub.ReceivedCommands); // 無限連続 (回数 00)
    }

    [Fact]
    public async Task Reconnects_WithExponentialBackoff_CappedAtLastValue()
    {
        // 先頭 5 接続は accept 直後に切断 → backoff [5,10,20] を消費し 20 で頭打ち → 6 回目で成功
        using var stub = new ScipTcpStub(frameCount: 1, startStep: 10, endStep: 12, failFirstConnections: 5);
        stub.Start();

        var delays = new List<int>();
        var frameReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var client = new ScipClient(
            MakeConfig(stub.Port, new[] { 5, 10, 20 }),
            startStep: 10,
            endStep: 12,
            tickProvider: () => 0,
            delayAsync: (ms, _) =>
            {
                lock (delays)
                {
                    delays.Add(ms);
                }

                return Task.CompletedTask;
            });

        client.OnScan += _ => frameReceived.TrySetResult();

        await client.ConnectAsync(CancellationToken.None).WaitAsync(TestTimeout);
        await frameReceived.Task.WaitAsync(TestTimeout);

        Assert.Equal(SensorState.Streaming, client.State);
        lock (delays)
        {
            Assert.Equal(new[] { 5, 10, 20, 20, 20 }, delays);
        }

        await client.ReleaseAsync().WaitAsync(TestTimeout);
    }

    [Fact]
    public async Task Frames_SplitAcrossTcpSegments_AreReassembled()
    {
        // スタブが 3 バイト刻みで送出 (NoDelay) → 行・ブロックが TCP セグメント跨ぎで届いても復元できること。
        // 30 距離 × 3 文字 = 90 文字 → 64+26 の複数データ行にも同時に跨る。
        using var stub = new ScipTcpStub(frameCount: 2, startStep: 100, endStep: 129, writeChunkSize: 3);
        stub.Start();

        var frames = new List<ScanFrame>();
        var twoFramesReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var client = new ScipClient(
            MakeConfig(stub.Port), startStep: 100, endStep: 129,
            tickProvider: () => 0, delayAsync: (_, _) => Task.CompletedTask);

        client.OnScan += frame =>
        {
            lock (frames)
            {
                frames.Add(frame);
                if (frames.Count == 2)
                {
                    twoFramesReceived.TrySetResult();
                }
            }
        };

        await client.ConnectAsync(CancellationToken.None).WaitAsync(TestTimeout);
        await twoFramesReceived.Task.WaitAsync(TestTimeout);

        lock (frames)
        {
            Assert.Equal(ScipTcpStub.ExpectedDistances(0, 30), frames[0].DistanceMm);
            Assert.Equal(ScipTcpStub.ExpectedDistances(1, 30), frames[1].DistanceMm);
        }

        await client.ReleaseAsync().WaitAsync(TestTimeout);
    }

    [Fact]
    public async Task CorruptedFrameChecksum_GoesThroughErrorPath_ThenRecoversByReconnect()
    {
        // 初回接続の最初のフレームのデータ行チェックサムを破損させる:
        // パース例外は握りつぶされず Error → バックオフ → 再接続 → 正常フレーム受信で復旧すること。
        using var stub = new ScipTcpStub(
            frameCount: 1, startStep: 10, endStep: 14, corruptFirstDataFrame: true);
        stub.Start();

        var delays = new List<int>();
        var goodFrame = new TaskCompletionSource<ScanFrame>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var client = new ScipClient(
            MakeConfig(stub.Port), startStep: 10, endStep: 14,
            tickProvider: () => 0,
            delayAsync: (ms, _) =>
            {
                lock (delays)
                {
                    delays.Add(ms);
                }

                return Task.CompletedTask;
            });

        client.OnScan += frame => goodFrame.TrySetResult(frame);

        await client.ConnectAsync(CancellationToken.None).WaitAsync(TestTimeout);
        ScanFrame received = await goodFrame.Task.WaitAsync(TestTimeout);

        // 破損フレームは OnScan へ流れず、再接続後の正常フレームのみ届く
        Assert.Equal(ScipTcpStub.ExpectedDistances(0, 5), received.DistanceMm);
        lock (delays)
        {
            Assert.NotEmpty(delays); // 破損フレームで必ず一度は Error → バックオフを通過している
        }

        Assert.Equal(SensorState.Streaming, client.State);
        await client.ReleaseAsync().WaitAsync(TestTimeout);
    }

    [Fact]
    public async Task ConnectAsync_CalledTwice_Throws()
    {
        using var stub = new ScipTcpStub(frameCount: 1, startStep: 10, endStep: 12);
        stub.Start();

        await using var client = new ScipClient(
            MakeConfig(stub.Port), startStep: 10, endStep: 12,
            tickProvider: () => 0, delayAsync: (_, _) => Task.CompletedTask);

        await client.ConnectAsync(CancellationToken.None).WaitAsync(TestTimeout);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.ConnectAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ReleaseAsync_WithoutConnect_IsSafeAndIdempotent()
    {
        var client = new ScipClient(
            MakeConfig(port: 1), tickProvider: () => 0, delayAsync: (_, _) => Task.CompletedTask);

        await client.ReleaseAsync().WaitAsync(TestTimeout);
        await client.ReleaseAsync().WaitAsync(TestTimeout);
        await client.DisposeAsync();

        Assert.Equal(SensorState.Disconnected, client.State);
    }

    [Fact]
    public void Constructor_EmptyBackoffArray_Throws()
    {
        var config = new SensorNetConfig("127.0.0.1", 10940, 3000, Array.Empty<int>(), 5000);

        Assert.Throws<ArgumentException>(() => new ScipClient(config));
    }

    // ------------------------------------------------------------------
    // 最小 SCIP2.0 TCP スタブ (テスト専用・本ファイル内に閉じる)
    // ------------------------------------------------------------------

    /// <summary>
    /// 127.0.0.1 のエフェメラルポート (port 0 バインド) で待ち受ける最小 SCIP スタブ。
    /// BM/MD/QT に SCIP2.0 形式で応答し、MD 受理後に frameCount 個の測距フレームを配信する。
    /// failFirstConnections 指定時は先頭 N 接続を accept 直後に切断する (再接続テスト用)。
    /// </summary>
    private sealed class ScipTcpStub : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly TaskCompletionSource _qtReceived =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<string> _received = new();
        private readonly int _frameCount;
        private readonly int _startStep;
        private readonly int _endStep;
        private readonly int _writeChunkSize;
        private readonly bool _corruptFirstDataFrame;
        private int _failRemaining;
        private int _serveCount;
        private Task? _acceptLoop;

        public ScipTcpStub(
            int frameCount,
            int startStep,
            int endStep,
            int failFirstConnections = 0,
            int writeChunkSize = 0,
            bool corruptFirstDataFrame = false)
        {
            _frameCount = frameCount;
            _startStep = startStep;
            _endStep = endStep;
            _failRemaining = failFirstConnections;
            _writeChunkSize = writeChunkSize;
            _corruptFirstDataFrame = corruptFirstDataFrame;
            _listener = new TcpListener(IPAddress.Loopback, 0);
        }

        public int Port { get; private set; }

        public Task QtReceived => _qtReceived.Task;

        public IReadOnlyList<string> ReceivedCommands
        {
            get
            {
                lock (_received)
                {
                    return _received.ToArray();
                }
            }
        }

        /// <summary>フレーム i の期待距離列 (クライアント側アサートと共有する決定的パターン)。</summary>
        public static ushort[] ExpectedDistances(int frameIndex, int count)
        {
            var distances = new ushort[count];
            for (int j = 0; j < count; j++)
            {
                distances[j] = (ushort)(1000 + (frameIndex * 100) + j);
            }

            return distances;
        }

        public void Start()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptLoop = Task.Run(AcceptLoopAsync);
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
            try
            {
                _acceptLoop?.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException)
            {
                // 終了時のキャンセル/切断例外は正常系
            }

            _cts.Dispose();
        }

        private async Task AcceptLoopAsync()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    TcpClient tcp = await _listener.AcceptTcpClientAsync(_cts.Token);
                    if (_failRemaining > 0)
                    {
                        _failRemaining--;
                        tcp.Dispose(); // ハンドシェイク前に即切断 → クライアント側は EOF
                        continue;
                    }

                    _ = Task.Run(() => ServeAsync(tcp));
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

        private async Task ServeAsync(TcpClient tcp)
        {
            int serveIndex = Interlocked.Increment(ref _serveCount) - 1;
            try
            {
                using TcpClient client = tcp;
                client.NoDelay = true; // 分割書き込みが即時セグメント送出されるようにする
                NetworkStream stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);

                string? line;
                while ((line = await reader.ReadLineAsync(_cts.Token)) != null)
                {
                    lock (_received)
                    {
                        _received.Add(line);
                    }

                    if (line == "BM")
                    {
                        await WriteAsync(stream, "BM\n" + ScipCodec.AppendChecksum("00") + "\n\n");
                    }
                    else if (line.StartsWith("MD", StringComparison.Ordinal))
                    {
                        await WriteAsync(stream, line + "\n" + ScipCodec.AppendChecksum("00") + "\n\n");
                        for (int i = 0; i < _frameCount; i++)
                        {
                            bool corrupt = _corruptFirstDataFrame && serveIndex == 0 && i == 0;
                            await WriteAsync(stream, BuildFrameBlock(i, corrupt));
                        }
                    }
                    else if (line == "QT")
                    {
                        await WriteAsync(stream, "QT\n" + ScipCodec.AppendChecksum("00") + "\n\n");
                        _qtReceived.TrySetResult();
                    }
                }
            }
            catch (Exception)
            {
                // クライアント切断・停止に伴う例外は正常系 (テスト対象はクライアント側)
            }
        }

        private string BuildFrameBlock(int frameIndex, bool corruptFirstDataLine = false)
        {
            int count = _endStep - _startStep + 1;
            ushort[] distances = ExpectedDistances(frameIndex, count);

            var block = new StringBuilder();
            block.Append($"MD{_startStep:D4}{_endStep:D4}00000").Append('\n');
            block.Append(ScipCodec.AppendChecksum("99")).Append('\n');
            block.Append(ScipCodec.AppendChecksum(ScipCodec.EncodeValue(25 * (frameIndex + 1), 4))).Append('\n');

            string data = string.Concat(distances.Select(d => ScipCodec.EncodeValue(d, 3)));
            bool firstDataLine = true;
            for (int i = 0; i < data.Length; i += ScipCodec.MaxDataCharsPerLine)
            {
                int chunkLength = Math.Min(ScipCodec.MaxDataCharsPerLine, data.Length - i);
                string line = ScipCodec.AppendChecksum(data.Substring(i, chunkLength));
                if (corruptFirstDataLine && firstDataLine)
                {
                    // チェックサム文字を意図的に別文字へ置換 → クライアント側は検証失敗 → Error → 再接続
                    char bad = line[^1] == '0' ? '1' : '0';
                    line = line[..^1] + bad;
                }

                block.Append(line).Append('\n');
                firstDataLine = false;
            }

            block.Append('\n');
            return block.ToString();
        }

        private async Task WriteAsync(NetworkStream stream, string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            if (_writeChunkSize <= 0)
            {
                await stream.WriteAsync(bytes, _cts.Token);
                return;
            }

            // 部分受信・行跨ぎ頑健性の検証用: 小さなチャンクへ分割して逐次送出する
            for (int i = 0; i < bytes.Length; i += _writeChunkSize)
            {
                int length = Math.Min(_writeChunkSize, bytes.Length - i);
                await stream.WriteAsync(bytes.AsMemory(i, length), _cts.Token);
                await Task.Yield();
            }
        }
    }
}
