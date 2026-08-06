using System;
using UnityEngine;
using StrikeOut.Core;

namespace StrikeOut.Domain
{
    /// <summary>
    /// 命中イベント → 判定結果の純関数 (docs/05 §5.2.4 resolveHit / docs/10 §10.1)。
    ///
    /// 正準規則:
    /// - センサーサービスが確定した cell を再計算しない (的同定は cell → TargetId = cell + 1)。
    /// - (u,v) は centerAccuracy 計算と MISS_OUT / MISS_WALL の区別にのみ使用する。
    /// - 本クラスはグリッド状態を変更しない (LastHitMs / TargetState の更新は呼び出し側の責務)。
    /// </summary>
    public static class Judge
    {
        /// <summary>セル単位クールダウン既定値 (docs/10 §10.4 cellCooldownMs=150)。</summary>
        public const int DefaultCellCooldownMs = 150;

        /// <summary>
        /// 命中イベントを判定する。
        /// </summary>
        /// <param name="e">受信した命中イベント (confidence 足切りは受信層で実施済みの前提)。</param>
        /// <param name="grid">現在レイアウトのグリッド状態。</param>
        /// <param name="nowMs">受信時刻 (OS起動後ms)。t_capture_ms が不正 (&lt;=0) の場合のみ代用する。</param>
        /// <param name="cellCooldownMs">セル単位クールダウン (既定150ms)。</param>
        public static JudgeResult Resolve(in HitEventIn e, TargetGrid grid, long nowMs,
                                          int cellCooldownMs = DefaultCellCooldownMs)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            if (cellCooldownMs < 0)
                throw new ArgumentOutOfRangeException(nameof(cellCooldownMs), cellCooldownMs, "クールダウンは 0 以上");

            var p = new Vector2(e.U, e.V);

            // 1) cell=-1 (受入領域外) および契約外のセル値:
            //    プレイフィールド矩形内なら MISS_WALL (場内ガター・球消費)、外なら MISS_OUT (黒帯/HUD帯/場外・非消費)。
            if (!grid.TryGetTargetIdForCell(e.Cell, out int targetId))
                return ResolveMiss(p, grid);

            // クールダウン判定は走査確定時刻 t_capture_ms を基準にする (§5.2.4)。
            long tMs = e.TCaptureMs > 0 ? e.TCaptureMs : nowMs;

            // 2) セル単位クールダウン: 前回命中から cellCooldownMs 未満は状態を問わず DEBOUNCED (二重加点抑止)。
            //    NeverHitMs (未命中番兵) との減算はオーバーフローするため必ず先に除外する。
            long lastHit = grid.GetLastHitMs(targetId);
            if (lastHit != TargetGrid.NeverHitMs && tMs - lastHit < cellCooldownMs)
                return new JudgeResult(HitJudgeKind.Debounced, targetId, 0f);

            // 3) ACTIVE の的 → HIT (CIRCLE は中心精度付き、RECT はタイル内包=常に 1.0)。
            if (grid.GetState(targetId) == TargetState.Active)
                return new JudgeResult(HitJudgeKind.Hit, targetId, CenterAccuracy(grid, targetId, p));

            // 4) 消灯済み等 (ACTIVE 以外) → HIT_DEAD (加点なし・軽演出・球は消費)。
            return new JudgeResult(HitJudgeKind.HitDead, targetId, 0f);
        }

        private static JudgeResult ResolveMiss(Vector2 p, TargetGrid grid)
        {
            return grid.Playfield.Contains(p)
                ? new JudgeResult(HitJudgeKind.MissWall, 0, 0f)
                : new JudgeResult(HitJudgeKind.MissOut, 0, 0f);
        }

        /// <summary>
        /// 中心精度 [0..1]。CIRCLE: clamp(1 - dist/hitRadius, 0, 1)。RECT: 常に 1.0。
        /// cell はセンサー確定値のため、(u,v) が判定円の外でも HIT は覆さず精度 0 とする。
        /// </summary>
        private static float CenterAccuracy(TargetGrid grid, int targetId, Vector2 p)
        {
            if (grid.Acceptance == Acceptance.Rect) return 1f;
            var def = grid.GetDef(targetId);
            float dist = Vector2.Distance(def.Center, p);
            return Mathf.Clamp01(1f - dist / def.HitRadius);
        }
    }
}
