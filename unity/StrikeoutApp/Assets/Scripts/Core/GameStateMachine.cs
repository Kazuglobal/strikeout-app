using System;
using UnityEngine;
using Strikeout.Config;
using Strikeout.Networking;

namespace Strikeout.Core
{
    /// <summary>
    /// Top-level screen state (docs/05_game_design.md 5.4.1):
    /// Boot -&gt; Attract -&gt; ModeSelect -&gt; Playing -&gt; Result -&gt; Attract, with a Calibrating
    /// side-state reachable from staff hotkey and a SensorError side-state reachable from any
    /// sensor-dependent state when heartbeats stop arriving.
    /// </summary>
    public enum GameState
    {
        Boot,
        Attract,
        ModeSelect,
        Calibrating,
        Playing,
        Result,
        SensorError
    }

    /// <summary>
    /// Drives the screen state machine described above. Auto-advances on inactivity using the
    /// canonical idle timeouts in <see cref="Strikeout.Config.ModesConfigDto"/>
    /// (docs/10_canonical_decisions.md 10.4: ModeSelectIdleSec=45s, ResultIdleSec=20s,
    /// PlayRetireSec=60s) and watches sensor health via
    /// <see cref="Strikeout.Networking.HitEventBus"/>.OnHeartbeat, moving to
    /// <see cref="GameState.SensorError"/> once no heartbeat has arrived for
    /// <c>ModesConfigDto.HeartbeatLostMs</c> (canonical 1500ms).
    ///
    /// DEPENDENCY ASSUMPTION: Strikeout.Networking.HitEventBus exposes
    /// <c>public static event Action&lt;HitEventDto&gt; OnHit</c> and
    /// <c>public static event Action&lt;HeartbeatEventDto&gt; OnHeartbeat</c> (per task contract).
    /// Both payload schemas must stay wire-compatible with the canonical `/hit` and `/heartbeat`
    /// OSC contracts in docs/10_canonical_decisions.md (10.1).
    /// </summary>
    public sealed class GameStateMachine : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("If true, Start() immediately transitions Boot -> Attract. Disable if a bootstrap script needs to run first (e.g. load calibration before showing Attract).")]
        private bool _autoBootToAttract = true;

        private ModesConfigDto _config = new ModesConfigDto();

        private float _idleTimerSec;
        private float _heartbeatSilenceMs;
        private bool _sensorEverConnected;
        private GameState _stateBeforeSensorError = GameState.Attract;

        public GameState CurrentState { get; private set; } = GameState.Boot;

        /// <summary>Raised on every state transition as (previous, next).</summary>
        public event Action<GameState, GameState> StateChanged;

        /// <summary>Raised when a mode is confirmed from the ModeSelect screen, just before transitioning to Playing.</summary>
        public event Action<string> ModeSelectionConfirmed;

        /// <summary>Supplies the canonical timing/threshold parameters (idle timeouts, heartbeat-lost threshold).</summary>
        public void Configure(ModesConfigDto config) => _config = config ?? new ModesConfigDto();

        private void OnEnable()
        {
            HitEventBus.OnHit += HandleHit;
            HitEventBus.OnHeartbeat += HandleHeartbeat;
        }

        private void OnDisable()
        {
            HitEventBus.OnHit -= HandleHit;
            HitEventBus.OnHeartbeat -= HandleHeartbeat;
        }

        private void Start()
        {
            if (_autoBootToAttract && CurrentState == GameState.Boot)
            {
                TransitionTo(GameState.Attract);
            }
        }

        private void Update()
        {
            var dt = Time.unscaledDeltaTime;
            TickHeartbeatWatchdog(dt);
            TickIdleTimeout(dt);
        }

        private void TickHeartbeatWatchdog(float dt)
        {
            // Calibration has its own recovery flow, and Boot precedes any sensor connection attempt.
            if (CurrentState == GameState.Boot || CurrentState == GameState.Calibrating)
            {
                return;
            }

            _heartbeatSilenceMs += dt * 1000f;

            if (_sensorEverConnected && CurrentState != GameState.SensorError &&
                _heartbeatSilenceMs >= _config.HeartbeatLostMs)
            {
                _stateBeforeSensorError = CurrentState;
                TransitionTo(GameState.SensorError);
            }
        }

        private void TickIdleTimeout(float dt)
        {
            _idleTimerSec += dt;

            switch (CurrentState)
            {
                case GameState.ModeSelect when _idleTimerSec >= _config.ModeSelectIdleSec:
                    TransitionTo(GameState.Attract);
                    break;

                case GameState.Result when _idleTimerSec >= _config.ResultIdleSec:
                    TransitionTo(GameState.Attract);
                    break;

                case GameState.Playing when _idleTimerSec >= _config.PlayRetireSec:
                    // Abandoned play session: return straight to Attract (docs/05_game_design.md 5.4.1 mermaid: PLAY -> ATTRACT).
                    TransitionTo(GameState.Attract);
                    break;
            }
        }

        private void HandleHit(HitEventDto hit)
        {
            NotifyActivity();

            if (CurrentState == GameState.Attract)
            {
                // Any accepted hit during Attract wakes the machine into mode selection (docs/05_game_design.md 5.4.2).
                TransitionTo(GameState.ModeSelect);
            }
        }

        private void HandleHeartbeat(HeartbeatEventDto heartbeat)
        {
            _sensorEverConnected = true;
            _heartbeatSilenceMs = 0f;

            if (CurrentState == GameState.SensorError && heartbeat.State == SensorState.Streaming)
            {
                TransitionTo(_stateBeforeSensorError);
            }
        }

        /// <summary>Resets the current state's idle timer; call on any staff/player interaction that should postpone auto-timeout.</summary>
        public void NotifyActivity() => _idleTimerSec = 0f;

        /// <summary>Call when a mode has been confirmed from the ModeSelect screen (investment/staff key or panel hit).</summary>
        public void RequestModeSelected(string modeKey)
        {
            NotifyActivity();

            if (CurrentState != GameState.ModeSelect)
            {
                return;
            }

            ModeSelectionConfirmed?.Invoke(modeKey);
            TransitionTo(GameState.Playing);
        }

        /// <summary>Call by ModeManager (or equivalent) once the active mode reports IsComplete.</summary>
        public void NotifyModeComplete()
        {
            if (CurrentState == GameState.Playing)
            {
                TransitionTo(GameState.Result);
            }
        }

        /// <summary>Returns from the Result screen to mode selection ("play again"/"other mode" without going through Attract).</summary>
        public void RequestReturnToModeSelect()
        {
            NotifyActivity();

            if (CurrentState == GameState.Result)
            {
                TransitionTo(GameState.ModeSelect);
            }
        }

        /// <summary>Enters the staff calibration wizard (Ctrl+Shift+S hotkey, docs/10_canonical_decisions.md 10.4) from any state.</summary>
        public void RequestCalibration()
        {
            if (CurrentState == GameState.Calibrating)
            {
                return;
            }

            _stateBeforeSensorError = CurrentState;
            TransitionTo(GameState.Calibrating);
        }

        /// <summary>Call once the calibration wizard finishes (success or cancel); always returns to Attract.</summary>
        public void CompleteCalibration() => TransitionTo(GameState.Attract);

        private void TransitionTo(GameState next)
        {
            if (next == CurrentState)
            {
                return;
            }

            var previous = CurrentState;
            CurrentState = next;
            _idleTimerSec = 0f;
            StateChanged?.Invoke(previous, next);
        }
    }
}
