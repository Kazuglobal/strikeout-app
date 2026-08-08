using System;
using StrikeOut.Core;

namespace StrikeOut.Modes
{
    /// <summary>
    /// 画面状態遷移 (docs/05 §5.4.1 の正準遷移図)。
    /// コルーチンを使わず Tick(nowMs, dtSec) 駆動にして EditMode テスト可能にしている。
    /// アイドル既定値は docs/10 §10.4 正準: modeSelectIdleSec=45 / resultIdleSec=20 / playRetireSec=60。
    /// </summary>
    public sealed class ScreenStateMachine
    {
        public const float DefaultModeSelectIdleSec = 45f;
        public const float DefaultResultIdleSec = 20f;
        public const float DefaultPlayRetireSec = 60f;
        public const float CountdownStepSec = 0.6f;   // 3→2→1→START! (各600ms)
        public const int CountdownStart = 3;

        private readonly EventBus _bus;
        private readonly float _modeSelectIdleSec;
        private readonly float _resultIdleSec;
        private readonly float _playRetireSec;

        private float _idleSec;            // 現在状態での無入力経過秒
        private float _countdownSec;       // カウントダウン経過秒
        private int _lastCountdownValue;
        private ScreenState _stateBeforePause = ScreenState.Play;

        public ScreenState State { get; private set; }

        /// <summary>センサー状態 (Streaming 以外が heartbeat 喪失に相当)。</summary>
        public SensorState SensorState { get; private set; } = SensorState.Disconnected;

        /// <summary>Play が終了条件で終わった (Result へ遷移すべき) ことを app が通知するフック。</summary>
        public event Action OnPlayFinishedRequested;

        public ScreenStateMachine(EventBus bus,
                                  float modeSelectIdleSec = DefaultModeSelectIdleSec,
                                  float resultIdleSec = DefaultResultIdleSec,
                                  float playRetireSec = DefaultPlayRetireSec)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _modeSelectIdleSec = modeSelectIdleSec;
            _resultIdleSec = resultIdleSec;
            _playRetireSec = playRetireSec;
            State = ScreenState.Boot;
        }

        // ---- 外部トリガ ----

        /// <summary>設定・較正ファイルの読込完了 (Boot → CalibCheck)。</summary>
        public void NotifyBooted() => Transition(ScreenState.CalibCheck);

        /// <summary>較正の有効性確認結果 (CalibCheck → Attract / StaffCalib)。</summary>
        public void NotifyCalibrationChecked(bool valid)
        {
            Require(ScreenState.CalibCheck);
            Transition(valid ? ScreenState.Attract : ScreenState.StaffCalib);
        }

        /// <summary>較正ウィザード完了 (StaffCalib → Attract)。</summary>
        public void NotifyCalibrationDone()
        {
            Require(ScreenState.StaffCalib);
            Transition(ScreenState.Attract);
        }

        /// <summary>命中またはスタッフ操作による入力 (アイドル計測をリセットし、Attract ならウェイクする)。</summary>
        public void NotifyInput()
        {
            _idleSec = 0f;
            if (State == ScreenState.Attract) Transition(ScreenState.ModeSelect);
        }

        /// <summary>モード確定 (ModeSelect → Ready)。</summary>
        public void NotifyModeSelected()
        {
            Require(ScreenState.ModeSelect);
            Transition(ScreenState.Ready);
        }

        /// <summary>スタート操作 (Ready → Countdown)。</summary>
        public void NotifyStart()
        {
            Require(ScreenState.Ready);
            _countdownSec = 0f;
            _lastCountdownValue = CountdownStart + 1;
            Transition(ScreenState.Countdown);
            PublishCountdown(CountdownStart);
        }

        /// <summary>モードの終了条件成立 (Play → Result)。</summary>
        public void NotifyPlayFinished()
        {
            if (State != ScreenState.Play && State != ScreenState.Paused) return;
            Transition(ScreenState.Result);
        }

