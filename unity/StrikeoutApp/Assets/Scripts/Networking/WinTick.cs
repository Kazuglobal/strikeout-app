// 時刻契約（docs/10_canonical_decisions.md 10.1）: SensorServiceとUnityは同一Windows機で動作し、
// 両者とも「OS起動後ミリ秒」(Windows GetTickCount64) を共通時計として使う。SensorService(.NET8)側は
// Environment.TickCount64 を使用する。Unity側はここで GetTickCount64 を P/Invoke し、同じ時計を得る。
// Unix時刻・Stopwatch起点・Time.realtimeSinceStartupは使わない（プロセス間で比較不能なため）。
using System.Runtime.InteropServices;

namespace Strikeout.Networking
{
    /// <summary>
    /// Wraps the Win32 <c>GetTickCount64</c> API so Unity can read the same "OS-uptime milliseconds"
    /// clock SensorService uses via <c>Environment.TickCount64</c>, making <c>HitEventDto.TCaptureMs</c>
    /// / <c>HeartbeatEventDto.TMs</c> directly comparable to Unity-side receive timestamps for
    /// end-to-end latency measurement.
    /// </summary>
    public static class WinTick
    {
        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        /// <summary>Milliseconds since Windows startup, matching SensorService's Environment.TickCount64.</summary>
        public static long NowMs() => (long)GetTickCount64();
    }
}
