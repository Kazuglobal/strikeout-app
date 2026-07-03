using System;
using UnityEngine;
using Strikeout.Core;

namespace Strikeout.UI
{
    /// <summary>
    /// Result screen (docs/05_game_design.md 5.4.5): visible only while
    /// <see cref="GameStateMachine.CurrentState"/> == <see cref="GameState.Result"/>. Captures an
    /// immutable <see cref="ResultSummary"/> snapshot the instant Result is entered (rather than
    /// reading <see cref="ScoreManager"/> live) so the displayed numbers stay frozen even if a
    /// subsequent <c>IGameMode.OnEnter()</c> resets ScoreManager for the next round before the
    /// player leaves this screen.
    ///
    /// Both navigation actions documented in 5.4.5 ("もういちど（同モード）/ ほかのモード") route through
    /// <see cref="GameStateMachine.RequestReturnToModeSelect"/>, matching the canonical state
    /// diagram exactly (docs 5.4.1 mermaid: <c>RESULT --&gt; MODE_SELECT: 続けて遊ぶ</c>) -- there is
    /// no separate "replay same mode without re-selecting" transition in that diagram, so both
    /// actions land on <see cref="ModeSelectUI"/>, from which "same mode" is simply re-picking the
    /// same card/key.
    /// </summary>
    public sealed class ResultUI : MonoBehaviour
    {
        [SerializeField] private GameStateMachine _stateMachine;
        [SerializeField] private GameObject _panelRoot;

        [Header("docs/05_game_design.md 5.4.5 rank thresholds (5.7 settings.json result.rankThresholds)")]
        [SerializeField] private int _rankSThreshold = 3000;
        [SerializeField] private int _rankAThreshold = 2000;
        [SerializeField] private int _rankBThreshold = 1000;

        private ScoreManager _scoreManager;

        /// <summary>Frozen snapshot of the just-finished round; default until the first Result entry.</summary>
        public ResultSummary Summary { get; private set; }

        /// <summary>Rank letter (S/A/B/C) computed from <see cref="Summary"/>.Score against the
        /// configured thresholds.</summary>
        public char Rank { get; private set; } = 'C';

        /// <summary>Raised the instant a new result snapshot is captured (docs 5.4.5 "スコアカウント
        /// アップ→ランク発表" cue point for a future presentation layer).</summary>
        public event Action<ResultSummary, char> ResultShown;

        private void Awake()
        {
            if (_stateMachine == null)
            {
                _stateMachine = FindObjectOfType<GameStateMachine>();
            }
        }

        /// <summary>Injects the shared ScoreManager instance (Bootstrap owns construction).</summary>
        public void Configure(ScoreManager scoreManager) => _scoreManager = scoreManager;

        private void OnEnable()
        {
            if (_stateMachine == null)
            {
                return;
            }

            _stateMachine.StateChanged += HandleStateChanged;
            SetVisible(_stateMachine.CurrentState == GameState.Result);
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
            var isResult = next == GameState.Result;
            SetVisible(isResult);

            if (!isResult || _scoreManager == null)
            {
                return;
            }

            Summary = _scoreManager.GetSummary();
            Rank = ComputeRank(Summary.Score);
            ResultShown?.Invoke(Summary, Rank);
        }

        private char ComputeRank(int score)
        {
            if (score >= _rankSThreshold)
            {
                return 'S';
            }

            if (score >= _rankAThreshold)
            {
                return 'A';
            }

            if (score >= _rankBThreshold)
            {
                return 'B';
            }

            return 'C';
        }

        /// <summary>"もういちど" / "ほかのモード" (docs 5.4.5): both return to mode selection per the
        /// canonical state diagram; wire to the respective UGUI buttons.</summary>
        public void ContinueToModeSelect() => _stateMachine?.RequestReturnToModeSelect();

        private void SetVisible(bool visible)
        {
            if (_panelRoot != null && _panelRoot.activeSelf != visible)
            {
                _panelRoot.SetActive(visible);
            }
        }
    }
}
