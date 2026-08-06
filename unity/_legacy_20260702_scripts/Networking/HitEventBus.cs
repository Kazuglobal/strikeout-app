// /hit・/heartbeatスキーマは docs/10_canonical_decisions.md (10.1) の契約と一致させること。
using System;

namespace Strikeout.Networking
{
    /// <summary>
    /// Static publish/subscribe hub between <see cref="OscUdpReceiver"/> (publisher, on the Unity
    /// main thread via Update) and every game-mode/UI subscriber (Strikeout.Core.GameStateMachine,
    /// Strikeout.Core.ModeManager, Strikeout.Audio.AudioManager, and future consumers).
    ///
    /// FIXED BY TASK CONTRACT: event names/signatures must not change, since multiple parallel-agent
    /// files already depend on this exact shape.
    /// </summary>
    public static class HitEventBus
    {
        public static event Action<HitEventDto> OnHit;
        public static event Action<HeartbeatEventDto> OnHeartbeat;

        /// <summary>Called by <see cref="OscUdpReceiver"/> (main thread only) once a decoded hit has
        /// been dequeued from the receive-thread-safe queue.</summary>
        public static void PublishHit(HitEventDto hit) => OnHit?.Invoke(hit);

        /// <summary>Called by <see cref="OscUdpReceiver"/> (main thread only) once a decoded
        /// heartbeat has been dequeued from the receive-thread-safe queue.</summary>
        public static void PublishHeartbeat(HeartbeatEventDto heartbeat) => OnHeartbeat?.Invoke(heartbeat);
    }
}
