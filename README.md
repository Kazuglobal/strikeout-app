# 体験型ストラックアウト PJMコンテンツ — 実装

体験型デジタルコンテンツ施設向けインタラクティブ・プロジェクションマッピング「ストラックアウト」の実装。
仕様の正典は [`docs/10_canonical_decisions.md`](docs/10_canonical_decisions.md)（索引: [`docs/00_index.md`](docs/00_index.md)）。

**現状**: アーキテクチャ完全なスケルトン実装。実機LiDAR/プロジェクターは無い開発環境のため、
LiDAR入力はシミュレータ（`SimulatedLidarSource`）で代替し、パイプライン全体をEnd-to-Endで動作確認済み。

## 構成

```
src/Strikeout.Shared/            … .NET8 クラスライブラリ（HitEvent/OSC/Homography/Config契約）
src/Strikeout.SensorService/     … .NET8 コンソールアプリ（センサーサービス、プロセスA）
src/Strikeout.SensorService.Tests/ … xUnitテスト（133件）
unity/StrikeoutApp/              … Unity C#スクリプト一式（プロセスB。Editor未セットアップ、下記参照）
```

2プロセス疎結合アーキテクチャ（`docs/10_canonical_decisions.md` §10.1, `docs/04_software_architecture.md`）:
センサーサービス(A)が LiDAR 入力→検知→座標変換→OSC/UDP `127.0.0.1:9100` の `/hit`・`/heartbeat` を送信、
Unity側(B)がそれを受信してゲームロジック・演出を駆動する。逆方向コマンド(`/calib`,`/mode`,`/ping`)は `9101`。

## 前提条件

- **.NET 8 SDK**（本環境にインストール済み: `dotnet --version` → `8.0.422`）
- **Unity 6000.4.10f1**（Unity Hub 経由でインストール済みを確認。ただし本環境のインストールは
  Package Manager サーバーの実行ファイルが欠損しておりバッチモードでのプロジェクト生成に失敗したため、
  `unity/StrikeoutApp/` は Editor を介さずフォルダ構成とスクリプトのみで用意されている。
  実際に開く際は下記「Unity側」を参照）

## ビルド・テスト（SensorService / Shared）

```bash
cd strikeout
dotnet build Strikeout.sln     # 確認済み: 0 警告 / 0 エラー
dotnet test Strikeout.sln      # 確認済み: 133 件成功 / 133 件中
```

## 実行（SensorService、実機無しでシミュレータ動作確認済み）

```bash
dotnet run --project src/Strikeout.SensorService
```

既定設定（`src/Strikeout.SensorService/config/sensor.json` の `UseSimulatedSource: true`）では、
`SimulatedLidarSource` が3球分のデモ投球シナリオ（`Program.cs` の `BuildDemoScenarios()`）を生成し、
検知パイプライン（背景差分→クラスタリング→座標変換→3×3グリッド判定→セルデバウンス）を通した
`/hit` イベントをコンソールへ出力しつつ `127.0.0.1:9100` へ実際にOSC送信する。実行例:

```
Strikeout Sensor Service starting (simulated source: True).
  /hit,/heartbeat -> 127.0.0.1:9100
  /calib,/mode,/ping listening on 127.0.0.1:9101
[SensorState] Connecting
[SensorState] Streaming
[Hit] seq=1 cell=4 u=945 v=590 cluster=11 conf=0.95
[Hit] seq=2 cell=0 u=186 v=186 cluster=41 conf=0.92
```

（`cell=4` は3×3グリッド中央、`cell=0` は左上に正しく対応しており、パイプラインが座標変換込みで
End-to-Endに動作していることを確認済み。実機 UST-10LX へ切り替えるには `sensor.json` の
`UseSimulatedSource` を `false` にし、`network.json` の `Lidar.Host/Port` を現地の実IPへ設定する。）

## Unity側のセットアップ（要ユーザー作業・1回のみ）

本環境の Unity Editor インストールが不完全だったため、`unity/StrikeoutApp/` は Editor を一度も
起動せずに用意されている。**初回のみ** [`unity/StrikeoutApp/README_UNITY_SETUP.md`](unity/StrikeoutApp/README_UNITY_SETUP.md)
の手順（Unity Hub でフォルダを開く → `Assets/Scenes/Main.unity` 作成 → 空の GameObject に
`Bootstrap.cs` をアタッチ → URP Asset 割当）に従うこと。`Bootstrap.cs` が唯一のエントリポイントで、
起動時に設定読込・状態機械・5モード登録・OSC受信・音声初期化を内部で行う。

## 既知の制限

- **実機LiDAR/プロジェクターでの検証は未実施**。`Scip2LidarSource`（北陽UST-10LX向けSCIP2.0クライアント）は
  公開仕様に基づくベストエフォート実装であり、現地でのプロトタイプ検証
  （[`docs/12_sensor_prototype_plan.md`](docs/12_sensor_prototype_plan.md)、工程P3）での実機確認が必要。
- **Unity C#スクリプトはこの環境のUnity Editorでコンパイル確認されていない**。独立エージェントによる
  目視レビュー（OSC契約・ポート・時刻契約・検知/モードパラメータ・`IGameMode`実装・イベント購読の整合性）
  は実施済みで契約不整合は無し。実際のUnity Editorでのコンパイル・Play Modeでの動作確認は初回オープン時に
  ユーザー側で行うこと。
- **投影の有効表示矩形は暫定値**（1920×1200 フルパネル）。最終値は現地投影実測
  （`docs/10_canonical_decisions.md` §10.2, Q-09/C-4）で確定する。両プロセスの設定ファイルは
  暫定値で一致させてあるため、確定後は両方の `calibration.json` を同時に更新すること。
- Prefab・UI（Canvas）・的の見た目・音源/イラスト素材は未作成（`[SerializeField]` でUnity Editor側から
  割り当てる前提のスケルトンのみ）。

## 契約上重要な設計判断（詳細は `docs/10_canonical_decisions.md`）

- OSC `/hit`（9引数: seq, t_capture_ms, u, v, x_wall_mm, y_wall_mm, cell, cluster_size, confidence）・
  `/heartbeat`（3引数: seq, t_ms, sensor_state）はSensorService・Unity双方で独立実装だが同一ワイヤ形式。
- 時刻はプロセス間比較可能な「OS起動後ミリ秒」で統一（.NET側 `Environment.TickCount64`、
  Unity側 `kernel32.dll GetTickCount64` P/Invoke）。
- 検知はライトカーテン方式の前景抽出にROI＋クラスタ形状＋時間ゲートを用い、固定距離上限ゲート
  （旧設計の誤り、`docs/10_canonical_decisions.md` §10.7）は使用しない。
