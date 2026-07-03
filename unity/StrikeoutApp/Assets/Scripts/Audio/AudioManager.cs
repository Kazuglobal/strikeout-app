// NOTE: this file listens to Strikeout.Networking.HitEventBus.OnHit, whose payload originates from
// the canonical `/hit` OSC message (docs/10_canonical_decisions.md 10.1: address `/hit`, 9 args
// seq/t_capture_ms/u/v/x_wall_mm/y_wall_mm/cell/cluster_size/confidence, no playerId). This file
// does not decode OSC itself and must stay wire-schema-agnostic beyond the already-decoded
// HitEventDto fields it reads (TCaptureMs, Confidence).
//
// DEPENDENCY ASSUMPTION (mirrors Core/GameStateMachine.cs's existing assumption): Strikeout.
// Networking.HitEventBus exposes `public static event Action<HitEventDto> OnHit`, and HitEventDto
// mirrors Strikeout.Shared.HitEvent field-for-field (Seq, TCaptureMs, U, V, XWallMm, YWallMm, Cell,
// ClusterSize, Confidence: float in [0,1]).
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Strikeout.Core;
using Strikeout.Networking;

namespace Strikeout.Audio
{
    /// <summary>Simplified hit-feedback tiers a mode can ask for explicitly (docs/05_game_design.md
    /// 5.4.4 feedback table): Normal/Perfect are scoring hits, Dud is a re-hit of an already-cleared
    /// target (HIT_DEAD), MissSoft is an in-field miss (MISS_WALL). MISS_OUT/DEBOUNCED intentionally
    /// have no SE per that same table.</summary>
    public enum HitFeedbackKind
    {
        Normal,
        Perfect,
        Dud,
        MissSoft
    }

    /// <summary>Named sound-effect catalog (docs/05_game_design.md 5.4.8/5.8.2).</summary>
    public enum SfxKey
    {
        HitNormal,
        HitPerfect,
        HitDud,
        MissSoft,
        ComboUp,
        ComboBreak,
        CountTick,
        CountGo,
        Spawn,
        RevealPop,
        BonusAppear,
        ClearFanfare
    }

    [Serializable]
    public sealed class SfxClipEntry
    {
        public SfxKey Key;
        public AudioClip Clip;
    }

    [Serializable]
    public sealed class BgmClipEntry
    {
        public GameState State;
        public AudioClip Clip;
    }

    /// <summary>
    /// Thin BGM/SE playback wrapper (docs/05_game_design.md 5.4.8: BGM per screen, ~14 SE catalog,
    /// ducking on SE playback). Deliberately owns no mixing/animation business logic beyond the one
    /// rule that matters for perceived latency (docs/10_canonical_decisions.md 10.5): the projector
    /// (EB-L630SU) likely has no low-latency/game mode and may add significant input lag, so the
    /// documented mitigation is "(a) 効果音を映像に先行発火させ体感遅延を緩和" (fire the SE ahead of the
    /// delayed visual). To do that as early as physically possible on the Unity side, this class
    /// plays the hit SE directly off <see cref="HitEventBus.OnHit"/> -- before any mode/VFX/HUD
    /// logic has even resolved what the hit means -- rather than waiting for a scored-hit event from
    /// a specific IGameMode. Modes that know the precise outcome (Perfect/Dud/MissSoft) can still
    /// call <see cref="PlayHitFeedback"/> directly for an exact classification; the OnHit-driven path
    /// below is only a same-frame best-guess (using the raw HitEventDto.Confidence, the one hit
    /// quality signal available with zero downstream dependency) so the audible cue never has to
    /// wait on that richer game logic.
    /// </summary>
    public sealed class AudioManager : MonoBehaviour
    {
        private const float QuietPresetScale = 0.4f;

        [Header("Audio sources (auto-created on this GameObject if left empty)")]
        [SerializeField] private AudioSource _sePlayer;
        [SerializeField] private AudioSource _bgmPlayer;

