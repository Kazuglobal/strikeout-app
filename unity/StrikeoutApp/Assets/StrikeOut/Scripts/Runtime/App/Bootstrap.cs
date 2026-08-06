using System;
using System.IO;
using StrikeOut.Config;
using StrikeOut.Core;
using StrikeOut.Domain;
using StrikeOut.Modes;
using StrikeOut.Net;
using StrikeOut.View;
using UnityEngine;

namespace StrikeOut.App
{
    /// <summary>
    /// アプリの唯一のエントリポイント (構成ルート)。
    /// Awake で設定ロード→サービス構築→ビュー生成→配線、Update で
    /// 「受信 Pump → フィルタ → Judge → HitJudged 発行 → 現行モード」 と状態機械の Tick を回す。
    /// 判定経路はこの 1 箇所のみ (docs/05 §5.2.4)。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Bootstrap : MonoBehaviour
    {
        /// <summary>E2E 用テストフック (D-4)。値がモード名なら自動でそのモードを開始する。</summary>
        public const string AutoplayEnvVar = "STRIKEOUT_AUTOPLAY";

        private EventBus _bus;
        private ConfigService _config;
        private FileLogger _logger;
        private LatencyLogger _latency;
        private IMonotonicClock _clock;
        private OscHitSource _hitSource;
        private OscCommandSender _commands;
        private HitEventFilter _filter;
        private ScreenStateMachine _screen;
        private ViewRoot _view;
        private IRng _rng;

        private IGameMode _mode;
        private long _lastTickMs;
        private GameModeId _autoplayMode;
        private bool _autoplayEnabled;
        private bool _autoplayStarted;
        private int _cellCooldownMs = Judge.DefaultCellCooldownMs;

        private void Awake()
        {
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 1;

            _bus = new EventBus();
            var args = Environment.GetCommandLineArgs();
            string logDir = ParseValueArg(args, "--log")
                            ?? Path.Combine(Application.persistentDataPath, "logs");
            _logger = new FileLogger(Path.Combine(logDir, "strikeout.log"));
            _latency = new LatencyLogger(msg => _logger.Info(msg));

            try
            {
                LoadConfig(args);
                BuildServices();
                BuildView();
                Wire();
            }
            catch (Exception ex)
            {
                // 起動失敗はログに残したうえでアプリを継続不能として明示する (無言で壊れない)。
                _logger.Error("起動に失敗", ex);
                Debug.LogError($"[StrikeOut] 起動に失敗: {ex}");
                enabled = false;
                return;
            }

            _clock = _clock ?? new MonotonicClock();
            _lastTickMs = _clock.NowMs;
            _screen.NotifyBooted();
            _screen.NotifyCalibrationChecked(_config.Calibration != null);
            _logger.Info("起動完了");
        }

        private void LoadConfig(string[] args)
        {
            var dirs = ConfigService.ResolveSearchDirs(
                args,
                ConfigService.DefaultProgramDataDir,
                Path.Combine(Application.streamingAssetsPath, ConfigService.StreamingAssetsSubDir));
            _config = ConfigService.Load(dirs, warn => _logger.Warn($"config: {warn}"));
            _logger.Info($"設定読込: {string.Join(" | ", dirs)}");

            _cellCooldownMs = _config.Settings.Input.CellCooldownMs;
            ParseAutoplay(Environment.GetEnvironmentVariable(AutoplayEnvVar));
        }

        private void BuildServices()
        {
            _clock = new MonotonicClock();
            _rng = new SystemRng(unchecked((int)_clock.NowMs));

            _hitSource = new OscHitSource(
                _clock,
                _config.Network.Unity.ListenPort,
                _config.Network.Heartbeat.LostMs);
            _commands = new OscCommandSender(_config.Network.SensorService.ListenPort);

            _filter = new HitEventFilter(
                _config.Settings.Input.ConfidenceThreshold,
                _config.Settings.Input.MaxSimultaneousHits);

            _screen = new ScreenStateMachine(
                _bus,
                _config.Settings.Attract.ModeSelectIdleSec,
                _config.Settings.Attract.ResultIdleSec,
                _config.Settings.Attract.PlayRetireSec);
        }

        private void BuildView()
        {
            _view = ViewFactory.Create(_bus, _config.Messages, Camera.main);
        }

        private void Wire()
        {
            _hitSource.OnHit += OnHitReceived;
            _screen.OnPlayFinishedRequested += () => _logger.Info("リタイア (無入力)");
            _bus.Subscribe<ScreenChanged>(OnScreenChanged);
            _hitSource.Start();
            _logger.Info($"OSC 受信 :{_config.Network.Unity.ListenPort} / 送信 :{_config.Network.SensorService.ListenPort}");
        }

        private void Update()
        {
            long nowMs = _clock.NowMs;
            float dtSec = Mathf.Max(0f, (nowMs - _lastTickMs) / 1000f);
            _lastTickMs = nowMs;

            _hitSource.Pump();                       // 受信キューを排出し OnHitReceived を発火する
            _screen.NotifySensorState(_hitSource.SensorState);
            _screen.Tick(nowMs, dtSec);

            if (_mode != null && _screen.State == ScreenState.Play)
            {
                _mode.Tick(nowMs, dtSec);
                if (_mode.IsFinished) FinishPlay();
            }

            _latency.Tick(dtSec);
            StaffInput.Poll(this, _screen, _logger);
            TickAutoplay();
        }

        /// <summary>受信した命中イベントの唯一の処理経路 (フィルタ → 判定 → 発行 → モード)。</summary>
        private void OnHitReceived(HitEventIn e)
        {
            long nowMs = _clock.NowMs;
            _latency.Record(nowMs - e.TCaptureMs);

            if (_filter.Offer(e, nowMs) != HitFilterVerdict.Accepted) return;

            // アトラクト中は命中 1 発でウェイクする (スコアは加算しない)。
            _screen.NotifyInput();

            if (_mode == null || _screen.State != ScreenState.Play) return;

            var result = Judge.Resolve(e, _mode.Grid, nowMs, _cellCooldownMs);
            var judged = new HitJudged(e, result);
            _bus.Publish(judged);
            _mode.OnJudged(judged, nowMs);

            // E2E がこの行をアサートする。書式を変更しないこと。
            _logger.Info($"HIT judged seq={e.Seq} cell={e.Cell} kind={result.Kind} latency_ms={nowMs - e.TCaptureMs}");

            if (_mode.IsFinished) FinishPlay();
        }

        // ---- モード制御 ----

        /// <summary>モードを選択して開始する (ModeSelect → Ready → Countdown → Play)。</summary>
        public void StartMode(GameModeId modeId, Difficulty difficulty = Difficulty.Normal)
        {
            if (_screen.State == ScreenState.Attract) _screen.NotifyInput();
            if (_screen.State != ScreenState.ModeSelect)
            {
                _logger.Warn($"モード選択できない状態: {_screen.State}");
                return;
            }

            var (session, grid, mode, layoutId, sizePct) = CreateMode(modeId, difficulty);
            _mode = mode;
            _mode.Start(session, grid, _clock.NowMs);

            // センサーサービスへレイアウトを通知する (セル帰属はサービス側が確定するため必須)。
            _commands.SetMode(layoutId, sizePct);
            _logger.Info($"モード開始 {modeId} difficulty={difficulty} layout={layoutId} size={sizePct:F2}");

            _screen.NotifyModeSelected();
            _screen.NotifyStart();
        }

        private (GameSession, TargetGrid, IGameMode, string, float) CreateMode(
            GameModeId modeId, Difficulty difficulty)
        {
            switch (modeId)
            {
                case GameModeId.Basic:
                    return (GameSession.CreateBasic(_config.Settings.Modes.Basic.BallCount),
                            TargetGrid.CreateGrid3x3(Difficulty.Normal),
                            new BasicMode(_bus), BasicMode.LayoutId, 1.0f);

                case GameModeId.Difficulty:
                    return (GameSession.CreateDifficulty(difficulty),
                            TargetGrid.CreateGrid3x3(difficulty, _rng),
                            new DifficultyMode(_bus, _rng),
                            DifficultyMode.LayoutId, TargetSizePctFor(difficulty));

                case GameModeId.Designated:
                    return (GameSession.CreateDesignated(),
                            TargetGrid.CreateGrid3x3(Difficulty.Normal),
                            new DesignatedMode(_bus, _rng,
                                _config.Settings.Modes.Designated.PromptCount,
                                _config.Settings.Modes.Designated.PromptTimeoutSec,
                                _config.Settings.Modes.Designated.MissAdvances),
                            DesignatedMode.LayoutId, 1.0f);

                case GameModeId.TimeAttack:
                    return (GameSession.CreateTimeAttack(_config.Settings.Modes.TimeAttack.TimeLimit),
                            TargetGrid.CreateGrid3x3(Difficulty.Normal),
                            new TimeAttackMode(_bus, _rng,
                                _config.Settings.Modes.TimeAttack.RespawnDelay,
                                _config.Settings.Modes.TimeAttack.BonusTargetRate,
                                _config.Settings.Modes.TimeAttack.TimeBonusRate),
                            TimeAttackMode.LayoutId, 1.0f);

                case GameModeId.Reveal:
                    var reveal = _config.Settings.Modes.Reveal;
                    bool endless = !string.Equals(reveal.Mode, "timed", StringComparison.OrdinalIgnoreCase);
                    return (GameSession.CreateReveal(!endless, reveal.TimeLimit),
                            TargetGrid.CreateGrid5x5(),
                            new RevealMode(_bus, _rng, endless, reveal.Sets),
                            RevealMode.LayoutId, 1.0f);

                default:
                    throw new ArgumentOutOfRangeException(nameof(modeId), modeId, "未知のモード");
            }
        }

        /// <summary>難易度別の的サイズ率 (docs/10 §10.4: Hard=0.70 正準)。</summary>
        private static float TargetSizePctFor(Difficulty difficulty)
        {
            switch (difficulty)
            {
                case Difficulty.Easy: return 1.30f;
                case Difficulty.Normal: return 1.00f;
                case Difficulty.Hard: return 0.70f;
                default: return 1.00f;
            }
        }

        private void FinishPlay()
        {
            if (_mode == null) return;
            var snapshot = _mode.Session.ToSnapshot();
            string rank = RankFor(snapshot.Score);
            _logger.Info($"リザルト mode={_mode.Id} reason={_mode.EndReason} score={snapshot.Score} " +
                         $"hits={snapshot.Hits}/{snapshot.BallsThrown} rank={rank}");
            _bus.Publish(new ResultReady(snapshot, rank));
            _screen.NotifyPlayFinished();
        }

        private string RankFor(int score)
        {
            var t = _config.Settings.Result.RankThresholds;
            if (score >= t.S) return "S";
            if (score >= t.A) return "A";
            if (score >= t.B) return "B";
            return "C";
        }

        private void OnScreenChanged(ScreenChanged e)
        {
            _logger.Info($"画面遷移 {e.Prev} → {e.Next}");
            if (e.Next == ScreenState.Attract)
            {
                _mode = null;
                _autoplayStarted = false;
            }
        }

        // ---- E2E 自動再生 (D-4) ----

        private void ParseAutoplay(string value)
        {
            _autoplayEnabled = false;
            if (string.IsNullOrWhiteSpace(value)) return;

            switch (value.Trim().ToLowerInvariant())
            {
                case "basic": _autoplayMode = GameModeId.Basic; break;
                case "difficulty": _autoplayMode = GameModeId.Difficulty; break;
                case "designated": _autoplayMode = GameModeId.Designated; break;
                case "timeattack": _autoplayMode = GameModeId.TimeAttack; break;
                case "reveal": _autoplayMode = GameModeId.Reveal; break;
                default:
                    _logger.Warn($"{AutoplayEnvVar} の値が不正: {value}");
                    return;
            }
            _autoplayEnabled = true;
            _logger.Info($"{AutoplayEnvVar}={value} (E2E 自動開始)");
        }

        private void TickAutoplay()
        {
            if (!_autoplayEnabled || _autoplayStarted) return;
            if (_screen.State != ScreenState.Attract && _screen.State != ScreenState.ModeSelect) return;

            _autoplayStarted = true;
            StartMode(_autoplayMode);
        }

        // ---- 後始末 ----

        private void OnDestroy()
        {
            _hitSource?.Dispose();
            _commands?.Dispose();
            _logger?.Dispose();
        }

        internal static string ParseValueArg(string[] args, string name)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }
    }
}
