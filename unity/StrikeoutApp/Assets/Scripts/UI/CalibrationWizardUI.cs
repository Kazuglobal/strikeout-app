using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Strikeout.Calibration;
using Strikeout.Config;
using Strikeout.Core;

namespace Strikeout.UI
{
    /// <summary>
    /// Staff-facing shell around <see cref="CalibrationWizardController"/>
    /// (docs/10_canonical_decisions.md 10.4: maintenance hotkey Ctrl+Shift+S + PIN;
    /// docs/05_game_design.md 5.4.3). Detects the hotkey from any screen, gates entry behind a PIN,
    /// then drives <see cref="GameStateMachine"/> into <see cref="GameState.Calibrating"/> and hands
    /// off to <see cref="CalibrationWizardController"/> for the actual marker-by-marker homography
    /// estimation. Toggles UI roots purely off state-machine/wizard events; it does not itself know
    /// how to render a marker -- that is left to a future overlay bound to
    /// <see cref="CalibrationWizardController.MarkerShown"/>.
    /// </summary>
    public sealed class CalibrationWizardUI : MonoBehaviour
    {
        [SerializeField] private GameStateMachine _stateMachine;
        [SerializeField] private CalibrationWizardController _wizardController;

        [Header("UI roots (assign in Editor)")]
        [SerializeField] private GameObject _pinEntryRoot;
        [SerializeField] private GameObject _wizardRoot;

        [Header("docs/10_canonical_decisions.md 10.4: Ctrl+Shift+S + PIN")]
        [SerializeField] private string _maintenancePin = "0000";

        [Header("Dev-default marker layout in wall mm; real deployment supplies site-survey values (C-4/Q-09)")]
        [SerializeField]
        private Vector2[] _knownWallMarkersMm =
        {
            new Vector2(500f, 500f),
            new Vector2(5500f, 500f),
            new Vector2(500f, 3000f),
            new Vector2(5500f, 3000f)
        };

        private readonly StringBuilder _pinBuffer = new();
        private CalibrationConfigDto _baseConfig = new CalibrationConfigDto();
        private bool _awaitingPin;

        /// <summary>True while a PIN is being entered after the hotkey but before the wizard starts.</summary>
        public bool IsAwaitingPin => _awaitingPin;

        /// <summary>Index of the marker currently awaited by the wizard, or -1 when idle.</summary>
        public int CurrentMarkerIndex => _wizardController != null ? _wizardController.CurrentStepIndex : -1;

        /// <summary>Raised once an entered PIN does not match <see cref="_maintenancePin"/>, so a
        /// future UI can flash an error.</summary>
        public event Action PinRejected;

        private void Awake()
        {
            if (_stateMachine == null)
            {
                _stateMachine = FindObjectOfType<GameStateMachine>();
            }

            if (_wizardController == null)
            {
                _wizardController = FindObjectOfType<CalibrationWizardController>();
            }
        }

        /// <summary>
        /// Supplies the config to round-trip through the wizard (Bootstrap owns config loading) and,
        /// optionally, the real site-surveyed marker layout in place of the dev default above.
        /// </summary>
        public void Configure(CalibrationConfigDto baseConfig, IReadOnlyList<Vector2> knownWallMarkersMm = null)
        {
            _baseConfig = baseConfig ?? new CalibrationConfigDto();

            if (knownWallMarkersMm == null || knownWallMarkersMm.Count == 0)
            {
                return;
            }

            _knownWallMarkersMm = new Vector2[knownWallMarkersMm.Count];
            for (var i = 0; i < knownWallMarkersMm.Count; i++)
            {
                _knownWallMarkersMm[i] = knownWallMarkersMm[i];
            }
        }

        private void OnEnable()
        {
            if (_stateMachine != null)
            {
                _stateMachine.StateChanged += HandleStateChanged;
            }

            if (_wizardController != null)
            {
                _wizardController.Completed += HandleWizardCompleted;
                _wizardController.Failed += HandleWizardFailed;
            }
        }

        private void OnDisable()
        {
            if (_stateMachine != null)
            {
                _stateMachine.StateChanged -= HandleStateChanged;
            }

            if (_wizardController != null)
            {
                _wizardController.Completed -= HandleWizardCompleted;
                _wizardController.Failed -= HandleWizardFailed;
            }
        }

        private void Update()
        {
            if (!_awaitingPin)
            {
                if (IsMaintenanceHotkeyPressed())
                {
                    BeginPinEntry();
                }

                return;
            }

            ReadPinInput();
        }

        private static bool IsMaintenanceHotkeyPressed()
        {
            var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            return ctrl && shift && Input.GetKeyDown(KeyCode.S);
        }

        private void BeginPinEntry()
        {
            _awaitingPin = true;
            _pinBuffer.Clear();
            SetActive(_pinEntryRoot, true);
        }

        private void ReadPinInput()
        {
            foreach (var c in Input.inputString)
            {
                if (c >= '0' && c <= '9')
                {
                    _pinBuffer.Append(c);
                }
                else if (c == '\b' && _pinBuffer.Length > 0)
                {
                    _pinBuffer.Remove(_pinBuffer.Length - 1, 1);
                }
                else if (c == '\n' || c == '\r')
                {
                    SubmitPin();
                    return;
                }
            }

            if (_pinBuffer.Length >= _maintenancePin.Length)
            {
                SubmitPin();
            }
        }

        private void SubmitPin()
        {
            var entered = _pinBuffer.ToString();
            _pinBuffer.Clear();
            _awaitingPin = false;
            SetActive(_pinEntryRoot, false);

            if (entered == _maintenancePin)
            {
                StartWizard();
            }
            else
            {
                PinRejected?.Invoke();
            }
        }

        private void StartWizard()
        {
            if (_stateMachine == null || _wizardController == null)
            {
                Debug.LogWarning("CalibrationWizardUI: missing GameStateMachine or CalibrationWizardController; cannot start calibration.");
                return;
            }

            _stateMachine.RequestCalibration();

            var markers = new List<(double wallXMm, double wallYMm)>(_knownWallMarkersMm.Length);
            foreach (var marker in _knownWallMarkersMm)
            {
                markers.Add((marker.x, marker.y));
            }

            _wizardController.BeginWizard(markers, _baseConfig);
        }

        /// <summary>Wire to a future "confirm marker" UI action (e.g. a pointer click at the observed pixel).</summary>
        public void ConfirmCurrentMarker(Vector2 observedPx) => _wizardController?.ConfirmCurrentMarker(observedPx);

        /// <summary>Wire to a future "cancel" UI action.</summary>
        public void Cancel()
        {
            _wizardController?.Cancel();
            _stateMachine?.CompleteCalibration();
        }

        private void HandleWizardCompleted(CalibrationConfigDto config) => _stateMachine?.CompleteCalibration();

        private void HandleWizardFailed(string error)
        {
            Debug.LogError($"CalibrationWizardUI: calibration failed - {error}");
            _stateMachine?.CompleteCalibration();
        }

        private void HandleStateChanged(GameState previous, GameState next) =>
            SetActive(_wizardRoot, next == GameState.Calibrating);

        private static void SetActive(GameObject go, bool active)
        {
            if (go != null && go.activeSelf != active)
            {
                go.SetActive(active);
            }
        }
    }
}