        [Header("Clip catalogs (docs/05_game_design.md 5.4.8/5.8.2)")]
        [SerializeField] private SfxClipEntry[] _sfxClips = Array.Empty<SfxClipEntry>();
        [SerializeField] private BgmClipEntry[] _bgmClips = Array.Empty<BgmClipEntry>();

        [Header("docs/05_game_design.md 5.7 staff-tunable volumes (0-100)")]
        [SerializeField] [Range(0f, 100f)] private float _masterVolume = 80f;
        [SerializeField] [Range(0f, 100f)] private float _bgmVolume = 70f;
        [SerializeField] [Range(0f, 100f)] private float _seVolume = 85f;
        [SerializeField] private bool _quietPreset;

        [Header("docs/05_game_design.md 5.4.8 ducking: SE playback dips BGM briefly")]
        [SerializeField] private float _duckDb = -6f;
        [SerializeField] private float _duckReleaseSec = 0.35f;

        /// <summary>Confidence at/above which the zero-latency OnHit path treats a hit as the
        /// higher-tier "perfect" SE. This is a proxy, not the real centerAccuracy>=0.8 rule from
        /// docs/05_game_design.md 5.4.4 (centerAccuracy is a mode-level concept not available on the
        /// raw /hit payload); modes with the real value should call
        /// <see cref="PlayHitFeedback"/> instead for an exact classification.</summary>
        [SerializeField] [Range(0f, 1f)] private float _perfectConfidenceThreshold = 0.8f;

        private readonly Dictionary<SfxKey, AudioClip> _sfxByKey = new();
        private readonly Dictionary<GameState, AudioClip> _bgmByState = new();
        private GameStateMachine _stateMachine;
        private Coroutine _duckRoutine;

        private void Awake()
        {
            RebuildLookups();

            if (_sePlayer == null)
            {
                _sePlayer = gameObject.AddComponent<AudioSource>();
            }

            if (_bgmPlayer == null)
            {
                _bgmPlayer = gameObject.AddComponent<AudioSource>();
            }

            _bgmPlayer.loop = true;
            ApplyVolumes();
        }

        private void OnEnable() => HitEventBus.OnHit += HandleHit;

        private void OnDisable()
        {
            HitEventBus.OnHit -= HandleHit;
            UnbindStateMachine();
        }

        /// <summary>Wires this manager to the scene's state machine for per-screen BGM switching
        /// (docs/05_game_design.md 5.4.8). Call once from Bootstrap.</summary>
        public void Configure(GameStateMachine stateMachine)
        {
            UnbindStateMachine();
            _stateMachine = stateMachine;

            if (_stateMachine == null)
            {
                return;
            }

            _stateMachine.StateChanged += HandleStateChanged;
            PlayBgmForState(_stateMachine.CurrentState);
        }

        private void UnbindStateMachine()
        {
            if (_stateMachine != null)
            {
                _stateMachine.StateChanged -= HandleStateChanged;
            }
        }

        // ---- Zero-latency hit SE (docs/10_canonical_decisions.md 10.5) ----
        private void HandleHit(HitEventDto hit)
        {
            var key = hit.Confidence >= _perfectConfidenceThreshold ? SfxKey.HitPerfect : SfxKey.HitNormal;
            PlaySfx(key);
        }

        /// <summary>Mode-driven, precise hit-feedback classification (docs/05_game_design.md 5.4.4):
        /// call this once a mode resolves the real outcome (HIT/HIT_DEAD/MISS_WALL + centerAccuracy),
        /// in addition to (not instead of) the automatic OnHit-driven SE above.</summary>
        public void PlayHitFeedback(HitFeedbackKind kind)
        {
            var key = kind switch
            {
                HitFeedbackKind.Normal => SfxKey.HitNormal,
                HitFeedbackKind.Perfect => SfxKey.HitPerfect,
                HitFeedbackKind.Dud => SfxKey.HitDud,
                HitFeedbackKind.MissSoft => SfxKey.MissSoft,
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unhandled HitFeedbackKind.")
            };

            PlaySfx(key);
        }