        /// <summary>リザルトから続けて遊ぶ (Result → ModeSelect)。</summary>
        public void NotifyPlayAgain()
        {
            Require(ScreenState.Result);
            Transition(ScreenState.ModeSelect);
        }

        /// <summary>アトラクトへ戻す (スタッフ Esc 操作など。どの状態からでも可)。</summary>
        public void NotifyReturnToAttract()
        {
            if (State == ScreenState.Boot || State == ScreenState.CalibCheck) return;
            Transition(ScreenState.Attract);
        }

        /// <summary>センサー状態の変化。Play 中の切断は Paused、復旧で Play へ戻す (docs/05 §5.4.1 注記)。</summary>
        public void NotifySensorState(SensorState sensorState)
        {
            if (SensorState == sensorState) return;
            SensorState = sensorState;
            _bus.Publish(new SensorChanged(sensorState));

            bool lost = sensorState != SensorState.Streaming;
            if (lost && State == ScreenState.Play)
            {
                _stateBeforePause = State;
                Transition(ScreenState.Paused);
            }
            else if (!lost && State == ScreenState.Paused)
            {
                Transition(_stateBeforePause);   // 一時停止前の状態 (= Play) へ復帰する
            }
        }

        // ---- 時間進行 ----

        /// <summary>毎フレーム進行。dtSec は前フレームからの経過秒。</summary>
        public void Tick(long nowMs, float dtSec)
        {
            if (dtSec < 0f)
                throw new ArgumentOutOfRangeException(nameof(dtSec), dtSec, "経過時間は 0 以上");

            switch (State)
            {
                case ScreenState.Countdown:
                    TickCountdown(dtSec);
                    break;

                case ScreenState.ModeSelect:
                    if (Elapse(dtSec, _modeSelectIdleSec)) Transition(ScreenState.Attract);
                    break;

                case ScreenState.Ready:
                    // Ready の放置も モード選択と同じ扱いでアトラクトへ戻す。
                    if (Elapse(dtSec, _modeSelectIdleSec)) Transition(ScreenState.Attract);
                    break;

                case ScreenState.Result:
                    if (Elapse(dtSec, _resultIdleSec)) Transition(ScreenState.Attract);
                    break;

                case ScreenState.Play:
                    // 無入力リタイア: NotifyInput が来ない限り経過し、超過で Result へ。
                    if (Elapse(dtSec, _playRetireSec))
                    {
                        OnPlayFinishedRequested?.Invoke();
                        Transition(ScreenState.Result);
                    }
                    break;
            }
        }

        // ---- 内部 ----

        private void TickCountdown(float dtSec)
        {
            _countdownSec += dtSec;

            // 経過に応じて 3 → 2 → 1 → 0(START!) を1度ずつ通知する。
            int step = (int)(_countdownSec / CountdownStepSec);
            int value = CountdownStart - step;
            if (value < _lastCountdownValue && value >= 0)
            {
                PublishCountdown(value);
            }
            if (value < 0) Transition(ScreenState.Play);
        }

        private void PublishCountdown(int value)
        {
            _lastCountdownValue = value;
            _bus.Publish(new CountdownTick(value));
        }

        /// <summary>アイドル経過を進め、閾値超過なら true。閾値 0 以下は無効 (経過させない)。</summary>
        private bool Elapse(float dtSec, float limitSec)
        {
            if (limitSec <= 0f) return false;
            _idleSec += dtSec;
            return _idleSec >= limitSec;
        }

        private void Transition(ScreenState next)
        {
            if (State == next) return;
            var prev = State;
            State = next;
            _idleSec = 0f;
            _bus.Publish(new ScreenChanged(prev, next));
        }

        private void Require(ScreenState expected)
        {
            if (State != expected)
                throw new InvalidOperationException($"状態 {expected} でのみ有効な操作 (現在: {State})");
        }
    }
}
