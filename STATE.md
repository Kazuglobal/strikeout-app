# STATE — strikeout 全実装ループ

## 目的地 (VISION / 完了条件)
docs/ の仕様(正典=docs/10_canonical_decisions.md)に基づき、以下が**このマシンで実際に動く**こと:

【完了条件】
1. `dotnet test` (SensorService.Tests) 全緑
2. Unity batchmode コンパイル 0 エラー + EditMode テスト緑
3. E2E: Simulator(SCIP2.0 :10940) → SensorService(OSC/UDP :9100 `/hit`) → Unity プレイヤーの
   3プロセスが起動し、スクリプト投球が命中として登録される(ログ+スクリーンショット証拠)

【証拠】テスト実出力 / Unityビルドログ / E2Eログ / スクリーンショット
【禁止手段】テストskip・削除で緑化 / タイムアウト延長で隠す / ICD(10章)からの無断逸脱 / rm -rf の無確認実行

## 停止条件 (三段構え)
1. 品質ゲート達成: 上記完了条件 1–3 がすべて緑 → 成功停止
2. ハードストップ: 各ゲートの修正試行は5回まで。超過したら残課題として記録し停止
3. 頭打ち検出: 同じ修正の往復(A→B→A)や lessons.md の Attempted 再試行を検出したら停止しエスカレーション

## 現在地
- [x] 環境検出: Unity 6000.4.10f1 / .NET 8.0.423 / Python 3.14 / Node 24
- [x] Unity プロジェクト生成 (unity/StrikeOut, batchmode exit 0)
- [x] 骨格構築 (.NET sln / Contracts / config 6ファイル) — gate緑: build 0警告0エラー / smoke 2/2
- [x] SensorService 8モジュール (Workflow並列) — 全8完了。fan-in ゲート緑:
      **build 0エラー / テスト 312/312 合格** (2026-08-05)。残警告1件 (xUnit1031, RollingFileLoggerTests:189) はレビュー段で処理
- [x] E2E 前半 (2プロセス): Simulator(:10940) → SensorService — **10/10 投球検出**。
      SIM throw cell=0..8,-1 に対し SVC hit seq=0..9 cell=0..8,-1 が正確に対応 (証拠: scratchpad/e2e_sim.log, e2e_svc.log)
- [~] Unity 本体 (Workflow並列 wf_f1ea9c8c-2b0 実行中) — コード実装先行。**コンパイルゲートはブロック中**:
      Unity インストール破損 (PackageManager Server 欠落)。修復は要ユーザー操作 (UAC or ディスク確保 ~7.5GB / 現在空き2.2GB)
- [ ] E2E 統合 (実際に動かす)
- [ ] 敵対的レビュー → 修正 → 再ゲート
- [ ] コミット・最終報告

## Attempted (再試行禁止リスト)
(なし)

## Lessons learned
→ .parallel-flow/lessons.md を参照
