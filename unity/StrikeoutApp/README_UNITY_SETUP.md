# StrikeoutApp（Unity側）セットアップ手順

## このプロジェクトの現状

この `StrikeoutApp` フォルダは、**実行環境に Unity Editor が導入されていない**状態で用意された
「アーキテクチャ完全なスケルトン」です。Unity Editor を一度も起動せずに作成しているため、
`Library/`・`Temp/`・`.sln`・`.csproj`・自動生成される `ProjectSettings/` の各種アセットなど、
本来 Unity Editor が初回起動時に生成するファイル群は存在しません。含まれているのは以下のみです。

- `Assets/Scripts/**/*.cs` … ゲームロジック・OSC通信・較正・設定読込などの C# スクリプト一式
  （`UnityEngine` の型は使用していますが、Unity Editor 上でのコンパイル確認はできていません）
- `Assets/StreamingAssets/config/*.json` … `network.json` / `modes.json` / `calibration.json` の既定設定
  （`docs/10_canonical_decisions.md` の正典値と一致）
- `Packages/manifest.json` … 最小限のパッケージ依存定義
- `ProjectSettings/ProjectVersion.txt` … 対象エディタバージョンの宣言
- 本ファイル

`Assets/Scenes/`、Prefab、UI (Canvas) 要素、`ProjectSettings/` 配下のその他設定ファイル
（`GraphicsSettings.asset` 等）は**未作成**です。

## 初回セットアップ手順（ユーザー作業）

1. **Unity Hub で開く**
   Unity Hub に Unity **6000.4.10f1**（未導入なら Unity Hub からインストール）を追加し、
   「開く」からこの `StrikeoutApp` フォルダ（`Assets/` の親フォルダ）をプロジェクトとして選択します。
   初回オープン時に Unity が `Library/`・`Logs/`・`obj/` 等を自動生成し、
   `Packages/manifest.json` の依存パッケージを Package Manager が解決・必要に応じて更新します
   （記載バージョンは目安値のため、この時点で警告や自動アップデートが出ても問題ありません）。

2. **メインシーンの作成**
   `Assets/Scenes/Main.unity` を新規作成し、空の GameObject を1つ配置して
   `Assets/Scripts/Bootstrap.cs` をアタッチしてください。これが唯一のエントリポイントで、
   起動時に `ConfigLoaderDto` → `GameStateMachine` → `ModeManager`（5モード登録）→
   `OscUdpReceiver` → `AudioManager` の初期化を内部で行います。
   `Bootstrap.cs` および各 UI コントローラ（`AttractController` 等）は Prefab/UI 前提の
   `[SerializeField]` を多数持つため、実際の画面構築（Canvas・的オブジェクト・UI パネル等）は
   本スケルトンには含まれておらず、Inspector からの参照割り当てが別途必要です。

3. **URP（Universal Render Pipeline）の割当**
   URP を使用する場合は `Edit > Project Settings > Graphics` で URP Asset を作成・割当してください
   （`Packages/manifest.json` に `com.unity.render-pipelines.universal` を含めていますが、
   URP Asset 自体や `Assets/Settings/` 配下のパイプライン設定資産は未作成です）。

4. **Play して動作確認**
   `Assets/StreamingAssets/config/sensor.json` 相当の設定（`Strikeout.SensorService` 側の
   `src/Strikeout.SensorService/config/sensor.json`）は既定で `UseSimulatedSource: true` のため、
   実機 LiDAR・実機プロジェクターが無くても以下の手順で一連の動作を確認できます。

   - `Strikeout.SensorService`（`src/Strikeout.SensorService`）を `dotnet run` で起動する
     （シミュレータがダミーの投球シナリオを生成し、`127.0.0.1:9100` へ `/hit` `/heartbeat` を OSC 送出）。
   - Unity Editor で Main シーンを Play する。
   - Unity 側の OSC 受信コンポーネントが `127.0.0.1:9100` で待ち受け、`/hit` を受信してヒット処理・
     スコア反映が行われることを確認する。

## 既知の制限

- **実機 LiDAR（Hokuyo UST-10LX）・実機プロジェクター（EPSON EB-L630SU）での動作検証は未実施**です。
  ここで用意しているのはシミュレータソース（`SimulatedLidarSource`）による机上検証までです。
- Prefab・UI（Canvas、ボタン、的オブジェクトの見た目）は未作成のため、`[SerializeField]` 参照は
  Unity Editor 上で手動割り当てが必要です。
- `Assets/Scenes/Main.unity` は未作成です（上記手順2で新規作成してください）。
- `ProjectSettings/ProjectVersion.txt` のリビジョンハッシュ（`m_EditorVersionWithRevision` 末尾の
  括弧内）はプレースホルダです。実際に Unity Hub 6000.4.10f1 で開くと、Unity Editor が実リビジョンで
  上書きします。
- Unity と `Strikeout.SensorService` は**同一 Windows 機**での動作を前提としています
  （`GetTickCount64` による共通時計契約。`docs/10_canonical_decisions.md` 10.1参照）。別マシン間では
  時刻整合が取れないため動作しません。
- 較正（`Assets/StreamingAssets/config/calibration.json`）は既定で恒等ホモグラフィ（未較正）です。
  実壁面での較正ウィザード実行、または `CalibrationPoints` の手動設定が別途必要です。
