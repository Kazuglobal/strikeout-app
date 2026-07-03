using System;
using System.Collections.Generic;
using UnityEngine;
using Strikeout.Networking;

namespace Strikeout.Core
{
    /// <summary>
    /// Owns the registered <see cref="IGameMode"/> instances, relays accepted hits from
    /// <see cref="Strikeout.Networking.HitEventBus"/>.OnHit to whichever mode is currently active,
    /// and drives <see cref="GameStateMachine"/> to Result once the active mode reports
    /// <see cref="IGameMode.IsComplete"/>.
    ///
    /// The five concrete modes (docs/05_game_design.md 5.5) are added in a later phase via
    /// <see cref="RegisterMode"/>; this type depends only on the <see cref="IGameMode"/> contract,
    /// never on a concrete mode implementation.
    ///
    /// DEPENDENCY ASSUMPTION: Strikeout.Networking.HitEventBus exposes
    /// <c>public static event Action&lt;HitEventDto&gt; OnHit</c> (per task contract). `hit.Cell`
    /// mirrors the canonical `/hit` OSC payload's `cell` field (docs/10_canonical_decisions.md 10.1).
    /// </summary>
    public sealed class ModeManager : MonoBehaviour
    {
        private readonly Dictionary<string, IGameMode> _modes = new();

        [SerializeField]
        [Tooltip("Optional: when assigned, ModeManager notifies this state machine as soon as the active mode completes.")]
        private GameStateMachine _stateMachine;

        public IGameMode ActiveMode { get; private set; }
        public IReadOnlyCollection<string> RegisteredModeKeys => _modes.Keys;

        /// <summary>Raised right after a mode is entered (docs/05_game_design.md 5.4.1 READY/COUNTDOWN/PLAY).</summary>
        public event Action<IGameMode> ModeEntered;

        /// <summary>Raised once when the active mode's IsComplete first becomes true.</summary>
        public event Action<IGameMode> ModeCompleted;

        /// <summary>Wires (or rewires) the state machine notified on mode completion.</summary>
        public void Bind(GameStateMachine stateMachine) => _stateMachine = stateMachine;

        /// <summary>
        /// Registers (or replaces) a mode implementation under its <see cref="IGameMode.Key"/>.
        /// Safe to call incrementally as each of the five modes lands in later phases.
        /// </summary>
        public void RegisterMode(IGameMode mode)
        {
            if (mode == null)
            {
                throw new ArgumentNullException(nameof(mode));
            }

            if (string.IsNullOrEmpty(mode.Key))
            {
                throw new ArgumentException("IGameMode.Key must be a non-empty, stable identifier.", nameof(mode));
            }

            _modes[mode.Key] = mode;
        }

        public bool TryGetMode(string key, out IGameMode mode) => _modes.TryGetValue(key, out mode);

        /// <summary>Exits any currently active mode (if different) and enters the mode registered under <paramref name="key"/>.</summary>
        public void EnterMode(string key)
        {
            if (!_modes.TryGetValue(key, out var mode))
            {
                throw new KeyNotFoundException($"Game mode '{key}' is not registered with ModeManager.");
            }

            if (ReferenceEquals(ActiveMode, mode))
            {
                return;
            }

            ActiveMode?.OnExit();
            ActiveMode = mode;
            ActiveMode.OnEnter();
            ModeEntered?.Invoke(ActiveMode);
        }

        /// <summary>Exits the active mode (retire/abort) without entering a new one.</summary>
        public void ExitActiveMode()
        {
            ActiveMode?.OnExit();
            ActiveMode = null;
        }

        private void OnEnable() => HitEventBus.OnHit += HandleHit;

        private void OnDisable() => HitEventBus.OnHit -= HandleHit;

        private void Update()
        {
            if (ActiveMode == null)
            {
                return;
            }

            ActiveMode.OnTick(Time.deltaTime);
            CheckCompletion();
        }

        private void HandleHit(HitEventDto hit)
        {
            if (ActiveMode == null)
            {
                return;
            }

            ActiveMode.OnHit(hit, hit.Cell);
            CheckCompletion();
        }

        private void CheckCompletion()
        {
            if (ActiveMode == null || !ActiveMode.IsComplete)
            {
                return;
            }

            var completed = ActiveMode;
            ModeCompleted?.Invoke(completed);
            _stateMachine?.NotifyModeComplete();
        }
    }
}
