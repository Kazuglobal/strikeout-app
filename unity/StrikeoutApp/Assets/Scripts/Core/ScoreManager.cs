using System;
using System.Collections.Generic;

namespace Strikeout.Core
{
    /// <summary>
    /// Tracks hits/throws/hit-rate/combo/score for the currently active mode and accumulates a
    /// per-mode score total, exposing an immutable snapshot for the result screen
    /// (docs/05_game_design.md 5.4.4 combo table, 5.4.5 result HUD).
    /// </summary>
    public sealed class ScoreManager
    {
        /// <summary>
        /// Combo multiplier steps (docs/05_game_design.md 5.4.4, common `comboTable` across all modes):
        /// combo 0-1 -> x1.0, 2-3 -> x1.2, 4-5 -> x1.5, 6-9 -> x2.0, 10+ -> x3.0.
        /// </summary>
        private static readonly (int MinCombo, float Multiplier)[] ComboSteps =
        {
            (0, 1.0f),
            (2, 1.2f),
            (4, 1.5f),
            (6, 2.0f),
            (10, 3.0f)
        };

        private readonly Dictionary<string, int> _scoreByMode = new();

        public string CurrentModeKey { get; private set; }
        public int Score { get; private set; }
        public int BallsThrown { get; private set; }
        public int Hits { get; private set; }
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }

        /// <summary>Hits / BallsThrown in [0,1]; 0 when no balls have been thrown yet.</summary>
        public float HitRate => BallsThrown == 0 ? 0f : (float)Hits / BallsThrown;

        /// <summary>Score accumulated per mode key across the current play session (survives BeginMode resets).</summary>
        public IReadOnlyDictionary<string, int> ScoreByMode => _scoreByMode;

        /// <summary>Resolves the active combo multiplier for a given combo count (docs/05_game_design.md 5.4.4).</summary>
        public static float GetComboMultiplier(int combo)
        {
            var multiplier = ComboSteps[0].Multiplier;
            foreach (var step in ComboSteps)
            {
                if (combo >= step.MinCombo)
                {
                    multiplier = step.Multiplier;
                }
            }

            return multiplier;
        }

        /// <summary>Resets per-round counters (score/throws/hits/combo) and marks the active mode for accumulation.</summary>
        public void BeginMode(string modeKey)
        {
            CurrentModeKey = modeKey;
            Score = 0;
            BallsThrown = 0;
            Hits = 0;
            Combo = 0;
            MaxCombo = 0;
        }

        /// <summary>Registers a consumed pitch (a detected impact, whether it scores or not).</summary>
        public void RegisterThrow() => BallsThrown++;

        /// <summary>
        /// Registers a scoring hit: advances the combo, applies the combo multiplier to
        /// <paramref name="basePoints"/>, and returns the actual points awarded.
        /// </summary>
        public int RegisterHit(int basePoints)
        {
            Hits++;
            Combo++;
            if (Combo > MaxCombo)
            {
                MaxCombo = Combo;
            }

            var awarded = (int)Math.Round(basePoints * GetComboMultiplier(Combo), MidpointRounding.AwayFromZero);
            Score += awarded;
            AccumulateModeScore(awarded);
            return awarded;
        }

        /// <summary>Registers a non-scoring outcome (MISS_WALL, HIT_DEAD, time-out) that breaks the combo streak.</summary>
        public void RegisterComboBreak() => Combo = 0;

        /// <summary>Adds a flat bonus (e.g. all-clear bonus, remaining-ball bonus) outside the combo formula.</summary>
        public void AddBonus(int points)
        {
            Score += points;
            AccumulateModeScore(points);
        }

        private void AccumulateModeScore(int points)
        {
            if (string.IsNullOrEmpty(CurrentModeKey))
            {
                return;
            }

            _scoreByMode.TryGetValue(CurrentModeKey, out var existing);
            _scoreByMode[CurrentModeKey] = existing + points;
        }

        /// <summary>Immutable snapshot of the current round's stats, suitable for the result screen.</summary>
        public ResultSummary GetSummary() => new ResultSummary(
            CurrentModeKey,
            Score,
            Hits,
            BallsThrown,
            HitRate,
            MaxCombo);
    }

    /// <summary>Immutable result-screen snapshot (docs/05_game_design.md 5.4.5).</summary>
    public readonly struct ResultSummary
    {
        public readonly string ModeKey;
        public readonly int Score;
        public readonly int Hits;
        public readonly int BallsThrown;
        public readonly float HitRate;
        public readonly int MaxCombo;

        public ResultSummary(string modeKey, int score, int hits, int ballsThrown, float hitRate, int maxCombo)
        {
            ModeKey = modeKey;
            Score = score;
            Hits = hits;
            BallsThrown = ballsThrown;
            HitRate = hitRate;
            MaxCombo = maxCombo;
        }
    }
}
