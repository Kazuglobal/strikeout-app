// NOTE: this file starts Strikeout.Networking.OscUdpReceiver, which is the Unity-side endpoint of
// the canonical `/hit` and `/heartbeat` OSC contract (docs/10_canonical_decisions.md 10.1: address
// `/hit` with 9 args seq/t_capture_ms/u/v/x_wall_mm/y_wall_mm/cell/cluster_size/confidence; address
// `/heartbeat` at 1Hz with seq/t_ms/sensor_state). Bootstrap itself does not decode OSC -- it only
// wires the receiver to the configured port (network.json, 127.0.0.1:9100) -- but any change to
// that wire schema must stay consistent with this file's expectations of HitEventDto/
// HeartbeatEventDto downstream (Strikeout.Core.GameStateMachine, Strikeout.Audio.AudioManager).
//
// DEPENDENCY ASSUMPTION (Strikeout.Networking / Strikeout.Config Unity assemblies are authored by
// other parallel agents and did not exist yet when this file was written -- same situation already
// documented by Core/GameStateMachine.cs, Core/TargetGrid.cs, Modes/*.cs and
// Calibration/CalibrationWizardController.cs, whose assumptions this file reuses verbatim):
//
//   Strikeout.Config.ModesConfigDto        - mirrors Strikeout.Shared.Config.ModesConfig
//                                             (BallCount, HardTargetScale, ModeSelectIdleSec,
//                                             ResultIdleSec, PlayRetireSec, HeartbeatLostMs,
//                                             MaintenanceHotkey, RevealBackgroundKeys: string[]),
//                                             already assumed by Core/GameStateMachine.cs and
//                                             every Modes/*.cs file.
//   Strikeout.Config.CalibrationConfigDto  - mirrors Strikeout.Shared.Config.CalibrationConfig
//                                             (Homography: double[][], CalibrationPoints,
//                                             ActiveDisplayRect: DisplayRectDto, Grid3x3/Grid5x5:
//                                             GridLayoutDto), already assumed by Core/TargetGrid.cs
//                                             and Calibration/CalibrationWizardController.cs.
//   Strikeout.Config.NetworkEndpointDto    - mirrors Strikeout.Shared.Config.NetworkEndpoint
//                                             (Host: string, Port: int). New assumption (no prior
//                                             Unity file needed network config yet).
//   Strikeout.Config.NetworkConfigDto      - mirrors Strikeout.Shared.Config.NetworkConfig
//                                             (SensorToUnity/UnityToSensor/Lidar: NetworkEndpointDto).
//                                             New assumption, same shape/field names as the
//                                             SensorService-side network.json consumer.
//   Strikeout.Config.ConfigLoaderDto       - static loader mirroring
//                                             Strikeout.Shared.Config.ConfigLoader's shape:
//                                             LoadModesConfig(path), LoadCalibrationConfig(path),
//                                             LoadNetworkConfig(path), each returning the type's
//                                             own defaults for a missing file and throwing for a
//                                             malformed one (matching the Shared-side contract).
//   Strikeout.Networking.OscUdpReceiver    - a MonoBehaviour; StartListening(int port) begins
//                                             listening for `/hit`/`/heartbeat` on the given UDP
//                                             port and republishes decoded payloads via
//                                             Strikeout.Networking.HitEventBus (already assumed by
//                                             Core/GameStateMachine.cs: static events
//                                             Action<HitEventDto> OnHit / Action<HeartbeatEventDto>
//                                             OnHeartbeat).
//   Strikeout.Networking.OscCommandSender  - a MonoBehaviour (confirmed by the existing
//                                             [SerializeField] private OscCommandSender field in
//                                             Calibration/CalibrationWizardController.cs);
//                                             Configure(host, port) points it at the B->A control
//                                             channel (127.0.0.1:9101) before any Send(address, args)
//                                             call.
//
// If any concrete shape differs once these files land, only the config-loading/wiring calls below
// need to change.
using System;
using UnityEngine;
using Strikeout.Audio;
using Strikeout.Config;
using Strikeout.Core;
using Strikeout.Modes;
using Strikeout.Networking;
using Strikeout.UI;

