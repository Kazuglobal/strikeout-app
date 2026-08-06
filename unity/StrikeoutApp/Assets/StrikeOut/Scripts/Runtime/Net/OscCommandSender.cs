#nullable enable
// Unity → センサーサービスの逆方向コマンド送信 (B→A, 既定 127.0.0.1:9101。正典 = docs/10 §10.1)。
// アドレスは正典どおり: SetMode → /mode (s layoutId, f targetSizePct)、Relearn → /bg/relearn (i frames 省略可)。
// サービス側 Program.cs は /mode, /bg/relearn, /calib/start, /ping を実装済み (/cmd/* という名前は使わない)。
// UDP はファイア&フォーゲット: 送信失敗でアプリを落とさず SendErrorCount で可視化する。

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using StrikeOut.Core;

namespace StrikeOut.Net
{
    /// <summary><see cref="ICommandSender"/> の OSC/UDP 実装。スレッドセーフ (内部ロックで直列化)。</summary>
    public sealed class OscCommandSender : ICommandSender
    {
        /// <summary>既定送信先ポート (docs/10 §10.1: B→A = 9101/UDP)。</summary>
        public const int DefaultPort = 9101;

        /// <summary>
        /// SIO_UDP_CONNRESET (0x9800000C)。Windows では送信先が未リッスンの場合の
        /// ICMP Port Unreachable が以後の送信で SocketException (ConnectionReset) になるため無効化する
        /// (サービス側 OscUdpSender と同一の対策)。
        /// </summary>
        private const int SioUdpConnReset = unchecked((int)0x9800000C);

        private readonly UdpClient _udp;
        private readonly IPEndPoint _destination;
        private readonly object _gate = new object();
        private long _sendErrorCount;
        private volatile bool _disposed;

        /// <param name="port">送信先ポート (127.0.0.1 固定。docs/10 §10.1: localhost 限定)。</param>
        public OscCommandSender(int port = DefaultPort)
        {
            if (port < 1 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(port), port, "ポートは 1..65535 で指定してください。");
            }

            _destination = new IPEndPoint(IPAddress.Loopback, port);
            _udp = new UdpClient();
            TryDisableUdpConnReset(_udp);
        }

        /// <summary>送信失敗回数 (サービス未起動等。致命ではないが運用 HUD で可視化する)。</summary>
        public long SendErrorCount => Interlocked.Read(ref _sendErrorCount);

        /// <inheritdoc/>
        /// <remarks>/mode (s layoutId, f targetSizePct)。docs/10 §10.1 / docs/03 §3.9.1。</remarks>
        public void SetMode(string layoutId, float targetSizePct)
        {
            if (layoutId == null)
            {
                throw new ArgumentNullException(nameof(layoutId));
            }

            if (layoutId.Length == 0)
            {
                throw new ArgumentException("layoutId が空です。", nameof(layoutId));
            }

            if (float.IsNaN(targetSizePct) || float.IsInfinity(targetSizePct) || targetSizePct <= 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(targetSizePct), targetSizePct, "targetSizePct は正の有限値で指定してください (例: Hard=0.70)。");
            }

            Send("/mode", new object[] { layoutId, targetSizePct });
        }

        /// <inheritdoc/>
        /// <remarks>/bg/relearn (引数なし = サービス側既定フレーム数で再学習)。</remarks>
        public void Relearn()
        {
            Send("/bg/relearn", Array.Empty<object>());
        }

        /// <summary>/bg/relearn (i frames): 学習フレーム数を明示して背景再学習を要求する。</summary>
        public void Relearn(int frames)
        {
            if (frames < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(frames), frames, "frames は 1 以上で指定してください。");
            }

            Send("/bg/relearn", new object[] { frames });
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            lock (_gate)
            {
                try
                {
                    _udp.Close();
                }
                catch (Exception)
                {
                    // 解放中の Close 失敗は無視 (以降使用しない)
                }
            }
        }

        private void Send(string address, object[] args)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(OscCommandSender));
            }

            // エンコード失敗 (不正引数) は呼び出し側バグのためそのまま伝播させる
            var datagram = OscCodec.Encode(address, args);

            lock (_gate)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(OscCommandSender));
                }

                try
                {
                    _udp.Send(datagram, datagram.Length, _destination);
                }
                catch (SocketException)
                {
                    // サービス未起動・一時的障害。UDP のため再送せずカウンタ計上のみ (次コマンドで自然回復)。
                    Interlocked.Increment(ref _sendErrorCount);
                }
            }
        }

        /// <summary>Windows 以外では未サポートのため失敗しても無視する (機能ではなく耐性の最適化)。</summary>
        private static void TryDisableUdpConnReset(UdpClient udp)
        {
            try
            {
                udp.Client.IOControl(SioUdpConnReset, new byte[] { 0 }, null);
            }
            catch (SocketException)
            {
                // 非 Windows / 権限不足: ConnReset 抑止なしで続行 (Send 側で SocketException を握る)
            }
            catch (PlatformNotSupportedException)
            {
                // 同上
            }
        }
    }
}
