using System;
using System.Collections.Generic;
using UnityEngine;
using StrikeOut.Core;

namespace StrikeOut.Domain
{
    /// <summary>
    /// グリッドレイアウトの正準定数 (docs/05 §5.2.1–5.2.3, docs/10 §10.4)。
    /// 座標はすべて投影ピクセル (1920×1200, 原点=左上, x右+, y下+)。
    /// </summary>
    public static class GridLayout
    {
        // キャンバス / 有効表示帯 (docs/05 §5.2.1)
        public const int CanvasWidth = 1920;
        public const int CanvasHeight = 1200;
        public const int EffectiveTop = 60;      // y<60 は上部黒帯
        public const int EffectiveBottom = 1140; // y>1140 は下部黒帯

        // 3×3 プレイフィールド (docs/05 §5.2.2)
        public const int Grid3OriginX = 540;
        public const int Grid3OriginY = 200;
        public const int Grid3CellPx = 280;
        public const int Grid3FieldPx = 840;

        // 難易度別 描画/判定半径 (docs/05 §5.5.2 表)
        public const float Grid3DrawRadiusEasy = 120f;
        public const float Grid3HitRadiusEasy = 130f;
        public const float Grid3DrawRadiusNormal = 100f;
        public const float Grid3HitRadiusNormal = 120f;
        public const float Grid3DrawRadiusHard = 70f;   // 0.70× 正準 (docs/10 §10.4)
        public const float Grid3HitRadiusHard = 90f;
        public const int HardJitterPx = 40;             // Hard: セル内 ±40px (docs/05 §5.5.2)

        // 5×5 プレイフィールド (docs/05 §5.2.3)
        public const int Grid5OriginX = 160;
        public const int Grid5OriginY = 150;
        public const int Grid5TileW = 320;
        public const int Grid5TileH = 180;
        public const int Grid5FieldW = 1600;
        public const int Grid5FieldH = 900;
        public const float Grid5DrawRadius = 75f;       // 視覚のみ。判定はタイル矩形内包
    }

    /// <summary>
    /// 的グリッド: 不変レイアウト (TargetDef) と可変状態 (TargetState / LastHitMs) の集約。
    /// レイアウト定義は生成後に不変。状態変更は SetState / MarkHit / ResetAll /
    /// RelocateTarget (Hard 再点灯) のみを通す。
    /// </summary>
    public sealed class TargetGrid
    {
        /// <summary>未命中を表す番兵値 (クールダウン判定でのオーバーフロー防止に必ず比較すること)。</summary>
        public const long NeverHitMs = long.MinValue;

        private readonly TargetDef[] _defs;      // index = TargetId - 1
        private readonly TargetState[] _states;
        private readonly long[] _lastHitMs;
        private readonly float _jitterPx;

        public Acceptance Acceptance { get; }
        public Rect Playfield { get; }
        public int Columns { get; }
        public int Rows { get; }
        public int Count => _defs.Length;
        public IReadOnlyList<TargetDef> Targets => _defs;

        private TargetGrid(Acceptance acceptance, Rect playfield, int columns, int rows,
                           TargetDef[] defs, float jitterPx)
        {
            Acceptance = acceptance;
            Playfield = playfield;
            Columns = columns;
            Rows = rows;
            _defs = defs;
            _jitterPx = jitterPx;
            _states = new TargetState[defs.Length];
            _lastHitMs = new long[defs.Length];
            ResetAll(TargetState.Active);
        }

        // ---- 生成 ----

