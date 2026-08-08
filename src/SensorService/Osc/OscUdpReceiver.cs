using System.Net;
using System.Net.Sockets;
using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.Osc;

/// <summary>
/// OSC 1.0/UDP 受信 (<see cref="IOscReceiver"/> 実装)。B→A の /cmd/* ・/calib/* 用
/// (既定運用: 127.0.0.1:9101。正典 = docs/10 §10.1)。
/// <see cref="Start"/> でバックグラウンド受信ループを開始し、受信スレッドから <see cref="OnMessage"/> を発火する。
/// デコード失敗は握りつぶさず <see cref="OnError"/> と <see cref="DecodeErrorCount"/> で可視化し、受信は継続する。
/// <see cref="Dispose"/> は ObjectDisposedException を外へ漏らさず安全に停止する。
/// </summary>
public sealed class OscUdpReceiver : IOscReceiver
{
    /// <summary>連続ソケットエラーがこの回数を超えたら受信ループを打ち切る (ホットループ防止)。</summary>
    private const int MaxConsecutiveSocketErrors = 8;

    private static readonly TimeSpan DisposeWaitLimit = TimeSpan.FromSeconds(1);

    /// <summary>コールバック実行中スレッドの目印。コールバック内からの Dispose の自己待ちデッドロックを防ぐ。</summary>
    [ThreadStatic]
    private static bool t_inCallback;

    private readonly UdpClient _client;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private Task? _loopTask;
    private long _decodeErrorCount;
    private volatile bool _disposed;

    /// <summary>受信・デコード成功した OSC メッセージ (受信ループのスレッドから発火)。</summary>
    public event Action<OscMessage>? OnMessage;

    /// <summary>デコード失敗・ソケット一時エラー・ハンドラ例外の可視化 (受信ループは継続)。</summary>
    public event Action<Exception>? OnError;

    /// <summary>実際にバインドされたポート (listenPort=0 指定時はエフェメラルポートの実値)。</summary>
    public int Port { get; }

    /// <summary>デコード失敗の累計件数。</summary>
    public long DecodeErrorCount => Interlocked.Read(ref _decodeErrorCount);

    /// <param name="listenPort">リッスンする UDP ポート (0–65535。0 はエフェメラル)。127.0.0.1 にバインドする。</param>
    /// <exception cref="ArgumentOutOfRangeException">listenPort が範囲外の場合。</exception>
    /// <exception cref="SocketException">バインド失敗 (ポート使用中等)。</exception>
    public OscUdpReceiver(int listenPort)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(listenPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(listenPort, 65535);

        // IPC は localhost 限定 (docs/10 §10.1) のためループバックへバインドし、外部からの受信を遮断する。
        _client = new UdpClient(new IPEndPoint(IPAddress.Loopback, listenPort));
        Port = ((IPEndPoint)_client.Client.LocalEndPoint!).Port;
    }

    /// <summary>
    /// バックグラウンド受信ループを開始する (1 回のみ)。
    /// </summary>
    /// <exception cref="ObjectDisposedException">Dispose 後に呼ばれた場合。</exception>
    /// <exception cref="InvalidOperationException">既に開始済みの場合。</exception>
    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loopTask is not null)
            {
                throw new InvalidOperationException("受信ループは既に開始されています (Start は 1 回のみ)。");
            }

            _loopTask = Task.Run(() => ReceiveLoopAsync(_cts.Token));
        }
    }

    /// <summary>
    /// 受信ループを停止しソケットを解放する。冪等。
    /// 停止起因の ObjectDisposedException / OperationCanceledException はループ内で吸収され、外へは漏れない。
    /// </summary>
    public void Dispose()
    {
        Task? loop;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            loop = _loopTask;
        }

        _cts.Cancel();
        _client.Dispose();

        // 停止を決定的にするため短時間だけループ終了を待つ。
        // コールバック内 (=ループ自身のスレッド) からの Dispose は自己待ちになるため待たない。
        if (loop is not null && !t_inCallback)
        {
            try
            {
                loop.Wait(DisposeWaitLimit);
            }
            catch (AggregateException)
            {
                // ループは全例外を内部処理して正常終了する設計。ここに来るのは想定外だが、
                // 障害は既に OnError で可視化済みであり、Dispose からは再送出しない。
            }
        }

        _cts.Dispose();
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var consecutiveSocketErrors = 0;

        while (!ct.IsCancellationRequested)
        {
            byte[] datagram;
            try
            {
                var result = await _client.ReceiveAsync(ct).ConfigureAwait(false);
                datagram = result.Buffer;
                consecutiveSocketErrors = 0;
            }
            catch (OperationCanceledException)
            {
                return; // Dispose/停止による正常終了
            }
            catch (ObjectDisposedException)
            {
                return; // Dispose によるソケット解放。外へ漏らさない
            }
            catch (SocketException) when (_disposed)
            {
                return; // Dispose 進行中のソケットエラーは正常終了扱い
            }
            catch (SocketException ex)
            {
                consecutiveSocketErrors++;
                RaiseError(ex);
                if (consecutiveSocketErrors >= MaxConsecutiveSocketErrors)
                {
                    RaiseError(new InvalidOperationException(
                        $"ソケットエラーが {consecutiveSocketErrors} 回連続したため受信ループを停止します " +
                        $"(port={Port})。", ex));
                    return;
                }

                continue;
            }

            OscMessage message;
            try
            {
                message = OscCodec.Decode(datagram);
            }
            catch (Exception ex)
            {
                // 不正データグラム: 握りつぶさずカウンタ + コールバックで可視化し、受信は継続する。
                Interlocked.Increment(ref _decodeErrorCount);
                RaiseError(ex);
                continue;
            }

            try
            {
                t_inCallback = true;
                OnMessage?.Invoke(message);
            }
            catch (Exception ex)
            {
                // 購読側の例外で受信ループを殺さない。OnError で可視化する。
                RaiseError(ex);
            }
            finally
            {
                t_inCallback = false;
            }
        }
    }

    private void RaiseError(Exception exception)
    {
        var handler = OnError;
        if (handler is null)
        {
            return;
        }

        try
        {
            t_inCallback = true;
            handler(exception);
        }
        catch
        {
            // エラー通知先自身の例外はこれ以上報告する経路がなく、
            // 受信ループを停止させないためここで留める (最後の防波堤)。
        }
        finally
        {
            t_inCallback = false;
        }
    }

    /// <summary>診断ログ用表記。</summary>
    public override string ToString() => $"OscUdpReceiver(127.0.0.1:{Port})";
}
