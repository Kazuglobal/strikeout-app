using System.Net.Sockets;
using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.Osc;

/// <summary>
/// OSC 1.0/UDP 送信 (<see cref="IOscSender"/> 実装)。
/// 送信先は構築時に固定 (既定運用: 127.0.0.1:9100 = A→B /hit・/heartbeat。正典 = docs/10 §10.1)。
/// <see cref="Send"/> はスレッドセーフ (内部ロックで直列化)。
/// </summary>
public sealed class OscUdpSender : IOscSender
{
    /// <summary>
    /// SIO_UDP_CONNRESET (0x9800000C)。Windows では接続先が未リッスンの場合の
    /// ICMP Port Unreachable が以後の送信で SocketException (ConnectionReset) になるため無効化する。
    /// </summary>
    private const int SioUdpConnReset = unchecked((int)0x9800000C);

    private readonly UdpClient _client;
    private readonly object _gate = new();
    private readonly string _destination;
    private bool _disposed;

    /// <param name="host">送信先ホスト (例: "127.0.0.1")。</param>
    /// <param name="port">送信先 UDP ポート (1–65535)。</param>
    /// <exception cref="ArgumentException">host が空の場合。</exception>
    /// <exception cref="ArgumentOutOfRangeException">port が範囲外の場合。</exception>
    /// <exception cref="SocketException">ホスト名解決に失敗した場合。</exception>
    public OscUdpSender(string host, int port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);

        _destination = $"{host}:{port}";
        _client = new UdpClient();
        try
        {
            DisableIcmpUnreachableReset(_client);
            _client.Connect(host, port);
        }
        catch
        {
            _client.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 単一 OSC メッセージを送出する。エンコードはロック外で行い、ソケット送信のみ直列化する。
    /// </summary>
    /// <exception cref="ArgumentException">アドレス不正・未対応型引数 (OscCodec 検証)。</exception>
    /// <exception cref="ObjectDisposedException">Dispose 後に呼ばれた場合。</exception>
    /// <exception cref="SocketException">OS レベルの送信失敗。</exception>
    public void Send(string address, params object[] args)
    {
        var datagram = OscCodec.Encode(address, args ?? throw new ArgumentNullException(nameof(args)));

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var sent = _client.Send(datagram, datagram.Length);
            if (sent != datagram.Length)
            {
                throw new SocketException((int)SocketError.MessageSize);
            }
        }
    }

    /// <summary>冪等。以後の <see cref="Send"/> は ObjectDisposedException。</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _client.Dispose();
        }
    }

    /// <summary>送信先表記 (診断ログ用)。</summary>
    public override string ToString() => $"OscUdpSender({_destination})";

    private static void DisableIcmpUnreachableReset(UdpClient client)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            client.Client.IOControl(SioUdpConnReset, new byte[] { 0 }, null);
        }
        catch (SocketException)
        {
            // 本設定は「受信側不在時に送信を落とさない」ための任意最適化であり、
            // 未対応環境では OS 既定動作 (ConnectionReset が Send で顕在化) のまま続行する。
            // その場合のエラーは Send の SocketException として呼出し元へ可視化される。
        }
    }
}