        /// <summary>3×3 グリッド (モード1–4) を難易度正準値で生成する。Hard は IRng 必須 (±40px ジッタ)。</summary>
        public static TargetGrid CreateGrid3x3(Difficulty difficulty, IRng rng = null)
        {
            float drawR, hitR;
            switch (difficulty)
            {
                case Difficulty.Easy:
                    drawR = GridLayout.Grid3DrawRadiusEasy; hitR = GridLayout.Grid3HitRadiusEasy;
                    break;
                case Difficulty.Normal:
                    drawR = GridLayout.Grid3DrawRadiusNormal; hitR = GridLayout.Grid3HitRadiusNormal;
                    break;
                case Difficulty.Hard:
                    drawR = GridLayout.Grid3DrawRadiusHard; hitR = GridLayout.Grid3HitRadiusHard;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(difficulty), difficulty, "未知の難易度");
            }
            float jitter = difficulty == Difficulty.Hard ? GridLayout.HardJitterPx : 0f;
            return CreateGrid3x3(drawR, hitR, jitter, rng);
        }

        /// <summary>
        /// 3×3 グリッドを任意半径 (targetSizePct スケール後の値) で生成する。
        /// jitterPx &gt; 0 の場合は各的をセル中心から ±jitterPx で決定的にオフセットする (IRng 注入)。
        /// </summary>
        public static TargetGrid CreateGrid3x3(float drawRadiusPx, float hitRadiusPx, float jitterPx, IRng rng)
        {
            if (drawRadiusPx <= 0f) throw new ArgumentOutOfRangeException(nameof(drawRadiusPx), drawRadiusPx, "描画半径は正の値");
            if (hitRadiusPx <= 0f) throw new ArgumentOutOfRangeException(nameof(hitRadiusPx), hitRadiusPx, "判定半径は正の値");
            if (jitterPx < 0f) throw new ArgumentOutOfRangeException(nameof(jitterPx), jitterPx, "ジッタは 0 以上");
            if (jitterPx > 0f && rng == null)
                throw new ArgumentNullException(nameof(rng), "配置ジッタには IRng の注入が必要 (決定性のため)");

            const int cols = 3, rows = 3;
            var defs = new TargetDef[cols * rows];
            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < cols; col++)
                {
                    int id = row * cols + col + 1;   // 的番号: 1起点・左上から行優先
                    var cellRect = new Rect(
                        GridLayout.Grid3OriginX + col * GridLayout.Grid3CellPx,
                        GridLayout.Grid3OriginY + row * GridLayout.Grid3CellPx,
                        GridLayout.Grid3CellPx, GridLayout.Grid3CellPx);
                    var center = cellRect.center;    // Cx={680,960,1240}, Cy={340,620,900}
                    if (jitterPx > 0f) center += JitterOffset(rng, jitterPx);
                    defs[id - 1] = new TargetDef(id, center, drawRadiusPx, hitRadiusPx, cellRect,
                                                 Scoring.Mode4BaseValue(id));
                }
            }
            var playfield = new Rect(GridLayout.Grid3OriginX, GridLayout.Grid3OriginY,
                                     GridLayout.Grid3FieldPx, GridLayout.Grid3FieldPx);
            return new TargetGrid(Acceptance.Circle, playfield, cols, rows, defs, jitterPx);
        }

        /// <summary>5×5 グリッド (モード5) を生成する。受入はタイル矩形内包 (空隙なし)。</summary>
        public static TargetGrid CreateGrid5x5()
        {
            const int cols = 5, rows = 5;
            var defs = new TargetDef[cols * rows];
            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < cols; col++)
                {
                    int id = row * cols + col + 1;
                    var tileRect = new Rect(
                        GridLayout.Grid5OriginX + col * GridLayout.Grid5TileW,
                        GridLayout.Grid5OriginY + row * GridLayout.Grid5TileH,
                        GridLayout.Grid5TileW, GridLayout.Grid5TileH);
                    // 中心: Cx={320,640,960,1280,1600}, Cy={240,420,600,780,960}
                    // HitRadius は RECT 受入では未使用 (0)。
                    defs[id - 1] = new TargetDef(id, tileRect.center, GridLayout.Grid5DrawRadius,
                                                 0f, tileRect, Scoring.Mode5TileBase);
                }
            }
            var playfield = new Rect(GridLayout.Grid5OriginX, GridLayout.Grid5OriginY,
                                     GridLayout.Grid5FieldW, GridLayout.Grid5FieldH);
            return new TargetGrid(Acceptance.Rect, playfield, cols, rows, defs, 0f);
        }

        // ---- 参照 ----

        /// <summary>センサー確定 cell (0起点) → 的番号 (1起点)。契約外の値は false。</summary>
        public bool TryGetTargetIdForCell(int cell, out int targetId)
        {
            if (cell < 0 || cell >= Count)
            {
                targetId = 0;
                return false;
            }
            targetId = cell + 1;
            return true;
        }

        public TargetDef GetDef(int targetId)
        {
            ValidateId(targetId);
            return _defs[targetId - 1];
        }

        public TargetState GetState(int targetId)
        {
            ValidateId(targetId);
            return _states[targetId - 1];
        }

        public long GetLastHitMs(int targetId)
        {
            ValidateId(targetId);
            return _lastHitMs[targetId - 1];
        }

        public bool HasBeenHit(int targetId) => GetLastHitMs(targetId) != NeverHitMs;

        /// <summary>指定状態の的数 (例: EXTINGUISHED の数=リビール進捗)。</summary>
        public int CountInState(TargetState state)
        {
            int n = 0;
            for (int i = 0; i < _states.Length; i++)
            {
                if (_states[i] == state) n++;
            }
            return n;
        }

        /// <summary>全的が指定状態か (例: 全消灯=オールクリア判定)。</summary>
        public bool AllInState(TargetState state) => CountInState(state) == Count;

        // ---- 状態変更 ----

        public void SetState(int targetId, TargetState state)
        {
            ValidateId(targetId);
            _states[targetId - 1] = state;
        }

        /// <summary>命中時刻を記録する (セル単位クールダウンの基準)。判定確定後に GameSession/モード側が呼ぶ。</summary>
        public void MarkHit(int targetId, long tCaptureMs)
        {
            ValidateId(targetId);
            _lastHitMs[targetId - 1] = tCaptureMs;
        }

        /// <summary>全的の状態と命中履歴を初期化する (セッション開始/イラスト差替時)。</summary>
        public void ResetAll(TargetState state)
        {
            for (int i = 0; i < _states.Length; i++)
            {
                _states[i] = state;
                _lastHitMs[i] = NeverHitMs;
            }
        }

        /// <summary>
        /// Hard の再点灯 (6.0s 消灯→別位置) 用: 的中心をセル内 ±jitter で再抽選し TargetDef を差し替える。
        /// レイアウト定義の変更はこのメソッドのみ許す (CIRCLE + ジッタ付きレイアウト専用)。
        /// </summary>
        public void RelocateTarget(int targetId, IRng rng)
        {
            if (rng == null) throw new ArgumentNullException(nameof(rng));
            if (Acceptance != Acceptance.Circle)
                throw new InvalidOperationException("RelocateTarget は CIRCLE 受入 (3×3) 専用");
            if (_jitterPx <= 0f)
                throw new InvalidOperationException("ジッタなしレイアウトでは再配置できない");
            ValidateId(targetId);

            var old = _defs[targetId - 1];
            var center = old.CellRect.center + JitterOffset(rng, _jitterPx);
            _defs[targetId - 1] = new TargetDef(old.Id, center, old.DrawRadius, old.HitRadius,
                                                old.CellRect, old.PointValue);
        }

        // ---- 内部 ----

        private static Vector2 JitterOffset(IRng rng, float jitterPx)
        {
            int range = Mathf.RoundToInt(jitterPx);
            // [-range, +range] の一様整数 (決定的)。ガター80px > ジッタ40px で隣接排他は維持される。
            float dx = rng.Next(2 * range + 1) - range;
            float dy = rng.Next(2 * range + 1) - range;
            return new Vector2(dx, dy);
        }

        private void ValidateId(int targetId)
        {
            if (targetId < 1 || targetId > Count)
                throw new ArgumentOutOfRangeException(nameof(targetId), targetId, $"的番号は 1..{Count}");
        }
    }
}
