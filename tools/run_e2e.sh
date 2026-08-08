#!/usr/bin/env bash
#
# StrikeOut E2E (macOS / Linux 用): Simulator → SensorService の 2 プロセスを実走させ、
# スクリプト投球の検出とホモグラフィ非依存の物理方向をログでアサートする。
# Windows では tools/run_e2e.ps1 (Unity ビルド込みの 3 プロセス版) を使う。
#
# 使い方:
#   bash tools/run_e2e.sh                # ビルド → 実行 30 秒 → 検証
#   RUN_SECONDS=45 bash tools/run_e2e.sh # 実行時間の変更
#   SKIP_BUILD=1 bash tools/run_e2e.sh   # ビルド済みの再実行
#
# 前提: .NET 8 SDK (macOS: brew install --cask dotnet-sdk)
#
set -euo pipefail

REPO="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$REPO/build/e2e"
RUN_SECONDS="${RUN_SECONDS:-30}"
SIM_LOG="$OUT/sim.log"
SVC_LOG="$OUT/svc.log"

mkdir -p "$OUT"
: > "$SIM_LOG"
: > "$SVC_LOG"

FAIL=0
ok() { printf '  [OK] %s\n' "$1"; }
ng() { printf '  [NG] %s\n' "$1"; FAIL=$((FAIL + 1)); }

# ---------------------------------------------------------------
echo ""
echo "=== 1. .NET ビルド ==="
if [ "${SKIP_BUILD:-0}" != "1" ]; then
    dotnet build "$REPO/src/StrikeOut.sln" -v quiet --nologo
fi
ok ".NET ビルド完了"

# ---------------------------------------------------------------
echo ""
echo "=== 2. プロセス起動 ==="
SIM_PID=""
SVC_PID=""
cleanup() {
    [ -n "$SVC_PID" ] && kill "$SVC_PID" 2>/dev/null || true
    [ -n "$SIM_PID" ] && kill "$SIM_PID" 2>/dev/null || true
}
trap cleanup EXIT

dotnet "$REPO/src/Simulator/bin/Debug/net8.0/Simulator.dll" \
    --port 10940 --scenario default \
    > "$SIM_LOG" 2> "$OUT/sim.err.log" &
SIM_PID=$!
echo "  Simulator 起動 (pid=$SIM_PID)"
sleep 2

dotnet "$REPO/src/SensorService/bin/Debug/net8.0/SensorService.dll" \
    --config "$REPO/tools/e2e-config" --log "$OUT/svc-logs" \
    > "$SVC_LOG" 2> "$OUT/svc.err.log" &
SVC_PID=$!
echo "  SensorService 起動 (pid=$SVC_PID)"

echo "  ${RUN_SECONDS} 秒間 実行..."
sleep "$RUN_SECONDS"
cleanup
trap - EXIT
sleep 1

# ---------------------------------------------------------------
echo ""
echo "=== 3. 検証 ==="

# 3-1. シミュレータが 10 投 (9セル + ガター) を投げたか
THROWS=$(grep -c 'SIM: throw' "$SIM_LOG" || true)
if [ "$THROWS" -ge 10 ]; then ok "Simulator 投球 ${THROWS} 件"; else ng "Simulator の投球が不足 (期待 >=10, 実際 ${THROWS})"; fi

# 3-2. サービスが各投球を命中として検出したか
HITS=$(grep -c 'SVC: hit' "$SVC_LOG" || true)
if [ "$HITS" -ge 10 ]; then ok "SensorService 検出 ${HITS} 件"; else ng "SensorService の検出が不足 (期待 >=10, 実際 ${HITS})"; fi

# 3-3. 3×3 の 9 セルすべてが検出されたか
MISSING=""
for c in 0 1 2 3 4 5 6 7 8; do
    grep -q "SVC: hit seq=[0-9]* cell=$c " "$SVC_LOG" || MISSING="$MISSING $c"
done
if [ -z "$MISSING" ]; then ok "9セル (0-8) すべて検出"; else ng "未検出セル:${MISSING}"; fi

# 3-4. ガター (-1)
if grep -q 'SVC: hit seq=[0-9]* cell=-1 ' "$SVC_LOG"; then ok "ガター (cell=-1) 検出"; else ng "ガターが未検出"; fi

# 3-5. 【トートロジー対策】投球壁座標の物理方向
#   Simulator は SensorService と同一ホモグラフィの逆写像で投球を作るため、セル番号の
#   往復一致 (3-2/3-3) は行列の正しさを証明しない。H に依存しない物理的事実を要求する。
#   SIM ログ形式: "SIM: throw t=6000 cell=0 x=-1760 y=2677"
wall_xy() {
    awk -v want="cell=$1" '/^SIM: throw/ && $4 == want { gsub(/[xy]=/, ""); print $5, $6; exit }' "$SIM_LOG"
}
read -r X0 Y0 <<< "$(wall_xy 0)" || true
read -r X2 _  <<< "$(wall_xy 2)" || true
read -r X1 _  <<< "$(wall_xy 1)" || true
read -r _  Y6 <<< "$(wall_xy 6)" || true

if [ -n "${Y0:-}" ] && [ -n "${Y6:-}" ] && [ -n "${X2:-}" ] && [ -n "${X1:-}" ]; then
    if [ "$Y0" -gt "$Y6" ]; then
        ok "物理方向: 画面上段 cell0 (y=${Y0}mm) > 下段 cell6 (y=${Y6}mm) — 上下反転なし"
    else
        ng "上下反転: cell0 (y=${Y0}mm) が cell6 (y=${Y6}mm) より低い壁位置"
    fi
    if [ "$X0" -lt "$X2" ]; then
        ok "物理方向: 画面左 cell0 (x=${X0}mm) < 右 cell2 (x=${X2}mm) — 左右反転なし"
    else
        ng "左右反転: cell0 (x=${X0}mm) が cell2 (x=${X2}mm) より右"
    fi
    X1_ABS=${X1#-}
    if [ "$X1_ABS" -lt 500 ]; then
        ok "物理方向: 中央列 cell1 (x=${X1}mm) はセンサー正面近傍 — 原点ズレなし"
    else
        ng "原点ズレ: 中央列 cell1 (x=${X1}mm) が bottom-center 正面から 500mm 超"
    fi
else
    ng "物理方向の検証に必要な SIM 投球座標が揃っていない"
fi

# ---------------------------------------------------------------
echo ""
echo "=== 結果 ==="
echo "ログ: $OUT"
if [ "$FAIL" -eq 0 ]; then
    echo "E2E 成功"
    exit 0
fi
echo "E2E 失敗 (${FAIL} 件)"
exit 1
