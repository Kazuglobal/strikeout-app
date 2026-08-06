using System;

namespace StrikeOut.Core
{
    /// <summary>OS起動後ms の単調時計 (ICD の t_capture_ms と同一時間軸。Windows: GetTickCount64)。</summary>
    public interface IMonotonicClock
    {
        long NowMs { get; }
    }

    /// <summary>命中イベント供給元 (OSC :9100 受信)。イベントはメインスレッドで発火される契約。</summary>
    public interface IHitSource : IDisposable
    {
        /// <summary>命中イベント (confidence 足切り前の生イベント)。</summary>
        event Action<HitEventIn> OnHit;

        /// <summary>ハートビート由来のセンサー状態。途絶 (1500ms) は Disconnected へフォールバックする。</summary>
        SensorState SensorState { get; }

        /// <summary>受信開始。</summary>
        void Start();

        /// <summary>メインスレッドから毎フレーム呼ばれ、受信キューを排出して OnHit を発火する。</summary>
        void Pump();
    }

    /// <summary>センサーサービスへの逆方向コマンド送信 (OSC :9101, docs/10 §10.1 / docs/03 §3.9.1)。</summary>
    public interface ICommandSender : IDisposable
    {
        /// <summary>レイアウト切替 (/mode : s layoutId, f targetSizePct)。</summary>
        void SetMode(string layoutId, float targetSizePct);

        /// <summary>背景再学習要求 (/bg/relearn : i frames は省略可)。</summary>
        void Relearn();
    }

    /// <summary>UI 文言カタログ (messages.ja.json / messages.en.json, docs/05 §5.4.6)。</summary>
    public interface IMessageCatalog
    {
        /// <summary>キーの現在言語文言。無ければキー自身を返す (落とさない)。</summary>
        string Get(string key);

        string Language { get; }
        void SetLanguage(string lang);
    }

    /// <summary>決定的な乱数供給 (テストではシード固定)。</summary>
    public interface IRng
    {
        /// <summary>[0, maxExclusive) の整数。</summary>
        int Next(int maxExclusive);

        /// <summary>[0, 1) の実数。</summary>
        float Value();
    }
}
