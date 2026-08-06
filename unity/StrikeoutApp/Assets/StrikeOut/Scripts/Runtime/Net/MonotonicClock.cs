#nullable enable
// OS 起動後ミリ秒の単調時計 (ICD の t_capture_ms / t_ms と同一時間軸。正典 = docs/10 §10.1 時刻契約)。
// Windows (スタンドアロン/エディタ) では kernel32 GetTickCount64 を P/Invoke し、
// センサーサービス側 (Environment.TickCount64 = GetTickCount64 相当) と同じ値系列を得る。
// それ以外のプラットフォームでは Environment.TickCount (int32) を 64bit へ折返し補正して代用する。

using System;
using StrikeOut.Core;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System.Runtime.InteropServices;
#endif

namespace StrikeOut.Net
{
    /// <summary>
    /// <see cref="IMonotonicClock"/> の実装。スレッドセーフ (受信スレッド/メインスレッド双方から読める)。
    /// </summary>
    public sealed class MonotonicClock : IMonotonicClock
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern ulong GetTickCount64();

        /// <summary>OS 起動後ミリ秒 (GetTickCount64)。単調非減少。</summary>
        public long NowMs => unchecked((long)GetTickCount64());
#else
        // フォールバック: Environment.TickCount は int32 (約 49.7 日で 2^32 折返し)。
        // 前回観測値より小さくなったら折返しとみなし上位ビットを加算して単調性を保つ。
        // 注意: サービス側 GetTickCount64 と厳密同一の時間軸ではない (非 Windows 開発環境向けの近似)。
        private readonly object _gate = new object();
        private bool _initialized;
        private uint _lastTick;
        private long _highBits;

        /// <summary>OS 起動後ミリ秒相当 (TickCount 折返し補正付き)。単調非減少。</summary>
        public long NowMs
        {
            get
            {
                lock (_gate)
                {
                    var now = unchecked((uint)Environment.TickCount);
                    if (!_initialized)
                    {
                        _initialized = true;
                    }
                    else if (now < _lastTick)
                    {
                        _highBits += 0x1_0000_0000L;
                    }

                    _lastTick = now;
                    return _highBits + now;
                }
            }
        }
#endif
    }
}