namespace Strikeout
{
    /// <summary>
    /// Sole application entry point (task contract). Attach to exactly one empty GameObject in the
    /// boot scene; see README_UNITY_SETUP.md for the rest of the scene wiring this expects.
    ///
    /// Responsibilities, in order:
    /// 1. Load the StreamingAssets config JSON (network.json / modes.json / calibration.json)
    ///    via <see cref="ConfigLoaderDto"/>, falling back to each type's built-in defaults on any
    ///    load failure so a missing/broken dev config never prevents boot.
    /// 2. Build/find <see cref="GameStateMachine"/> and <see cref="ModeManager"/>, configure and
    ///    wire them together (ModeSelectionConfirmed -&gt; ModeManager.EnterMode -- the one edge
    ///    ModeManager.Bind does not itself cover).
    /// 3. Build the shared <see cref="ScoreManager"/> and 3x3 <see cref="TargetGrid"/>, then
    ///    register the five canonical game modes (docs/05_game_design.md 5.5) with ModeManager.
    /// 4. Start <see cref="OscUdpReceiver"/> on the configured A-&gt;B port and configure
    ///    <see cref="OscCommandSender"/> for the B-&gt;A control channel.
    /// 5. Initialize <see cref="AudioManager"/>.
    /// 6. Opportunistically wire any scene-placed UI controllers (HUDController/ResultUI/
    ///    CalibrationWizardUI/ModeSelectUI) that need the plain-C# state built above (ScoreManager,
    ///    CalibrationConfigDto) and cannot discover it via FindObjectOfType alone. This step is
    ///    best-effort: a scene without a given UI controller (e.g. a headless test scene) still
    ///    boots cleanly.
    ///
    /// <see cref="DefaultExecutionOrderAttribute"/> forces this component's Awake to run before any
    /// other script's Awake/OnEnable in the scene (Unity calls Awake for every active object before
    /// OnEnable for any of them), which is what lets independently-authored UI controllers safely
    /// call FindObjectOfType&lt;GameStateMachine&gt;()/&lt;ModeManager&gt;() from their own Awake
    /// without an explicit reference to this class.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public sealed class Bootstrap : MonoBehaviour
    {
        private const string ConfigFolderName = "config";
        private const string NetworkConfigFileName = "network.json";
        private const string ModesConfigFileName = "modes.json";
        private const string CalibrationConfigFileName = "calibration.json";

        [Header("Optional scene references (auto-found/created if left empty)")]
        [SerializeField] private GameStateMachine _stateMachine;
        [SerializeField] private ModeManager _modeManager;
        [SerializeField] private OscUdpReceiver _oscReceiver;
        [SerializeField] private OscCommandSender _oscCommandSender;
        [SerializeField] private AudioManager _audioManager;

        private ModeSelectUI _wiredModeSelectUi;

        public GameStateMachine StateMachine => _stateMachine;
        public ModeManager Modes => _modeManager;
        public ScoreManager Score { get; private set; }
        public TargetGrid Grid3x3 { get; private set; }
        public NetworkConfigDto NetworkConfig { get; private set; }
        public ModesConfigDto ModesConfig { get; private set; }
        public CalibrationConfigDto CalibrationConfig { get; private set; }

        private void Awake()
        {
            LoadConfig();

            _stateMachine = ResolveComponent(_stateMachine);
            _stateMachine.Configure(ModesConfig);

            _modeManager = ResolveComponent(_modeManager);
            _modeManager.Bind(_stateMachine);
            _stateMachine.ModeSelectionConfirmed += _modeManager.EnterMode;

            Score = new ScoreManager();
            Grid3x3 = TargetGrid.Create3x3(CalibrationConfig);
            RegisterCanonicalModes();

            _oscReceiver = ResolveComponent(_oscReceiver);
            _oscReceiver.StartListening(NetworkConfig.SensorToUnity.Port);

            _oscCommandSender = ResolveComponent(_oscCommandSender);
            _oscCommandSender.Configure(NetworkConfig.UnityToSensor.Host, NetworkConfig.UnityToSensor.Port);

            _audioManager = ResolveComponent(_audioManager);
            _audioManager.Configure(_stateMachine);

            WireSceneUiControllers();
        }

        private void OnDestroy()
        {
            if (_stateMachine != null && _modeManager != null)
            {
                _stateMachine.ModeSelectionConfirmed -= _modeManager.EnterMode;
            }

            if (_wiredModeSelectUi != null)
            {
                _wiredModeSelectUi.DifficultySelected -= ReconfigureDifficulty;
            }
        }

        private void LoadConfig()
        {
            var configDir = System.IO.Path.Combine(Application.streamingAssetsPath, ConfigFolderName);

            NetworkConfig = LoadOrDefault(
                () => ConfigLoaderDto.LoadNetworkConfig(System.IO.Path.Combine(configDir, NetworkConfigFileName)),
                "network");

            ModesConfig = LoadOrDefault(
                () => ConfigLoaderDto.LoadModesConfig(System.IO.Path.Combine(configDir, ModesConfigFileName)),
                "modes");

            CalibrationConfig = LoadOrDefault(
                () => ConfigLoaderDto.LoadCalibrationConfig(System.IO.Path.Combine(configDir, CalibrationConfigFileName)),
                "calibration");
        }

        private void RegisterCanonicalModes()
        {
            _modeManager.RegisterMode(new BasicMode(Grid3x3, Score, ModesConfig));
            _modeManager.RegisterMode(new DifficultyMode(Difficulty.Normal, Grid3x3, Score, ModesConfig));
            _modeManager.RegisterMode(new TargetCallMode(Grid3x3, Score));
            _modeManager.RegisterMode(new TimeAttackMode(Grid3x3, Score));
            _modeManager.RegisterMode(new RevealMode(CalibrationConfig, ModesConfig, Score));
        }

        /// <summary>
        /// Rebuilds and re-registers the "difficulty" mode for a newly chosen tier
        /// (docs/05_game_design.md 5.5.2: the tier is fixed for the whole session, so a fresh
        /// instance is required per selection rather than mutating the existing one). Intended to
        /// be called from <see cref="ModeSelectUI.DifficultySelected"/>, which fires just before the
        /// mode-select screen confirms entry into "difficulty".
        /// </summary>
        public void ReconfigureDifficulty(Difficulty difficulty) =>
            _modeManager.RegisterMode(new DifficultyMode(difficulty, Grid3x3, Score, ModesConfig));

        private void WireSceneUiControllers()
        {
            var hud = FindObjectOfType<HUDController>();
            hud?.Configure(Score);

            var result = FindObjectOfType<ResultUI>();
            result?.Configure(Score);

            var calibrationUi = FindObjectOfType<CalibrationWizardUI>();
            calibrationUi?.Configure(CalibrationConfig);

            _wiredModeSelectUi = FindObjectOfType<ModeSelectUI>();
            if (_wiredModeSelectUi != null)
            {
                _wiredModeSelectUi.DifficultySelected += ReconfigureDifficulty;
            }
        }

        private static T ResolveComponent<T>(T existing) where T : Component
        {
            if (existing != null)
            {
                return existing;
            }

            var found = FindObjectOfType<T>();
            if (found != null)
            {
                return found;
            }

            var go = new GameObject(typeof(T).Name);
            return go.AddComponent<T>();
        }

        private static T LoadOrDefault<T>(Func<T> loader, string label) where T : new()
        {
            try
            {
                return loader();
            }
            catch (Exception ex)
            {
                Debug.LogError($"Bootstrap: failed to load {label} config, falling back to defaults. {ex.Message}");
                return new T();
            }
        }
    }
}
