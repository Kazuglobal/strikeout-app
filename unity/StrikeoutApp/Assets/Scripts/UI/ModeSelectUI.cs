using System;
using UnityEngine;
using Strikeout.Core;
using Strikeout.Modes;

namespace Strikeout.UI
{
    /// <summary>
    /// Mode-select screen (docs/05_game_design.md 5.4.3): visible only while
    /// <see cref="GameStateMachine.CurrentState"/> == <see cref="GameState.ModeSelect"/>. Offers the
    /// two selection paths documented there: (a) a visitor throws a ball at a projected mode-card
    /// panel -- the hit-to-panel mapping belongs to a future ROI/VFX layer that ultimately calls
    /// <see cref="SelectMode"/> (or <see cref="SelectDifficulty"/> for mode 2) -- and (b) staff
    /// number keys 1-5, wired directly here (docs 5.4.3: "スタッフ操作: PCキーボード（数字キー1〜5=モード）").
    ///
    /// This controller never talks to <see cref="ModeManager"/> directly to enter a mode: it only
    /// calls <see cref="GameStateMachine.RequestModeSelected"/>, mirroring the real UI's role of
    /// *confirming a choice* while GameStateMachine/ModeManager (wired together by Bootstrap via
    /// <c>ModeSelectionConfirmed -&gt; ModeManager.EnterMode</c>) own the actual transition.
    /// Difficulty mode is the one exception that needs a constructor parameter fixed for the whole
    /// session (docs 5.5.2: "難易度途中変更不可"), so choosing a tier raises
    /// <see cref="DifficultySelected"/> for Bootstrap (the only place holding the shared TargetGrid/
    /// ScoreManager/ModesConfigDto needed to build a fresh DifficultyMode) to re-register the
    /// "difficulty" mode before this class confirms the selection.
    /// </summary>
    public sealed class ModeSelectUI : MonoBehaviour
    {
        /// <summary>Registration keys in staff-keyboard order 1-5 (docs 5.4.3); must match
        /// Strikeout.Modes.*.Key/ModeKey.</summary>
        public static readonly string[] ModeKeys = { "basic", "difficulty", "designated", "timeAttack", "reveal" };

        [SerializeField] private GameStateMachine _stateMachine;
        [SerializeField] private GameObject _panelRoot;

        [SerializeField]
        [Tooltip("Optional: 5 highlightable mode-card roots, index-aligned with ModeKeys, for a future selection-feedback layer.")]
        private GameObject[] _modeCardRoots = Array.Empty<GameObject>();

        [SerializeField]
        [Tooltip("Difficulty tier used when staff selects mode 2 via the number-key shortcut.")]
        private Difficulty _staffDifficultyDefault = Difficulty.Normal;

        /// <summary>Raised when a difficulty tier is chosen, just before mode 2 is confirmed, so a
        /// listener (Bootstrap) can rebuild <see cref="DifficultyMode"/> for that tier.</summary>
        public event Action<Difficulty> DifficultySelected;

        private void Awake()
        {
            if (_stateMachine == null)
            {
                _stateMachine = FindObjectOfType<GameStateMachine>();
            }
        }

        private void OnEnable()
        {
            if (_stateMachine == null)
            {
                return;
            }

            _stateMachine.StateChanged += HandleStateChanged;
            SetVisible(_stateMachine.CurrentState == GameState.ModeSelect);
        }

        private void OnDisable()
        {
            if (_stateMachine != null)
            {
                _stateMachine.StateChanged -= HandleStateChanged;
            }
        }

        private void Update()
        {
            if (_stateMachine == null || _stateMachine.CurrentState != GameState.ModeSelect)
            {
                return;
            }

            if (Input.GetKeyDown(KeyCode.Alpha1))
            {
                SelectMode(ModeKeys[0]);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha2))
            {
                SelectDifficulty(_staffDifficultyDefault);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha3))
            {
                SelectMode(ModeKeys[2]);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha4))
            {
                SelectMode(ModeKeys[3]);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha5))
            {
                SelectMode(ModeKeys[4]);
            }
        }

        /// <summary>Confirms a mode selection by key (docs/05_game_design.md 5.4.3 panel-hit or
        /// staff key). Safe to wire to a future UGUI Button.onClick or panel-hit mapper.</summary>
        public void SelectMode(string modeKey) => _stateMachine?.RequestModeSelected(modeKey);

        /// <summary>Confirms mode 2 (difficulty) for a specific tier (docs/05_game_design.md 5.5.2).</summary>
        public void SelectDifficulty(Difficulty difficulty)
        {
            DifficultySelected?.Invoke(difficulty);
            SelectMode(DifficultyMode.ModeKey);
        }

        private void HandleStateChanged(GameState previous, GameState next) =>
            SetVisible(next == GameState.ModeSelect);

        private void SetVisible(bool visible)
        {
            if (_panelRoot != null && _panelRoot.activeSelf != visible)
            {
                _panelRoot.SetActive(visible);
            }
        }
    }
}
