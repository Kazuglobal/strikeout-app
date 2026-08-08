# implementation-notes — strikeout 実装

## Assumptions (前提)
- A1: 物理 UST-10LX は本開発機に存在しない → **SCIP2.0 シミュレータ**(src/Simulator)で代替検証する。
  現地実機検証(docs/12 の P3/V1–V10)は本実装の後工程であり、本ランのE2Eは「ソフトウェア成立性」の証明。
- A2: E2E はプロジェクタなし・ウィンドウモードで実施。レイテンシ受入(中央値<100ms/95%ile<130ms)は
  シミュレーション環境の参考測定値として HUD/ログに出すが、TC-LT-01 の正式合否は現地実測(Q-27)による。
- A3: 開発ビルドは Mono スクリプティングバックエンド(高速ビルド)。納品時 IL2CPP(docs/04 §4.1)は別途。
- A4: 設定ファイルの読込は「C:\ProgramData\StrikeOutPJM\config\ があれば優先、無ければ同梱既定(リポジトリ config/ / StreamingAssets)」のフォールバック。開発機の ProgramData を汚さない。

## Deviations (仕様からの逸脱と理由)
- D-1: OSC ライブラリ(OscCore/Rug.Osc, docs/04 §4.7) → **自前の最小 OSC 1.0 コーデック**を両プロセスに実装。
  理由: オフライン配布の依存最小化・localhost 限定の単純用途。ICD(10章 §10.1)の型 i/h/f/s のみ対応。
- D-2: Unity 側 modes.yaml 読込は YamlDotNet → **固定スキーマ向け最小 YAML パーサ**。
  理由: Unity への NuGet 導入を回避。スキーマは docs/04 §4.5 modes.yaml に固定。
- D-3: Unity の JSON 読込に com.unity.nuget.newtonsoft-json (UPM) を使用(JsonUtility はネスト辞書不可のため)。
- D-4: E2E 用テストフック `STRIKEOUT_AUTOPLAY`(環境変数)を追加: ModeSelect で自動的に基本モードを開始。
  本番キオスク動作には影響しない(未設定時は無効)。

## Deviations (実装中の逸脱ログ — 随時追記)
- D-5 (2026-08-05): Unity 入力は com.unity.inputsystem を使わず **legacy Input Manager (UnityEngine.Input)** を採用。
  理由: スタッフキー操作程度の要件に対しレジストリ依存とパッケージ解決リスクを削減。
- D-6 (2026-08-05): unity/StrikeoutApp の Packages/manifest.json をエディタ同梱の実版数で再作成
  (URP 17.4.0 / test-framework 1.6.0 / ugui 2.0.0 / com.unity.nuget.newtonsoft-json 3.2.1 / 必要モジュール群)。
  旧 manifest の com.unity.textmeshpro (Unity 6 で廃止) と inputsystem を削除。asmdef 3枚 (Runtime/Editor/Tests.EditMode) は親所有で作成済み。
- **ブロッカー (2026-08-05)**: Unity 6000.4.10f1 の実体インストールが破損 (PackageManager Server 欠落 = ディスクフル中断が原因)。
  修復にはユーザー操作 (UAC でインストーラ再実行 or ~7.5GB のディスク確保) が必要。
  → Unity の**コンパイル/テストゲートは修復後に延期**し、Unity 側 C# コードの実装は先行して進める (ゲート順序の逸脱)。

- D-7 (2026-08-05, Domain モジュール): docs/05 §5.5 のスコア式で round が明記されていない箇所
  (M2 hitScore / M4 hitScore / M5 tileScore) は M1/M3 と同じ**四捨五入 (AwayFromZero)** に統一。
  M2 の ballBonus は式どおり難易度倍率**非適用** (allClearBonus のみ倍率適用)。
- D-8 (2026-08-05, Domain モジュール): コンボ規則の解釈 — MissWall=解除 / HitDead=中立
  (解除も延長もしない。§5.4.4 の「ミス」は場内空振りを指し HIT_DEAD は別種別のため) /
  MissOut・Debounced=無影響。コンボ窓は「2.0s **以内**」= 差 2000ms ちょうどは継続、2001ms で新チェーン。
  同一走査キャップは t_capture_ms の同値で判定 (走査確定時刻は同一走査で共通、ICD §10.1)。
- D-9 (2026-08-05, Domain モジュール): Judge のクールダウン基準は仕様どおり t_capture_ms。
  t_capture_ms<=0 の不正イベントのみ nowMs (受信時刻) で代用。契約外 cell 値 (>= グリッド的数) は
  cell=-1 と同じ MISS 系へ防御的にフォールバック。Judge は純関数で LastHitMs/状態を変更しない
  (MarkHit/SetState はモードロジック側の責務)。

