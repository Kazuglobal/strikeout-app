using System;
using UnityEngine;

namespace StrikeOut.Core
{
    /// <summary>センサーサービスの状態 (ICD /heartbeat sensor_state, docs/10 §10.1)。数値は ICD 準拠。</summary>
    public enum SensorState
    {
        Disconnected = 0,
        Connecting = 1,
        Streaming = 2,
        Error = 3,
    }

    /// <summary>受信した命中イベント (ICD /hit 9引数, docs/10 §10.1)。座標は投影ピクセル 1920×1200。</summary>
    public readonly struct HitEventIn
    {
        public readonly int Seq;
        public readonly long TCaptureMs;   // OS起動後ms (GetTickCount64 相当)
        public readonly int U;             // 0..1919
        public readonly int V;             // 0..1199
        public readonly int XWallMm;       // ログ/精度分析用 (判定に使わない)
        public readonly int YWallMm;
        public readonly int Cell;          // 0..8 / 0..24 / -1 (サービス確定セル)
        public readonly int ClusterSize;
        public readonly float Confidence;  // 0..1

        public HitEventIn(int seq, long tCaptureMs, int u, int v, int xWallMm, int yWallMm,
                          int cell, int clusterSize, float confidence)
        {
            Seq = seq; TCaptureMs = tCaptureMs; U = u; V = v;
            XWallMm = xWallMm; YWallMm = yWallMm; Cell = cell;
            ClusterSize = clusterSize; Confidence = confidence;
        }
    }

    /// <summary>的の状態 (docs/05 §5.3.2)。</summary>
    public enum TargetState
    {
        Hidden,
        Spawning,
        Active,
        HitAnim,
        Extinguished,
        Respawning,
    }

    /// <summary>受入方式 (docs/05 §5.2.4): モード1–4=円形、モード5=タイル矩形 (空隙なし)。</summary>
    public enum Acceptance
    {
        Circle,
        Rect,
    }

    /// <summary>ゲームモード (RFP 4-(1)〜(5), docs/05 §5.5)。</summary>
    public enum GameModeId
    {
        Basic = 1,
        Difficulty = 2,
        Designated = 3,
        TimeAttack = 4,
        Reveal = 5,
    }

    public enum Difficulty
    {
        Easy = 0,
        Normal = 1,
        Hard = 2,
    }

    /// <summary>命中判定の結果種別 (docs/05 §5.2.4 resolveHit)。</summary>
    public enum HitJudgeKind
    {
        MissOut,     // 黒帯/HUD帯/場外 — スコア非対象・球非消費
        MissWall,    // 場内ガター — 球消費
        Hit,         // ACTIVE 的に命中
        HitDead,     // 消灯済みへの再命中 — 加点なし・球消費
        Debounced,   // セル/タイル クールダウン内の重複 — 無視
    }

    /// <summary>判定結果。TargetId は的番号 (3x3: 1..9 / 5x5: 1..25)、対象なしは 0。</summary>
    public readonly struct JudgeResult
    {
        public readonly HitJudgeKind Kind;
        public readonly int TargetId;
        public readonly float CenterAccuracy; // [0..1], CIRCLE 受入の Hit のみ有効

        public JudgeResult(HitJudgeKind kind, int targetId, float centerAccuracy)
        {
            Kind = kind; TargetId = targetId; CenterAccuracy = centerAccuracy;
        }
    }

    /// <summary>的の不変定義 (座標は投影px)。実行時状態は Domain 側で別管理する。</summary>
    public sealed class TargetDef
    {
        public readonly int Id;            // 1起点 (docs/05 §5.2.2 の的番号と一致)
        public readonly Vector2 Center;    // 投影px
        public readonly float DrawRadius;
        public readonly float HitRadius;   // CIRCLE 受入のみ使用
        public readonly Rect CellRect;     // RECT 受入のみ使用 (投影px)
        public readonly int PointValue;

        public TargetDef(int id, Vector2 center, float drawRadius, float hitRadius, Rect cellRect, int pointValue)
        {
            Id = id; Center = center; DrawRadius = drawRadius; HitRadius = hitRadius;
            CellRect = cellRect; PointValue = pointValue;
        }
    }

    /// <summary>画面状態 (docs/05 §5.4.1 の正準遷移)。</summary>
    public enum ScreenState
    {
        Boot,
        CalibCheck,
        StaffCalib,
        Attract,
        ModeSelect,
        Ready,
        Countdown,
        Play,
        Paused,       // センサー切断からの復旧オーバーレイ
        Result,
    }
}
