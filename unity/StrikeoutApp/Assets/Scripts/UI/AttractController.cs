using System;
using UnityEngine;
using Strikeout.Core;

namespace Strikeout.UI
{
    /// <summary>
    /// Attract-loop screen (docs/05_game_design.md 5.4.2): visible only while
    /// <see cref="GameStateMachine.CurrentState"/> == <see cref="GameState.Attract"/>, hidden
    /// otherwise. Also drives the "5-mode carousel" ((d) in 5.4.2: each of the five modes introduced
    /// for ~3s) as a data-only rotation a future UI layer (highlight/thumbnail swap) can bind to via
    /// <see cref="CarouselModeChanged"/>.
    ///
    /// Wake-up-on-hit is already handled by <see cref="GameStateMachine.HandleHit"/> (Attract -&gt;
    /// ModeSelect on any accepted hit, docs 5.4.2: "復帰トリガ: 任意のHitEvent... 命中1発でウェイク");
    /// this controller is a pure state-driven view and does not subscribe to hits itself.
    /// </summary>
    public sealed class AttractController : MonoBehaviour
    {
        /// <summary>Registration keys of the five canonical modes, in carousel display order
        /// (docs/05_game_design.md 5.4.2(d), 5.5). Must match Strikeout.Modes.*.Key/ModeKey.</summary>
        private static readonly string[] CarouselModeKeys =
        {
            "basic", "difficulty", "designated", "timeAttack", "reveal"
        };

        [SerializeField] private GameStateMachine _stateMachine;
        [SerializeField] private GameObject _attractRoot;

        [SerializeField]
        [Tooltip("Seconds each mode is showcased in the attract carousel (docs/05_game_design.md 5.4.2(d)).")]
        private float _carouselStepSeconds = 3f;

        private float _carouselTimer;
        private int _carouselIndex;

        /// <summary>Mode key currently showcased by the attract carousel.</summary>
        public string CurrentCarouselModeKey => CarouselModeKeys[_carouselIndex];

        /// <summary>Raised whenever the carousel advances to a new mode while Attract is active, and
        /// once immediately on entering Attract.</summary>
        public event Action<string> CarouselModeChanged;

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
            SetVisible(_stateMachine.CurrentState == GameState.Attract);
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
            if (_stateMachine == null || _stateMachine.CurrentState != GameState.Attract)
            {
                return;
            }

            _carouselTimer += Time.unscaledDeltaTime;
            if (_carouselTimer < _carouselStepSeconds)
            {
                return;
            }

            _carouselTimer = 0f;
            _carouselIndex = (_carouselIndex + 1) % CarouselModeKeys.Length;
            CarouselModeChanged?.Invoke(CurrentCarouselModeKey);
        }

        private void HandleStateChanged(GameState previous, GameState next)
        {
            var isAttract = next == GameState.Attract;
            SetVisible(isAttract);

            if (!isAttract)
            {
                return;
            }

            _carouselTimer = 0f;
            _carouselIndex = 0;
            CarouselModeChanged?.Invoke(CurrentCarouselModeKey);
        }

        private void SetVisible(bool visible)
        {
            if (_attractRoot != null && _attractRoot.activeSelf != visible)
            {
                _attractRoot.SetActive(visible);
            }
        }
    }
}
