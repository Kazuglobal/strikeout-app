// /hit・/heartbeatスキーマは docs/10_canonical_decisions.md (10.1) の契約と一致させること
// （本ファイルは送信専用で /hit・/heartbeat は扱わないが、同一OSCワイヤ実装 Strikeout.Networking.Osc
// を共有する）。B->A（Unity->センサーサービス）チャンネル: 127.0.0.1:9101/UDP、
// アドレス /calib/*, /mode, /ping。
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using Strikeout.Networking.Osc;

namespace Strikeout.Networking
{
    /// <summary>
    /// Thin sender for the B-&gt;A control channel (default 127.0.0.1:9101/UDP, network.json):
    /// <c>/calib/*</c> (calibration wizard commands), <c>/mode</c>, <c>/ping</c>. Callers supply plain
    /// CLR values (int/long/float/double/string/bool); this class maps them to OSC argument types and
    /// encodes/sends the packet.
    /// </summary>
    public sealed class OscCommandSender : MonoBehaviour
    {
        private UdpClient _udpClient;
        private IPEndPoint _targetEndPoint;

        public string Host { get; private set; } = "127.0.0.1";
        public int Port { get; private set; } = 9101;
        public bool IsConfigured { get; private set; }

        /// <summary>Points this sender at the B-&gt;A control channel endpoint. Safe to call again to
        /// reconfigure (e.g. after reloading network.json).</summary>
        public void Configure(string host, int port)
        {
            Host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host;
            Port = port;

            try
            {
                _targetEndPoint = new IPEndPoint(IPAddress.Parse(Host), Port);
            }
            catch (Exception ex)
            {
                Debug.LogError($"OscCommandSender: invalid endpoint {Host}:{Port}. {ex.Message}");
                IsConfigured = false;
                return;
            }

            _udpClient ??= new UdpClient();
            IsConfigured = true;
        }

        /// <summary>Encodes and sends an OSC message with the given address and arguments to the
        /// configured B-&gt;A endpoint. No-ops (with a warning) if <see cref="Configure"/> has not
        /// been called yet.</summary>
        public void Send(string address, params object[] args)
        {
            if (!IsConfigured || _udpClient == null || _targetEndPoint == null)
            {
                Debug.LogWarning($"OscCommandSender: Send('{address}') called before Configure(); ignoring.");
                return;
            }

            OscMessageDto message;
            try
            {
                message = new OscMessageDto(address, BuildArguments(args));
            }
            catch (ArgumentException ex)
            {
                Debug.LogError($"OscCommandSender: invalid OSC message for '{address}': {ex.Message}");
                return;
            }

            var bytes = OscEncoderDto.Encode(message);

            try
            {
                _udpClient.Send(bytes, bytes.Length, _targetEndPoint);
            }
            catch (SocketException ex)
            {
                Debug.LogWarning($"OscCommandSender: failed to send '{address}' to {Host}:{Port}: {ex.Message}");
            }
        }

        private static IReadOnlyList<OscArgumentDto> BuildArguments(object[] args)
        {
            if (args == null || args.Length == 0)
            {
                return Array.Empty<OscArgumentDto>();
            }

            var result = new OscArgumentDto[args.Length];
            for (var i = 0; i < args.Length; i++)
            {
                result[i] = ToOscArgument(args[i]);
            }

            return result;
        }

        private static OscArgumentDto ToOscArgument(object value) => value switch
        {
            int i => OscArgumentDto.Int32(i),
            long l => OscArgumentDto.Int64(l),
            float f => OscArgumentDto.Float32(f),
            double d => OscArgumentDto.Float32((float)d),
            bool b => OscArgumentDto.Int32(b ? 1 : 0),
            string s => OscArgumentDto.String(s),
            null => OscArgumentDto.String(string.Empty),
            _ => OscArgumentDto.String(value.ToString())
        };

        private void Close()
        {
            _udpClient?.Close();
            _udpClient = null;
            IsConfigured = false;
        }

        private void OnDestroy() => Close();

        private void OnApplicationQuit() => Close();
    }
}
