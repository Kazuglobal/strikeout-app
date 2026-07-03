using System;
using UnityEngine;
using Strikeout.Core;
using Strikeout.Modes;

namespace Strikeout.UI
{
    /// <summary>
    /// Always-on gameplay HUD binding (docs/05_game_design.md 5.2.1 HUD bands, 5.4.5 score HUD,
    /// 5.4.1 SensorError "PAUSEオーバーレイ"). A thin polling view-model: exposes read-only snapshot
    /// properties a future Text/TMP layer binds to, plus root GameObjects toggled purely off
    /// GameStateMachine state. Owns no rendering itself.
    /// </summary>
    public sealed class HUDController : MonoBehaviour
    {
        [SerializeField] private GameStateMachine _stateMachine;
        [SerializeField] private ModeManager _modeManager;
        [SerializeField] private GameObject _hudRoot;

        [SerializeField]
        [Tooltip("Shown while a sensor disconnect is detected (docs/05_game_design.md 5.4.1: PAUSE overlay), independent of _hudRoot.")]
        private GameObject _sensorErrorOverlayRoot;

        private ScoreManager _scoreManager;

        public int Score { get; private set; }
        public int Hits { get; private set; }
        public int BallsThrown { get; private set; }
        public float HitRate { get; private set; }
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        public string ActiveModeKey { get; private set; } = string.Empty;

        /// <summary>Mode-specific secondary readout (docs/05_game_design.md 5.4.5: "サブ指標（残球/残
        /// 時間/命中数/コンボ）"), e.g. "残球 6 / 命中 3".</summary>
        public string SubMetricText { get; private set; } = string.Empty;

        /// <summary>Raised whenever any of the snapshot properties above change value.</summary>
        public event Action HudValuesChanged;

        private void Awake()
        {
            if (_stateMachine == null)
            {
                _stateMachine = FindObjectOfType<GameStateMachine>();
            }

            if (_modeManager == null)
            {
                _modeManager = FindObjectOfType<ModeManager>();
            }
        }

        /// <summary>Injects the shared ScoreManager instance (Bootstrap owns construction).</summary>
        public void Configure(ScoreManager scoreManager) => _scoreManager = scoreManager;

        private void OnEnable()
        {
            if (_stateMachine != null)
            {
                _stateMachine.StateChanged += HandleStateChanged;
                HandleStateChanged(_stateMachine.CurrentState, _stateMachine.CurrentState);
            }
        }

        private void OnDisable()
        {
            if (_stateMachine != null)
            {
                _stateMachine.StateChanged -= HandleStateChanged;
            }
        }

        private void HandleStateChanged(GameState previous, GameState next)
        {
            SetActive(_hudRoot, next == GameState.Playing || next == GameState.Result);
            SetActive(_sensorErrorOverlayRoot, next == GameState.SensorError);
        }

        private void Update()
        {
            if (_scoreManager == null)
            {
                return;
            }

            var activeMode = _modeManager != null ? _modeManager.ActiveMode : null;
            var newModeKey = activeMode?.Key ?? string.Empty;
            var newSubMetric = BuildSubMetricText(activeMode);

            var changed =
                Score != _scoreManager.Score ||
                Hits != _scoreManager.Hits ||
                BallsThrown != _scoreManager.BallsThrown ||
                Combo != _scoreManager.Combo ||
                MaxCombo != _scoreManager.MaxCombo ||
                ActiveModeKey != newModeKey ||
                SubMetricText != newSubMetric;

            Score = _scoreManager.Score;
            Hits = _scoreManager.Hits;
            BallsThrown = _scoreManager.BallsThrown;
            HitRate = _scoreManager.HitRate;
            Combo = _scoreManager.Combo;
            MaxCombo = _scoreManager.MaxCombo;
            ActiveModeKey = newModeKey;
            SubMetricText = newSubMetric;

            if (changed)
            {
                HudValuesChanged?.Invoke();
            }
        }

        /// <summary>
        /// Builds the mode-specific sub-metric string for the HUD's secondary readout. Each of the
        /// five concrete modes surfaces a different natural sub-metric (docs/05_game_design.md
        /// 5.4.5); this is presentation-only text preparation, not game logic.
        /// </summary>
        private static string BuildSubMetricText(IGameMode activeMode)
        {
            switch (activeMode)
            {
                case BasicMode basic:
                    return $"残球 {basic.RemainingBalls} / 命中 {basic.TargetsHit}";

                case DifficultyMode difficulty:
                    return $"残球 {difficulty.BallsRemaining} ({difficulty.CurrentDifficulty})";

                case TargetCallMode designated:
                    return $"お題 {designated.PromptIndex}/{designated.PromptCount} 精度{designated.Accuracy:F0}%";

                case TimeAttackMode timeAttack:
                    return $"残り {timeAttack.RemainingSeconds:F1}s";

                case RevealMode reveal:
                    return $"リビール {reveal.RevealedCount}/{reveal.TotalCellCount}";

                default:
                    return string.Empty;
            }
        }

        private static void SetActive(GameObject go, bool active)
        {
            if (go != null && go.activeSelf != active)
            {
                go.SetActive(active);
            }
        }
    }
}
