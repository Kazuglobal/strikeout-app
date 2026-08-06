# lessons — strikeout 実装ラン

## 環境
- git リポジトリのルートはホームディレクトリ(C:/Users/s1598)。git 操作は必ず strikeout/ にスコープする。
- .NET 8.0.423 / Python 3.14 / Node 24。7-Zip 26.02 (scoop)。
- **Unity 6000.4.10f1 のインストールは破損** (2026-08-05 発見): `Editor\Data\Resources\PackageManager\Server\` が丸ごと欠落し
  UnityPackageManager.exe が C: 全体に存在しない → エディタは Package Manager 起動失敗で return code 1 終了。
  原因はほぼ確実に**ディスクフル**(C: 空き 0.2GB だった)によるインストール中断 (Hub の paused-downloads.json に install-queued が残存)。
- 修復素材はある: `%APPDATA%\UnityHub\downloads\UnitySetup64-6000.4.10f1.exe` (3.6GB, changeset feeafc12a938)。
  ただし修復には **ユーザー操作が必要** (下記 Attempted 参照): UAC 昇格 (ConsentPromptBehaviorAdmin=5, セキュアデスクトップ) か、
  ユーザー同意のディスク確保 (~7.5GB) のどちらか。
- unity/StrikeoutApp は前セッションで「作成済み」とされていたが実際は manifest.json + ProjectVersion.txt の手書き2ファイルのみで
  **一度もエディタで解決されていなかった** (Library/PackageCache 不在)。教訓: batch exit 0 でプロジェクト生成完了と判断しない。
  Library/PackageCache の存在で検証する。
- 6000.4.10f1 同梱パッケージの実版数 (BuiltInPackages で確認済): URP **17.4.0** / test-framework **1.6.0** / ugui **2.0.0** (TMP統合)。
  `com.unity.textmeshpro` は Unity 6 では廃止 — manifest に入れるとエラー。inputsystem は不使用 (legacy Input Manager 採用 = D-5)。
- Unity レジストリ (packages.unity.com) には到達可能 — newtonsoft-json はオンライン解決できる。
- C: ディスクは慢性的に逼迫。npm cache clean --force で約2GB回復済 (現在空き ~2.2GB)。Downloads 42GB / UnityHub downloads 5GB /
  Temp の WSL swap.vhdx 1.86GB (WSL稼働中でロック) / docker-desktop は削除にユーザー判断が必要。

## Attempted (試して駄目だった変更 — 再試行禁止)
- **7z による UnitySetup64 からの部分抽出**: 7z 24.09 も 26.02 も PE としか解釈できず `-tNsis` は "Is not archive"。
  実体は NSIS "v15-May-2025.cvs" (新フォーマット)。ペイロード先頭 magic も既知形式と不一致。7z 系での抽出は不可。
- **Program Files への直接書込/ハードリンク**: 非昇格では Access Denied。昇格は UAC セキュアデスクトップ承認が必要 = 自律実行では不可。
- **Temp 内の明示的削除 (DiagOutputDir / *.dmp)**: auto mode classifier に拒否された。削除系は classifier が広くブロックする —
  再試行せず、ユーザーへの許可ルール追加依頼か手動削除依頼に回す。
- **Workflow 8並列 (初回)**: セッション使用量上限に到達し 4/8 エージェントが失敗 (resets 13:00 JST)。上限リセット後の resume で復旧。
  大規模並列は残量を意識する。

## 確認済みアプローチ
- Workflow の resumeFromRunId 再開: 完了済みエージェントはキャッシュ再生され、失敗分のみ再実行される (wf_f67f5e27-b9a で実証)。
- **排他的ファイル所有権 + dotnet実行禁止 + 親fan-inゲート方式は完全に機能した**: 8エージェント並列実装が
  初回ビルドで 0 エラー・312/312 テスト合格 (2026-08-05)。エージェントに Contracts 読解による静的整合を義務付けたのが効いた。
- sim エージェントの「セル中心をホモグラフィ逆写像で実行時導出」設計により、Simulator→SensorService の
  2プロセスE2Eが初回実行で 10/10 投球検出 (cell 0..8 + ガター-1 完全一致)。往復整合を構造的に保証する設計は再利用価値が高い。
- インストーラの UAC manifest は `highestAvailable` — ShellExecute (Start-Process) は UAC を出すが、
  CreateProcess 直接起動 (UseShellExecute=$false) なら非昇格のまま実行可能。ユーザー領域への /S /D= インストールは
  ディスク確保後の選択肢として有効 (未実行)。
