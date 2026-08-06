using System.Collections.Generic;

namespace StrikeOut.Core
{
    /// <summary>セッションの読み取り専用スナップショット (HUD/リザルト表示用)。</summary>
    public sealed class GameSnapshot
    {
        public readonly GameModeId Mode;
        public readonly Difficulty Difficulty;
        public readonly int Score;
        public readonly int Combo;
        public readonly float ComboMult;
        public readonly int BallsThrown;
        public readonly int Hits;
        public readonly int RemainingBalls;   // モード1/2 以外は -1
        public readonly float TimeLeftSec;    // 時限モード以外は -1
        public readonly int MaxCombo;
        public readonly IReadOnlyList<int> HitOrder;

        public GameSnapshot(GameModeId mode, Difficulty difficulty, int score, int combo, float comboMult,
                            int ballsThrown, int hits, int remainingBalls, float timeLeftSec, int maxCombo,
                            IReadOnlyList<int> hitOrder)
        {
            Mode = mode; Difficulty = difficulty; Score = score; Combo = combo; ComboMult = comboMult;
            BallsThrown = ballsThrown; Hits = hits; RemainingBalls = remainingBalls;
            TimeLeftSec = timeLeftSec; MaxCombo = maxCombo; HitOrder = hitOrder;
        }
    }

    // ---- EventBus で流通する正準イベント (モジュール間契約) ----

    /// <summary>命中イベントが判定された (演出・スコア反映のトリガ)。</summary>
    public readonly struct HitJudged
    {
        public readonly HitEventIn Raw;
        public readonly JudgeResult Result;
        public HitJudged(HitEventIn raw, JudgeResult result) { Raw = raw; Result = result; }
    }

    /// <summary>画面状態が遷移した。</summary>
    public readonly struct ScreenChanged
    {
        public readonly ScreenState Prev;
        public readonly ScreenState Next;
        public ScreenChanged(ScreenState prev, ScreenState next) { Prev = prev; Next = next; }
    }

    /// <summary>セッション状態が更新された (HUD 更新トリガ)。</summary>
    public readonly struct SessionUpdated
    {
        public readonly GameSnapshot Snapshot;
        public SessionUpdated(GameSnapshot snapshot) { Snapshot = snapshot; }
    }

    /// <summary>的の表示状態が変わった (ビュー反映トリガ)。</summary>
    public readonly struct TargetChanged
    {
        public readonly int TargetId;
        public readonly TargetState State;
        public TargetChanged(int targetId, TargetState state) { TargetId = targetId; State = state; }
    }

    /// <summary>モード5: リビール進捗。</summary>
    public readonly struct RevealProgress
    {
        public readonly string SetId;
        public readonly int Removed;
        public readonly int Total;
        public RevealProgress(string setId, int removed, int total) { SetId = setId; Removed = removed; Total = total; }
    }

    /// <summary>モード3: 指定ターゲットの出題が変わった。</summary>
    public readonly struct PromptChanged
    {
        public readonly int TargetId;
        public readonly int Index;   // 1起点
        public readonly int Total;
        public PromptChanged(int targetId, int index, int total) { TargetId = targetId; Index = index; Total = total; }
    }

    /// <summary>センサー状態が変わった (PAUSE オーバーレイ制御)。</summary>
    public readonly struct SensorChanged
    {
        public readonly SensorState State;
        public SensorChanged(SensorState state) { State = state; }
    }

    /// <summary>カウントダウン (3→2→1→0=START)。</summary>
    public readonly struct CountdownTick
    {
        public readonly int Value;
        public CountdownTick(int value) { Value = value; }
    }

    /// <summary>リザルト確定。</summary>
    public readonly struct ResultReady
    {
        public readonly GameSnapshot Final;
        public readonly string Rank;   // S/A/B/C
        public ResultReady(GameSnapshot final, string rank) { Final = final; Rank = rank; }
    }
}
