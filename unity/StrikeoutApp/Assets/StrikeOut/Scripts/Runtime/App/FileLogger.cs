using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace StrikeOut.App
{
    /// <summary>
    /// 追記式のローリングファイルロガー。E2E がこのログ行をアサートするため、
    /// 書式 (1行1エントリ・ISO8601 + レベル + メッセージ) を安易に変えないこと。
    /// 書き込み失敗でアプリを落とさない (エラー数のみ計上)。
    /// </summary>
    public sealed class FileLogger : IDisposable
    {
        private readonly object _gate = new object();
        private readonly string _path;
        private readonly long _maxBytes;
        private StreamWriter _writer;
        private bool _disposed;

        /// <summary>書き込み失敗回数 (診断用)。</summary>
        public long WriteErrorCount { get; private set; }

        public FileLogger(string path, int maxSizeMb = 20)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("ログパスが空です", nameof(path));
            if (maxSizeMb < 1)
                throw new ArgumentOutOfRangeException(nameof(maxSizeMb), maxSizeMb, "上限は 1MB 以上");

            _path = path;
            _maxBytes = maxSizeMb * 1024L * 1024L;
            TryOpen();
        }

        public void Info(string message) => Write("INFO", message);
        public void Warn(string message) => Write("WARN", message);
        public void Error(string message) => Write("ERROR", message);

        public void Error(string message, Exception ex)
        {
            Write("ERROR", ex == null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");
        }

        private void Write(string level, string message)
        {
            lock (_gate)
            {
                if (_disposed || _writer == null) return;
                try
                {
                    // 改行はリテラル化して 1 行 1 エントリを維持する (ログ解析の前提)。
                    string safe = (message ?? string.Empty).Replace("\r", "").Replace("\n", "\\n");
                    string stamp = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
                    _writer.WriteLine($"{stamp} [{level}] {safe}");
                    _writer.Flush();
                    RotateIfNeeded();
                }
                catch (Exception)
                {
                    // ログ書き込みの失敗でゲーム進行を止めない。
                    WriteErrorCount++;
                }
            }
        }

        private void RotateIfNeeded()
        {
            if (_writer.BaseStream.Length < _maxBytes) return;

            _writer.Dispose();
            _writer = null;
            try
            {
                File.Move(_path, _path + ".1", true);
            }
            catch (Exception)
            {
                WriteErrorCount++;
            }
            TryOpen();
        }

        private void TryOpen()
        {
            try
            {
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                _writer = new StreamWriter(
                    new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                    new UTF8Encoding(false));
            }
            catch (Exception)
            {
                _writer = null;
                WriteErrorCount++;
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                try
                {
                    _writer?.Flush();
                    _writer?.Dispose();
                }
                catch (Exception)
                {
                    WriteErrorCount++;
                }
                _writer = null;
            }
        }
    }
}
