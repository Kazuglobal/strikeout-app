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

## 未解決 P0 (コードで解決できない事項 — docs/10 §10.10)
Q-01/02/03/05/25/26/27/28 は発注者合意・現地実測が必要。本実装はこれらを設定値(config/)として
外部化し、合意後に値だけ差し替えられる構造にする。
