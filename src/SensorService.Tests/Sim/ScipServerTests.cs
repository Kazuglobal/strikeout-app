using System.Net;
using System.Net.Sockets;
using System.Text;
using StrikeOut.SensorService.Contracts;
using StrikeOut.SensorService.SensorIO;
using StrikeOut.Simulator;
using Xunit;

namespace StrikeOut.SensorService.Tests.Sim;

/// <summary>
/// ScipServer の統合テスト。127.0.0.1 のエフェメラルポート (port 0 バインド) で起動し、
/// SensorService の実装 (ScipClient) および生 TCP クライアントで SCIP2.0 挙動を検証する。
/// フレーム内容はフレーム番号由来のシナリオ時刻で決まるため、実時間に依存せず決定的。
/// </summary>
public class ScipServerTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    private static SensorNetConfig MakeConfig(int port) =>
        new(
            Host: "127.0.0.1",
            Port: port,
            ConnectTimeoutMs: 2000,
            ReconnectBackoffMs: new[] { 5, 10, 20 },
            ReconnectTargetMs: 5000);

    // ---- ScipClient (SensorService 実装) との統合 -------------------------

    [Fact]
    public async Task ScipClient_Connect_ReceivesTwoDeterministicFrames_ThenRelease()
    {
        var scenario = BallScenario.CreateDefault();
        await using var server = new ScipServer(port: 0, scenario);
        server.Start();

        var frames = new List<ScanFrame>();
        var twoFramesReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var client = new ScipClient(
            MakeConfig(server.Port),
            tickProvider: () => 42,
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

        await client.ConnectAsync(CancellationToken.None).WaitAsync(TestTimeout);
        Assert.Equal(SensorState.Streaming, client.State);

        await twoFramesReceived.Task.WaitAsync(TestTimeout);
        lock (frames)
        {
            // フレーム 0 はシナリオ時刻 0ms、フレーム 1 は 25ms (既定シナリオの初投 6000ms 前 = 背景のみ)
            Assert.Equal(0, frames[0].StartStep);
            Assert.Equal(1080, frames[0].EndStep);
            Assert.Equal(1081, frames[0].DistanceMm.Length);
            Assert.Equal(scenario.ComposeDistances(0), frames[0].DistanceMm);
            Assert.Equal(scenario.ComposeDistances(25), frames[1].DistanceMm);
        }

        await client.ReleaseAsync().WaitAsync(TestTimeout);
        Assert.Equal(SensorState.Disconnected, client.State);
    }

    // ---- 単一クライアント制限 --------------------------------------------

    [Fact]
    public async Task SecondConnection_IsRejected_WhileFirstStaysResponsive()
    {
        await using var server = new ScipServer(port: 0, BallScenario.CreateDefault());
        server.Start();

        using var first = await RawScipClient.ConnectAsync(server.Port);
        await first.SendAsync("BM\n");
        List<string> bmAck = await first.ReadBlockAsync();
        Assert.Equal("BM", bmAck[0]);
        Assert.Equal("00", ScipCodec.VerifyAndStripChecksum(bmAck[1]));

        // 2 本目は受理直後に切断される (実機の単一クライアント TCP と同挙動)
        using var second = await RawScipClient.ConnectAsync(server.Port);
        Assert.Null(await second.ReadLineOrNullOnDisconnectAsync());

        // 1 本目は引き続き応答する
        await first.SendAsync("PP\n");
        List<string> pp = await first.ReadBlockAsync();
        Assert.Equal("PP", pp[0]);
        Assert.Contains(pp, line => line.StartsWith("AFRT:540", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AfterClientDisconnects_NewConnectionIsAccepted()
    {
        await using var server = new ScipServer(port: 0, BallScenario.CreateDefault());
        server.Start();

        var first = await RawScipClient.ConnectAsync(server.Port);
        await first.SendAsync("BM\n");
        await first.ReadBlockAsync();
        first.Dispose();

        // サーバが切断を検知して単一クライアント枠を解放するまでリトライ (有限回で収束)
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var again = await RawScipClient.ConnectAsync(server.Port);
                await again.SendAsync("BM\n");
                List<string> ack = await again.ReadBlockAsync();
                Assert.Equal("BM", ack[0]);
                return;
            }
            catch (IOException) when (attempt < 100)
            {
                await Task.Delay(20);
            }
        }
    }

    // ---- MD ストリーミングと QT 停止 --------------------------------------

    [Fact]
    public async Task Md_StreamsScipFrames_AndQtStopsWithAck()
    {
        var scenario = BallScenario.CreateDefault();
        await using var server = new ScipServer(port: 0, scenario);
        server.Start();

        using var raw = await RawScipClient.ConnectAsync(server.Port);
        await raw.SendAsync("BM\n");
        await raw.ReadBlockAsync();

        await raw.SendAsync("MD0000108000000\n"); // 全ステップ・無限連続 (ScipCodec.BuildMd(0,1080,0,0,0) と同一)
        List<string> mdAck = await raw.ReadBlockAsync();
        Assert.Equal("MD0000108000000", mdAck[0]);
        Assert.Equal("00", ScipCodec.VerifyAndStripChecksum(mdAck[1]));

        // 最初のデータブロック = シナリオ時刻 0ms のフレーム (ScipCodec で復号できること)
        List<string> frameBlock = await raw.ReadBlockAsync();
        ScipMdFrame frame = ScipCodec.ParseMdFrame(frameBlock);
        Assert.Equal("99", frame.Status);
        Assert.Equal(0, frame.StartStep);
        Assert.Equal(1080, frame.EndStep);
        Assert.Equal(scenario.ComposeDistances(0), frame.DistanceMm);

        // QT: 送出済みフレームブロックを読み流し、QT 応答で停止が確認できること
        await raw.SendAsync("QT\n");
        List<string> block;
        int guard = 0;
        do
        {
            block = await raw.ReadBlockAsync();
            Assert.True(++guard < 50, "QT 応答が届く前にブロック数が上限を超えました");
        }
        while (block[0] != "QT");

        Assert.Equal("00", ScipCodec.VerifyAndStripChecksum(block[1]));
    }

    [Fact]
    public async Task Md_PartialRange_ReturnsOnlyRequestedSteps()
    {
        var scenario = BallScenario.CreateDefault();
        await using var server = new ScipServer(port: 0, scenario);
        server.Start();

        using var raw = await RawScipClient.ConnectAsync(server.Port);
        await raw.SendAsync("BM\n");
        await raw.ReadBlockAsync();

        await raw.SendAsync("MD0180090000000\n"); // docs/03 §3.6.1 の例 (start=180, end=900)
        await raw.ReadBlockAsync(); // 受理応答

        ScipMdFrame frame = ScipCodec.ParseMdFrame(await raw.ReadBlockAsync());
        Assert.Equal(180, frame.StartStep);
        Assert.Equal(900, frame.EndStep);
        Assert.Equal(721, frame.DistanceMm.Length);
        Assert.Equal(scenario.ComposeDistances(0).Skip(180).Take(721), frame.DistanceMm);
    }

    // ---- 投球イベント通知 -------------------------------------------------

    [Fact]
    public async Task OnThrowStreamed_FiresWhenThrowEntersStream_WithResolvedCell()
    {
        // 既定シナリオのセル 4 中心と同じ壁座標へ、シナリオ時刻 0ms に 1 投 → 最初のフレームに載る
        BallThrow cell4 = BallScenario.CreateDefault().Throws[4];
        var scenario = new BallScenario(new[] { new ThrowRequest(0, cell4.XWallMm, cell4.YWallMm) });

        await using var server = new ScipServer(port: 0, scenario);
        var streamedThrow = new TaskCompletionSource<BallThrow>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.OnThrowStreamed += t => streamedThrow.TrySetResult(t);
        server.Start();

        using var raw = await RawScipClient.ConnectAsync(server.Port);
        await raw.SendAsync("BM\n");
        await raw.ReadBlockAsync();
        await raw.SendAsync("MD0000108000000\n");
        await raw.ReadBlockAsync(); // 受理応答

        BallThrow streamed = await streamedThrow.Task.WaitAsync(TestTimeout);
        Assert.Equal(0, streamed.TimeMs);
        Assert.Equal(4, streamed.Cell);

        // フレーム 0 にはボールが注入されている (背景と異なる)
        ScipMdFrame frame = ScipCodec.ParseMdFrame(await raw.ReadBlockAsync());
        Assert.Equal(scenario.ComposeDistances(0), frame.DistanceMm);
        Assert.NotEqual(scenario.Background.ToArray(), frame.DistanceMm);
    }

    // ------------------------------------------------------------------
    // 生 TCP クライアント (テスト専用・本ファイル内に閉じる)
    // ------------------------------------------------------------------

    /// <summary>SCIP2.0 の行/ブロック単位で読み書きする最小の生クライアント。</summary>
    private sealed class RawScipClient : IDisposable
    {
        private readonly TcpClient _tcp;
        private readonly NetworkStream _stream;
        private readonly StreamReader _reader;

        private RawScipClient(TcpClient tcp)
        {
            _tcp = tcp;
            _tcp.NoDelay = true;
            _stream = _tcp.GetStream();
            _reader = new StreamReader(
                _stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        }

        public static async Task<RawScipClient> ConnectAsync(int port)
        {
            var tcp = new TcpClient();
            try
            {
                await tcp.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TestTimeout);
            }
            catch
            {
                tcp.Dispose();
                throw;
            }

            return new RawScipClient(tcp);
        }

        public async Task SendAsync(string command)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(command);
            await _stream.WriteAsync(bytes);
            await _stream.FlushAsync();
        }

        /// <summary>空行 (ブロック終端) までの行群を読む。EOF は IOException。</summary>
        public async Task<List<string>> ReadBlockAsync()
        {
            while (true)
            {
                var lines = new List<string>();
                while (true)
                {
                    string? line = await _reader.ReadLineAsync().WaitAsync(TestTimeout);
                    if (line is null)
                    {
                        throw new IOException("接続が相手側から閉じられました (EOF)。");
                    }

                    if (line.Length == 0)
                    {
                        break;
                    }

                    lines.Add(line);
                }

                if (lines.Count > 0)
                {
                    return lines;
                }
            }
        }

        /// <summary>切断検証用: EOF・リセットのいずれも null として返す (タイムアウトは例外)。</summary>
        public async Task<string?> ReadLineOrNullOnDisconnectAsync()
        {
            try
            {
                return await _reader.ReadLineAsync().WaitAsync(TestTimeout);
            }
            catch (IOException)
            {
                return null; // RST による切断も「拒否された」として扱う
            }
        }

        public void Dispose()
        {
            _reader.Dispose();
            _tcp.Dispose();
        }
    }
}
