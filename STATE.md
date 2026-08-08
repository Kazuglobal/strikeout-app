# STATE — strikeout 全実装ループ

## 目的地 (VISION / 完了条件)
docs/ の仕様(正典=docs/10_canonical_decisions.md)に基づき、以下が**このマシンで実際に動く**こと:

【完了条件】
1. `dotnet test` (SensorService.Tests) 全緑 → ✅ **達成 (312/312)**
2. Unity batchmode コンパイル 0 エラー + EditMode テスト緑 → ⛔ **ブロック中 (Unity 破損)**
3. E2E: Simulator(SCIP2.0 :10940) → SensorService(OSC/UDP :9100 `/hit`) → Unity プレイヤーの
   3プロセスが起動し、スクリプト投球が命中として登録される(ログ+スクリーンショット証拠)
   → ⚠️ **2/3 プロセスは達成** (Simulator→SensorService が 10/10 検出)。Unity 区間は 2 に従属

【証拠】テスト実出力 / Unityビルドログ / E2Eログ / スクリーンショット
【禁止手段】テストskip・削除で緑化 / タイムアウト延長で隠す / ICD(10章)からの無断逸脱 / rm -rf の無確認実行

## 停止条件 (三段構え)
1. 品質ゲート達成: 上記完了条件 1–3 がすべて緑 → 成功停止
2. ハードストップ: 各ゲートの修正試行は5回まで。超過したら残課題として記録し停止
3. 頭打ち検出: 同じ修正の往復(A→B→A)や lessons.md の Attempted 再試行を検出したら停止しエスカレーション

## 現在地
- [x] 環境検出: Unity 6000.4.10f1 / .NET 8.0.423 / Python 3.14 / Node 24
- [x] Unity プロジェクト生成 (unity/StrikeoutApp)
- [x] 骨格構築 (.NET sln / Contracts / config 6ファイル) — gate緑
- [x] SensorService 8モジュール (Workflow並列) — **build 0エラー / テスト 312/312 合格**
- [x] Unity 本体 — 全モジュール実装完了 (Core/Net/Config/Domain/View/Modes/App/Editor)。
      **コンパイル未検証** (下記ブロッカー)
- [x] E2E 前半 (2プロセス): `tools/run_e2e.ps1 -SkipUnity` が **exit 0 / 全7アサーション合格**
      (投球10件・検出10件・9セル網羅・ガター検出 + 物理方向3件 = トートロジー対策済み)
- [ ] E2E 後半 (Unity 込み3プロセス) — Unity 修復後に `tools/run_e2e.ps1` で実行
- [x] 敵対的レビュー → 修正 → 再ゲート: 30件指摘 / 27件 CONFIRMED (docs/98)。
      **修正済み 13件** (critical 3: QT未送出・ウォッチドッグ欠如・較正上下反転含む)。
      再ゲート緑: **test 342件合格 / E2E exit 0**。残 6 件は仕様裁定・現地実測待ちとして
      implementation-notes.md に残置理由つきで記録
- [x] コミット (a955e46 以降 9 コミット)

## ⛔ ブロッカー: Unity インストール破損 (要ユーザー操作)
`C:\Program Files\Unity\Hub\Editor\6000.4.10f1\Editor\Data\Resources\PackageManager\Server\`
が丸ごと欠落し `UnityPackageManager.exe` が存在しない → エディタはパッケージ解決に失敗し exit 1。
原因はほぼ確実にディスクフル (発見時 C: 空き 0.2GB) によるインストール中断。

**修復方法 (どちらか)**:
1. `C:\Users\s1598\AppData\Roaming\UnityHub\downloads\UnitySetup64-6000.4.10f1.exe` を実行し
   既定パス (`C:\Program Files\Unity\Hub\Editor\6000.4.10f1`) へ上書きインストール (UAC 承認が必要)
2. C: を 8GB 程度空ければ、非昇格でのユーザー領域インストールを自動実行できる
   (候補: Downloads 42GB / UnityHub downloads 5GB / WSL swap.vhdx)

**修復後の手順**:
```powershell
cd C:\Users\s1598\strikeout
pwsh -File tools/run_e2e.ps1        # Unity ビルド → 3プロセス E2E まで一括
```

## Attempted (再試行禁止リスト)
→ .parallel-flow/lessons.md を参照 (7z によるインストーラ抽出 / 非昇格の Program Files 書込 /
  Temp 削除による空き確保 は全て失敗済み)

## Lessons learned
→ .parallel-flow/lessons.md を参照