- D-10 (2026-08-05, 親): 前セッション (2026-07-02) の未追跡レガシー実装 33 ファイルが
  `unity/StrikeoutApp/Assets/Scripts/` に残存していた (namespace `Strikeout.*` = 小文字 o、
  今回の `StrikeOut.*` とは別物・git 未追跡・一度もコンパイルされていない)。
  Unity コンパイルゲートを巻き込み失敗させるリスクがあるため、**削除せず**
  `unity/_legacy_20260702_scripts/` へ**移動**して Assets ツリーから外した (完全に可逆・33ファイル保全)。
  取捨の最終判断はユーザーに委ねる。`Assets/StreamingAssets/config/` (旧レイアウト 3 ファイル) は
  コンパイル対象外のため据え置き (新実装は StreamingAssets/StrikeOut/ を使用)。
- D-11 (2026-08-05, 親): asmdef に `UnityEngine.UI` 参照を追加 (Runtime / Tests.EditMode 両方)。
  view モジュールが Image/CanvasScaler/MaskableGraphic を使うため必須 (エージェント報告のコンパイルブロッカ)。
  Core/IServices.cs の ICommandSender コメントを正典アドレス (/mode, /bg/relearn) へ修正。

## 敵対的レビュー結果 (2026-08-05) → docs/98_implementation_review.md
30 件指摘 → **CONFIRMED 27 / PLAUSIBLE 2 / REFUTED 1**。

**修正済み (再ゲート緑: build 0エラー / test 318件合格 / E2E exit 0)**:
- [high] Ctrl+C で QT が送られずセンサーを掴んだまま終了する
  → ScipClient の受信ループ CTS を connect の ct から切り離し、ReleaseAsync が生きたストリームで QT を送れるようにした。
  **これは「既存環境を元のまま返す」RFP 要件に直結する欠陥だった。**
- [high] /hit の u/v が ICD 値域 (0-1919 / 0-1199) 外で送出され得る → 送出直前にクランプ + 回帰テスト追加。
- [high] /bg/relearn を OSC 受信スレッドから呼び、非スレッドセーフな検出器の状態を壊す
  → 要求をキューし走査スレッドで適用する方式に変更。
- [high] /calib/start が homography だけ更新し activeRegionPx が古いまま
  → HitEmitter.SetActiveRegion を追加し同時更新 + 回帰テスト追加。

**第2次修正 (2026-08-08, コミット 81d9593 / 9ab0b54 / 752c148。再ゲート緑: build 0エラー /
test 342件合格 / E2E exit 0 全7項目)**:
- [critical] 無データ・ウォッチドッグを実装 (既定 1000ms = 40走査周期。全ブロック読取を WaitAsync で包み
  Error→バックオフ→再接続へ。ハンドシェイク中も対象。ブロック行数上限 512 も追加)。
- [critical/high] **calibration.json を壁面フレーム規約から再導出** (H=[[320,0,960],[0,−320,1140],[0,0,1]]、
  h[1][1] は必ず負、参照点は厳密整合・実残差 ~0.01px)。Simulator/e2e-config/StreamingAssets の複製 3 箇所へ追随。
  **トートロジー対策**: CalibrationDriftTests (h符号・実残差<8px・複製ドリフト・投球座標の物理方向) +
  run_e2e.ps1 に H 非依存の物理方向アサーション 3 件 (上下反転・左右反転・原点ズレ検出) を追加。
- [high] 時間方向ゲート (PresenceGate) を実装 — 観測連鎖 ≤60ms を 1 エピソードとし、エピソード開始が
  最終受理以前なら再送出を抑止。静止物 2 秒間で送出 1 発 (従来 ~13 発)。ボール契約は無変更。
- [high] 背景モデルの無反射ビーム自己回復 (連続 40 フレーム ±100mm 安定で新背景に採用)。
- [medium] Confidence を半径基準 (Ideal 15mm / Tol 60mm、単点は中立 0.5) に修正 — 球>手>腕の順に復元。
- [low/medium] デバウンス境界を docs/03「未満」に統一 (150ms ちょうどは受理、Unity 側 Judge と同一)。
  Relearn がステップ範囲ラッチから回復するよう修正。updateRate 許容域を [0,1) に統一。

**未修正 (要判断・スコープ外として残置)**: docs/98 参照。
- [medium] ME (強度付き測距) / q ゲート未実装 — ScipCodec に ME が無く q 経路が存在しない。現地 P3 実測後の導入事項。
- [medium] セル帰属方式の仕様裁定 (docs/03 の gap-free セル内包 vs 実装の半径方式) — Unity 側 Judge との
  組み合わせで現実装は自己整合しており、変更には両プロセスの協調再設計が必要。発注者/仕様の裁定待ち。
- [medium] 同一走査・同一セル複数クラスタの「dr 最大採用」(docs/03 §3.3.7) — 現在は先着採用。
- [low] MD 走査範囲が 0..1080 固定 (正典 scan_range 180..900) — 設定スキーマ追加が必要。
- [medium] Δr_min が正典 60mm でなく offsetFromWallMm(50) 流用 — 設定スキーマ (dr_min_mm) 追加が必要。
- [medium] sensor.json hit.* サブキー欠落が既定値 0 に化ける — サブキー存在検査の拡張が必要。

## 未解決 P0 (コードで解決できない事項 — docs/10 §10.10)
Q-01/02/03/05/25/26/27/28 は発注者合意・現地実測が必要。本実装はこれらを設定値(config/)として
外部化し、合意後に値だけ差し替えられる構造にする。