        /// <summary>Plays a catalog SE by key (docs/05_game_design.md 5.4.8 combo_up/combo_break/
        /// count_tick/count_go/spawn/reveal_pop/bonus_appear/clear_fanfare all route through here).
        /// Silently no-ops if the clip slot has not been assigned yet (dev/no-Editor skeleton).</summary>
        public void PlaySfx(SfxKey key)
        {
            if (_sePlayer == null || !_sfxByKey.TryGetValue(key, out var clip) || clip == null)
            {
                return;
            }

            _sePlayer.PlayOneShot(clip, ComputeSeVolume());
            DuckBgm();
        }

        public void SetMasterVolume(float value0To100)
        {
            _masterVolume = Mathf.Clamp(value0To100, 0f, 100f);
            ApplyVolumes();
        }

        public void SetBgmVolume(float value0To100)
        {
            _bgmVolume = Mathf.Clamp(value0To100, 0f, 100f);
            ApplyVolumes();
        }

        public void SetSeVolume(float value0To100)
        {
            _seVolume = Mathf.Clamp(value0To100, 0f, 100f);
            ApplyVolumes();
        }

        public void SetQuietPreset(bool enabled)
        {
            _quietPreset = enabled;
            ApplyVolumes();
        }

        private void HandleStateChanged(GameState previous, GameState next) => PlayBgmForState(next);

        private void PlayBgmForState(GameState state)
        {
            if (_bgmPlayer == null)
            {
                return;
            }

            if (!_bgmByState.TryGetValue(state, out var clip) || clip == null)
            {
                _bgmPlayer.Stop();
                return;
            }

            if (_bgmPlayer.clip == clip && _bgmPlayer.isPlaying)
            {
                return;
            }

            _bgmPlayer.clip = clip;
            _bgmPlayer.volume = ComputeBgmVolume();
            _bgmPlayer.Play();
        }

        private void DuckBgm()
        {
            if (_bgmPlayer == null || !_bgmPlayer.isPlaying)
            {
                return;
            }

            if (_duckRoutine != null)
            {
                StopCoroutine(_duckRoutine);
            }

            _duckRoutine = StartCoroutine(DuckBgmCoroutine());
        }

        private IEnumerator DuckBgmCoroutine()
        {
            var baseVolume = ComputeBgmVolume();
            var duckFactor = Mathf.Pow(10f, _duckDb / 20f);
            _bgmPlayer.volume = baseVolume * duckFactor;

            var elapsed = 0f;
            while (elapsed < _duckReleaseSec)
            {
                elapsed += Time.unscaledDeltaTime;
                var t = _duckReleaseSec <= 0f ? 1f : Mathf.Clamp01(elapsed / _duckReleaseSec);
                _bgmPlayer.volume = Mathf.Lerp(baseVolume * duckFactor, baseVolume, t);
                yield return null;
            }

            _bgmPlayer.volume = baseVolume;
            _duckRoutine = null;
        }

        private void RebuildLookups()
        {
            _sfxByKey.Clear();
            foreach (var entry in _sfxClips)
            {
                if (entry?.Clip != null)
                {
                    _sfxByKey[entry.Key] = entry.Clip;
                }
            }

            _bgmByState.Clear();
            foreach (var entry in _bgmClips)
            {
                if (entry?.Clip != null)
                {
                    _bgmByState[entry.State] = entry.Clip;
                }
            }
        }

        private void ApplyVolumes()
        {
            if (_bgmPlayer != null)
            {
                _bgmPlayer.volume = ComputeBgmVolume();
            }
        }

        private float ComputeBgmVolume() =>
            Mathf.Clamp01((_masterVolume / 100f) * (_bgmVolume / 100f) * (_quietPreset ? QuietPresetScale : 1f));

        private float ComputeSeVolume() =>
            Mathf.Clamp01((_masterVolume / 100f) * (_seVolume / 100f) * (_quietPreset ? QuietPresetScale : 1f));
    }
}
