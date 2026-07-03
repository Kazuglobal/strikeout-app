# 4. ソフトウェアアーキテクチャ

本章は確定アーキテクチャ決定 D2（Unity 採用）・D3（2プロセス疎結合）・D5（アプリ内較正）・D6（非機能）を実装可能な粒度へ具体化する。RFP 4「基本仕様」「複数人同時プレイ」「5ゲームモード」「既存 PC へ DVD インストール」「操作マニュアルでスタッフが操作可能」を満たす構造を定義し、既存システム非改変（D4）を全レイヤで担保する。

プロセス間契約（HitEvent／OSC・使用ポート・検知パラメータ）は複数章で参照されるため、本章は**正典（Single Source of Truth）を明示的に外部化**する。すなわち、命中イベント（HitEvent）のスキーマは第3章「センサー技術設計」§3.3.1 を正典とし、使用 IP/ポートは `network.json` を正典、検知パラメータは第3章 §3.9 を正典、ゲームモード既定値は第5章のモード表（`modes.yaml`）を正典とする。本章内の該当記述はいずれも**それらの再掲・参照**であり、値を独自定義しない。

---

## 4.1 エンジン選定

### 4.1.1 選定結論

**採用: Unity（C# / URP / Windows スタンドアロン IL2CPP ビルド）。**
理由の要約:

1. **5モードの状態管理・スコア・UI・演出・音声を単一ランタイムで統合できる**（RFP 4 の全モード + イラスト出現モードの多的リビール演出）。
2. **C# で UDP/OSC 受信が容易**であり、D3 のセンサーサービスと疎結合しやすい。将来のネイティブプラグイン統合（P/Invoke）にも対応（フォールバック）。
3. **オフライン単体実行ファイルを生成でき、DVD 配布・キオスク自動起動に適合**（RFP 納品物 (1)）。外部ランタイム依存を IL2CPP + 同梱 DLL で最小化。
4. **技術者の確保・保守情報が豊富**で、検収後の初期サポート期間（RFP 保守）および将来改修の引継ぎが容易。

【前提】既存 PC（OMEN 16-wf0022TX 級, RTX40 級 GPU）で URP + WUXGA 出力（PJ は 1920×1200）は 60fps 描画に十分な余力がある。実 GPU/VRAM/RAM は【要確認】。

### 4.1.2 比較表

| 評価軸 | Unity (C#/URP) ★採用 | openFrameworks (C++) | TouchDesigner | Godot 4 (C#/GDScript) | Unreal 5 |
|---|---|---|---|---|---|
| 開発速度 | ◎ エディタ/Prefab/Inspector で高速 | △ 低レベル、GUI/UI 自作 | ◎ ノードで超高速試作 | ○ 軽量だが実績少 | △ 重厚・過剰 |
| 演出（Particle/Shader） | ◎ Shuriken/VFX Graph/Shader Graph/Timeline | ○ 自由だが自作多 | ◎ ライブビジュアル得意 | △ 機能は基本のみ | ◎ 最高品質だが過剰 |
| 音声（同時多重・ミキサ） | ◎ AudioSource/AudioMixer 内蔵 | △ 自前実装/外部ライブラリ | ○ CHOP で可 | ○ 基本のみ | ◎ 高機能 |
| Windows 配布（オフライン） | ◎ 単体 exe + data、IL2CPP | ◎ 単体 exe | △ TouchPlayer 必要・有償版 | ◎ 単体 exe | ○ 大容量 |
| センサー統合（OSC/UDP・native） | ◎ C# ソケット容易 + P/Invoke | ◎ urg_library(C++) 直結容易 | ○ OSC/TCP ノード、C++ は不可 | ○ 可能だが情報少 | ○ 可能 |
| 保守性（人材・情報・引継） | ◎ 情報量最大・人材豊富 | △ 専門性高 | △ 特殊スキル要 | ○ 拡大中 | △ 学習コスト高 |
| ライセンス | ○ Personal/Pro。閾値条件【要確認】 | ◎ MIT 無償 | △ 商用 Pro 有償/非商用は制限 | ◎ MIT 無償 | ○ ロイヤリティ条件あり |

【要確認】Unity ライセンス区分（Personal 無償枠の売上/資金調達閾値、施設・受注者の該当区分）は契約前に確定する。無償化を最優先する場合の代替は Godot（MIT）または openFrameworks（MIT）で、いずれも本章のプロセス分離アーキテクチャ（D3）をそのまま踏襲可能。

【リスク】TouchDesigner は多的リビール等の意匠試作は速いが、スコア/セッション/永続化/複数モード遷移といったゲームロジック保守が弱く、施設スタッフ運用向けのビルド配布（有償 TouchPlayer）にも制約があるため本件では非推奨。

---

## 4.2 プロセス構成（D3: 2プロセス疎結合）

### 4.2.1 全体プロセス図

```
        ┌───────────────────────────────────────────────────────────────┐
        │                       既存PC (Windows)                          │
        │                                                                 │
        │  ┌──────────────────────────┐        ┌────────────────────────┐ │
        │  │ (A) SensorService.exe     │  OSC   │ (B) StrikeOut.exe(Unity)│ │
 UST-10LX│  │  .NET8 コンソール/常駐    │ /UDP   │  URP スタンドアロン      │ │
  2D LiDAR├─▶│  ┌────────────────────┐  │localhost│ ┌────────────────────┐ │ │
 100BASE-TX│ │  │SensorIO(SCIP2.0)   │  │ 127.0.0.1│ │OscRx → EventBus    │ │ │
 SCIP2.0  │  │  │Detection(BG差分)   │  │/hit→:9100│ │ModeStateMachine    │ │ │
          │  │  │Cluster/Transform   │──┼────────┼─▶│Scoring/Session     │ │ │
          │  │  │HitEmit(cellデバウンス)│ │        ││ │Render/VFX/Audio    │ │ │
          │  │  │OscTx :9101(受信)   │  │◀───────┼──│OscTx(cmd)→:9101    │ │ │
          │  │  └────────────────────┘  │ /cmd/* ││ └────────────────────┘ │ │
          │  └──────────────────────────┘        └──────────┬────────────┘ │
          │                                          HDMI→HDbaseT(既存) │      │
          └────────────────────────────────────────────────┼────────────────┘
                                                            ▼
                                             EPSON EB-L630SU → 壁面投影
```

- 疎結合の狙い: センサー I/O のブロッキング・再接続・スキャン揺らぎを (B) の描画スレッド/フレームレートから完全に隔離し、D6（<100ms、切断自動復旧、長時間連続運転）を安定確保する。
- 障害分離: (A) が再起動しても (B) はアトラクトに退避（後述 4.4）。(B) 更新時に (A) を停止不要。

【要確認】D4: 既存 PJM ソフトが同一 UST-10LX を占有する場合、(A) は同センサーへ**同時 TCP 接続不可**の可能性がある。運用は「同時稼働コンテンツは1つ」を基本前提とし、切替時に (A) がセンサーを開放/占有する手順（後述の運用UI `/cmd/sensor`）を提供する。なお D1 のライトカーテン走査面を本件用に配置し直すと既存 PJM の検知幾何/較正へ影響する恐れがあり（既存無影響に抵触）、逆に既存位置固定では壁平行面が張れない可能性がある。この幾何的両立可否は §8.2 の P0 確認事項（既存 PJM のセンサー使用平面・取付位置・再配置可否）に紐付き、第7章リスク登録簿へ登録する。

### 4.2.2 OSC/UDP メッセージスキーマ（正典参照）

トランスポート: OSC 1.0 over UDP、`127.0.0.1`。既存ネットワークへパケットを出さない（D4 準拠、外部 NIC を使わずループバック限定）。**使用ポートは `network.json` を単一の正典**とし、本表・図・全設定ファイルはこれを参照する（D4「使用 IP/ポート文書化」＝納品物 DLV-8／付録 A15 に集約）。

**使用ポート一覧（正典 = network.json）**

| 用途 | 方向 | バインド | ポート | 備考 |
|---|---|---|---|---|
| 命中/心拍/較正/状態 | (A)→(B) | 127.0.0.1 | **UDP 9100** | Unity 受信 |
| モード/較正/センサ制御 | (B)→(A) | 127.0.0.1 | **UDP 9101** | サービス受信 |

【前提】第2章・第6章（配置/運用）も同一の 9100/9101 を参照する。非衝突検証（既存が同ポートを未使用であること）は §6 の統合検証（P3）で `network.json` の値を基準に実施する。

数値は OSC 標準の `int32(i)/float32(f)/int64(h)/string(s)` を使用。時刻は両プロセスで比較可能な Windows `GetTickCount64` 相当のOS起動後ミリ秒（`int64`）を使用する（第10章 §10.1）。

| アドレス | 方向 | 引数（型: 名前 順序固定） | 送出頻度 | 説明 |
|---|---|---|---|---|
| `/hit` | A→B | `i:seq` `h:t_capture_ms` `i:u` `i:v` `i:x_wall_mm` `i:y_wall_mm` `i:cell` `i:cluster_size` `f:confidence` | イベント発火時 | 命中検知。**正典 = 第10章 §10.1**。u,v は丸め済み投影ピクセル（0..1919 / 0..1199）。壁座標はログ/精度分析用。cell=3x3:0..8 / 5x5:0..24 / −1=枠外。Unityはサービス確定cellを使用する。playerIdは持たない。 |
| `/hit/raw` | A→B | `i:seq` `f:r` `f:theta` | 診断時のみ | 生極座標（デバッグ/再較正検証用、通常無効） |
| `/heartbeat` | A→B | `i:seq` `h:t_ms` `i:sensor_state` | **1Hz** | 第10章 §10.1 の死活契約。sensor_state=0 Disconnected / 1 Connecting / 2 Streaming / 3 Error。途絶で (B) は切断遷移。scan_hz・CPU等は `/status` またはログへ出し、heartbeat ABIへ追加しない。 |
| `/calib/ack` | A→B | `i:point_index` `f:r` `f:theta` `i:ok` | 較正操作時 | 基準点の LiDAR 取得結果を (B) の較正ウィザードへ返す |
| `/calib/result` | A→B | `i:ok` `f:rms_px` | 較正確定時 | 変換行列適用結果（残差 RMS[px]） |
| `/status` | A→B | `s:json` | 起動/変化時 | 版数・IP/ポート・BG学習状態などを JSON 文字列で通知 |
| `/cmd/mode` | B→A | `i:mode_id` `i:target_count` `s:layout_id` | モード開始時 | 検知感度プロファイル切替＋**cell 算出用の現行レイアウト通知**（"3x3"/"5x5"。高密度時はクラスタ分離閾値を厳格化） |
| `/cmd/calib/start` | B→A | `i:point_count` | 較正開始 | 較正モードへ遷移し、次点取得待ちにする |
| `/cmd/calib/capture` | B→A | `i:point_index` | 各基準点で | その瞬間の点群から基準点座標を確定させる |
| `/cmd/bg/relearn` | B→A | `i:frames` | 運用UI/自動 | 背景（壁面/環境）差分の再学習を指示 |
| `/cmd/sensor` | B→A | `i:action` | 切替運用時 | 0=Release(TCP開放)/1=Acquire/2=Restart。D4 排他運用対応 |
| `/cmd/ping` | B→A | `h:t_ms` | 1Hz | RTT 計測・疎通確認 |

【設計注記: 座標系とセル帰属】`cell` を命中帰属の権威値とし、(A) が u,v と共有 `targets.json` から算出する。3×3は0..8、5×5は0..24、どの判定領域にも属さなければ−1とする。(B) は座標からcellを再計算せず、受信cellに対して live な `TargetState`（Highlighted/Disabled）のみ検証する。これによりプロセス間の丸め差による帰属不一致を防ぐ。

**信頼性設計（UDP前提）**

- `/hit` は `seq` 単調増加。(B) 側で重複および直近受理seq以下のイベントを破棄し、欠番はロギングのみとする。UDP再送・並べ替え待ちは行わない（低レイテンシ優先）。送出側 (A) の**セル単位デバウンス窓150ms**で同一セルの多重発火を吸収する。プレイヤー識別は行わない。
- `/heartbeat` 途絶 `> 1500ms`（既定, `network.json`）で (B) は `SensorLost` 遷移（切断検知 ≤ 1.5s = NFR-R1）。
- 全メッセージは localhost 限定のためロス率は極小だが、命中の取りこぼしゼロを厳格化する場合はフォールバック（4.2.4 単一プロセス）を選択。

### 4.2.3 レイテンシ収支（D6: 命中→視覚反映 <100ms）

本表は**マスターのレイテンシ予算表（第3章 §3.5）の再掲**であり、各段値・センサ位相（平均 12.5 / 最悪 25ms）は全章同一定義。合否統計量は**「中央値 < 100ms かつ 95%ile < 130ms」**（第7章 TC-LT-01／付録 A9 と同定義。最悪値は下記PJ遅延に依存し得るため、最終ラインは §8.2 Q-03 で発注者合意）。

| 区間 | 典型 | 最悪 | 根拠/式 |
|---|---|---|---|
| センサー走査待ち | 12.5 | 25 | スキャン周期 25ms(40Hz) の 0〜1 周期。平均=周期/2（全章統一値） |
| 検知処理（BG差分+クラスタ+変換+cell算出） | 3 | 5 | 270°/0.25°=1081点/走査の軽量処理【要確認: 実測】 |
| OSC/UDP localhost | <1 | 1 | ループバック |
| Unity 受信→次フレーム反映 | 8 | 17 | 60fps=16.7ms/フレーム、0.5〜1 フレーム |
| GPU 描画→PJ 表示 | 32 | 83 | 描画1〜2フレーム(16〜33) + **PJ 入力遅延(16〜50ms)**【要確認: EPSON 実測】 |
| **視覚反映 合計** | **約 57 ms** | **約 130 ms** | 中央値は要件 <100ms を満たす。最悪はPJ入力遅延律速で 95%ile ≒ 130ms ライン |
| （参考）音声反映 | +20〜40 ms | +40 ms | AudioMixer/デバイスバッファ。視覚と別経路 |

【要確認・P0/P1】EB-L630SU は業務/設置用 3LCD 機であり「低遅延/ゲームモード」が無い可能性がある。**実入力遅延と低遅延モードの有無を P2/P3 で最優先実測**する（§8.2 に独立確認項目として追加、第7章にレイテンシ律速リスクとして登録）。

【リスク】PJ入力遅延が実測50ms級の場合、95%ile上限への余裕がない。効果音先行、重い映像処理の無効化は行うが、P1/Q-03の事前合意値を満たさなければM2/P7でNo-Goとする。要件変更は別契約・独立再試験とする。

### 4.2.4 代替: 単一プロセス統合案（ネイティブプラグイン）とフォールバック方針

| 項目 | 2プロセス（採用） | 単一プロセス（native plugin） |
|---|---|---|
| センサー読取 | 別 exe (.NET8) | Unity ネイティブプラグイン(C++ urg_library) or C# スレッド |
| 命中取りこぼし | UDP 依存（localhost で極小） | プロセス内キューで理論上ゼロ |
| 障害分離 | ◎ 片方再起動可 | △ センサー例外がゲーム落ちに波及し得る |
| 開発/デバッグ | ◎ 独立実行・ログ分離 | △ Unity 常駐が必要 |
| 配布 | 2 exe を同梱起動 | 1 exe |

**フォールバック方針**: まず 2プロセス案で実装。現地検証で (i) 命中取りこぼしが許容外、(ii) OSC 経路が施設ポリシーで不可、のいずれかが判明した場合に限り、センサーサービスを Unity 内スレッド（C# SCIP2.0 クライアント）へ取り込む単一プロセス案へ切替える。**インタフェース境界（4.6 の `HitEvent`（正典スキーマ）と `EventBus`）を両案で共通化**し、切替コストを局所化する。

---

## 4.3 モジュール／レイヤ分割

コーディング方針（多数の小さなファイル・高凝集低結合・不変データ指向）に従い、各モジュールは単一責務・不変イベント（`record`）駆動・依存は下位方向のみとする。擬似型定義は言語非依存の擬似 C#。

### 4.3.1 センサーサービス側 (A)

```
SensorService/
  SensorIO/        SCIP2.0 送受信・再接続
  Detection/       背景差分・ノイズ除去
  Clustering/      点群クラスタリング
  Transform/       極座標→壁面→投影ピクセル
  HitEmit/         cell算出・セル単位デバウンス・OSC送出
  Diag/            ロギング・自己診断
  Config/          設定読込・ホットリロード
```

- **SensorIO**: UST-10LX を Ethernet/SCIP2.0 で接続、`MD`/`GD` 連続取得、切断検知と指数バックオフ再接続（`network.json` の `reconnectBackoffMs`）。
  `interface ISensorSource { event Action<ScanFrame> OnScan; SensorState State; Task ConnectAsync(); Task ReleaseAsync(); }`
  `record ScanFrame(long tMs, int startStep, int endStep, ushort[] distanceMm);`
- **Detection**: 学習済み背景距離プロファイルとの差分で「手前に現れた点」を抽出。
  `interface IForegroundDetector { ForegroundPoints Extract(ScanFrame f); void Relearn(int frames); }`
  `record ForegroundPoints(long tMs, PolarPoint[] pts); record struct PolarPoint(float r, float theta);`
- **Clustering**: 近接点を DBSCAN 風にまとめ、各クラスタの重心・点数・広がりを算出（複数ボール = 複数クラスタ）。最小点数は**距離依存（近域 2 点／遠域 1 点、正典＝第3章 §3.9）**で、5×5 遠隅セル（RFP 4-(5)）を取りこぼさない。
  `interface IClusterer { IReadOnlyList<Cluster> Cluster(ForegroundPoints p); }`
  `record Cluster(float r, float theta, int size, float spreadMm);`
- **Transform**: 極→直交 (壁面 x,y[m]) → ホモグラフィ H で**投影ピクセル (u,v)**（0..1919 / 0..1199）。
  `interface ICoordinateMapper { Vec2 ToProjectorPx(Cluster c); void LoadCalibration(CalibrationData d); }`
- **HitEmit**: `hitRadiusPx` により cell を導出（グリッド外は cell=−1）、confidence（cluster_size・spread・背景差分強度から算出）が下限未満のクラスタを破棄、**同一セル×200ms のセル単位デバウンス**（匿名, プレイヤー識別なし）を適用して `/hit` を OSC 送出。
- **Diag/Config**: 回転ログ、`/status` 発行、`sensor.json` ホットリロード。

【設計判断: プレイヤー識別なし（匿名）】RFP の複数人同時プレイ（GM-06/TR-02、代表 = イラスト出現モード）は**協力（共有スコア）で要件充足**する。LiDAR 単独では投球者の識別が原理的に不可能で、左右レーン等の擬似分離は誤帰属リスクが大きいため採用しない（第5章 §5.6 と統一）。よって `/hit` に playerId を載せず、二重加点抑止は**セル単位デバウンス**に一本化する。個人対戦要望が確認で必須化された場合のみ、カメラ併用（本スコープ外・LiDAR 不適）を別途検討する条件付き事項とする。

### 4.3.2 Unity 本体側 (B)

| モジュール | 責務 | 主要インタフェース（擬似） |
|---|---|---|
| OscRx | **9100 受信** → 内部イベントへ変換、seq/重複処理 | `IHitSource { event Action<HitEvent> OnHit; }` |
| EventBus | 疎結合な pub/sub。全モジュールは Bus 経由で通信 | `IEventBus { void Publish<T>(T e); IDisposable Subscribe<T>(Action<T>); }` |
| ModeStateMachine | 4.4 の状態遷移、モード切替、`ModeConfig` 注入 | `IGameMode { void Enter(ModeConfig c); HitResult OnHit(HitEvent e); void Tick(float dt); ModeResult? Result; }` |
| Scoring & Session | 命中判定→スコア、匿名協力集計、履歴 | `ISessionService { GameSession Current; GameSession Register(HitResult r); }` |
| Rendering & VFX | 的描画、命中エフェクト、背景リビール（データ駆動スキン） | `ITargetView { void Bind(Target[] t); void PlayHit(int targetId, HitFx fx); void RevealLayer(int idx); }` |
| Audio | 効果音/BGM/歓声、AudioMixer スナップショット | `IAudioService { void Play(SoundId id, float vol); void SetMode(SoundBank b); }` |
| Config & Calibration | 設定読込、較正ウィザード、行列永続化 | `ICalibrationService { CalibrationData Data; Task RunWizardAsync(); }` |
| Diagnostics/Logging | FPS/レイテンシ/命中ログ、隠しデバッグ HUD | `IDiagnostics { void Log(LogLevel l, string msg); Metrics Snapshot(); }` |
| Attract & OperatorUI | アトラクトループ、スタッフ運用UI（音量/モード/再較正/終了） | `IOperatorPanel { void Show(); event Action<OperatorCmd> OnCmd; }` |

**不変データ指向**: `HitEvent`/`Target`/`ModeConfig` 等は `record`（不変）。スコア加算は「新しい `GameSession` を返す」純関数（`ISessionService.Register` が新インスタンスを返す）。UI/描画は状態のスナップショットを購読するのみ。

**横断的示唆（提案書8案の流用）**: `Rendering & VFX` と `ModeStateMachine` は**モードとスキンをデータ駆動で分離**する。イラスト出現モード（RFP 4-(5)）の背景イラスト5種は `revealLayers` として `ModeConfig` に定義するだけで差し替え可能とし、提案書③〜⑧（ビルクラッシュ/恐竜/モンスター城/隕石/火山/巨大ロボット）の意匠を**追加のアセットパック（`skinId`）として同一エンジン・同一命中判定で再利用**できる構造にする（②シャボン玉はカメラ必須のため本スコープ外＝LiDAR 非対応、実装対象外）。

---

## 4.4 状態遷移全体図

```mermaid
stateDiagram-v2
    [*] --> Boot
    Boot --> LoadConfig: 設定/較正読込
    LoadConfig --> Attract: OK
    LoadConfig --> FatalError: 設定破損

    Attract --> ModeSelect: プレイヤー検知/開始操作
    ModeSelect --> Calibrating: 較正要求(初回/ずれ検知)
    ModeSelect --> Playing: モード決定

    Calibrating --> ModeSelect: 較正完了(保存)
    Calibrating --> ModeSelect: キャンセル

    Playing --> Result: クリア/時間切れ/全投球終了
    Playing --> Paused: 一時停止(運用UI)
    Paused --> Playing: 再開
    Paused --> Attract: 中断終了

    Result --> ModeSelect: もう一度/別モード
    Result --> Attract: タイムアウト

    state SensorLost <<fork>>
    Attract --> SensorLost: heartbeat途絶(>1500ms)
    ModeSelect --> SensorLost: heartbeat途絶
    Playing --> SensorLost: heartbeat途絶
    Calibrating --> SensorLost: heartbeat途絶
    SensorLost --> Reconnecting
    Reconnecting --> Attract: 復旧(状態退避)
    Reconnecting --> ServiceRestart: 一定時間未復旧
    ServiceRestart --> Reconnecting: (A)再起動指示

    FatalError --> [*]
```

- `SensorLost`/`Reconnecting`: D6「センサー切断自動復旧」。切断検知 ≤ 1.5s（heartbeat 途絶 1500ms）、再接続完了目標 ≤ 5s（第7章 TC-RB-01）。プレイ中に途絶した場合はゲームを一時停止し画面に「センサー再接続中」を表示、復旧でアトラクトに退避（プレイ結果はセッションログに保存）。
- `Attract`: D6「アトラクトループ必須」。デモ映像＋操作案内をループ再生。無操作 **45 秒**（`app.json` `idleToAttractSec`、正典）で自動移行、RESULT からは 20 秒で移行。
- `Calibrating`: D5 の較正ウィザード。ずれ検知（残差 RMS 閾値超過）で自動的に本状態を提案。

---

## 4.5 設定ファイル設計

配布先: `C:\ProgramData\StrikeOutPJM\config\`（全ユーザ共通、管理者のみ書込可）。人手編集を避けるためスタッフ操作は運用UI経由を基本とし、ファイルは可読形式で提供。ネットワーク/較正は JSON、モード定義は可読性重視で YAML。**検知パラメータの正典は第3章 §3.9**、モード既定値の正典は第5章モード表であり、以下は参照・再掲。

**network.json**（正典: 使用 IP/ポート・接続/復旧パラメータ。D3/D4）
```json
{
  "unity":         { "listenPort": 9100, "bind": "127.0.0.1" },   /* (A)→(B) /hit 等 */
  "sensorService": { "listenPort": 9101, "bind": "127.0.0.1" },   /* (B)→(A) /cmd 等 */
  "sensor": {
    "host": "192.168.0.10",         /* 【要確認】UST-10LX 実IP */
    "port": 10940,                  /* SCIP2.0 TCP */
    "connectTimeoutMs": 3000,
    "reconnectBackoffMs": [500, 1000, 2000, 5000],  /* センサTCP再接続 */
    "reconnectTargetMs": 5000        /* 再接続完了目標(NFR/TC-RB-01) */
  },
  "heartbeat": {                     /* localhost サービス⇄Unity 心拍 */
    "intervalMs": 1000,
    "lostMs": 1500,                  /* 途絶検知 ≤1.5s = NFR-R1 */
    "detectTargetMs": 1500
  },
  "exclusiveWithExistingPJM": true   /* D4: 排他運用 */
}
```

**sensor.json**（検知パラメータ。**正典＝第3章 §3.9 の再掲**、D1/D7: 既存φ5cm塩ビボール前提）
```json
{
  "lightCurtain": { "offsetFromWallMm": 50, "allowedRangeMm": [50, 80] },
  "background": { "learnFrames": 200, "updateRate": 0.002, "relearnOnIdleSec": 300 },
  "clustering": {
    "epsMm": 60,
    "minPoints": { "near": 2, "far": 1, "farRangeM": 4.0 },  /* 遠域は単点許容: 5x5遠隅救済(RFP 4-(5)) */
    "maxSpreadMm": 200
  },
  "ball": { "diameterMm": 50, "maxClusterSize": 12 },        /* maxで人体等の大塊を排除 */
  "hit": {
    "cellDebounceMs": 150,        /* 同一セル 二重加点/バウンド抑止, 匿名 (playerId無し) */
    "confidenceMin": 0.30,        /* 未満は破棄(誤検知抑制) */
    "gridOutlierRejectPx": 40     /* いずれの的からもhitRadius外→cell=-1(ガター) */
  }
}
```

**calibration.json**（D5: 変換行列の永続化。座標系は投影ピクセル）
```json
{
  "version": 3,
  "createdAt": "2026-07-01T10:20:00+09:00",
  "homography": [                /* 3x3, 壁面(m)→投影ピクセル(u,v)[0..1919,0..1199]。値は例示 */
    [ 306.5,  1.1,   40.2],
    [  -0.9, 305.8,  118.7],
    [   0.0,  0.0,     1.0]
  ],
  "sensorPose": { "mountEdge": "bottom-center", "heightM": 0.10, "yawDeg": 0.0 },
  "referencePoints": [           /* u,v は投影ピクセル。第5章の有効表示帯(レターボックス)内。値は例示 */
    { "u":   96, "v":  120, "r": 4.12, "theta": -0.61 },
    { "u": 1824, "v":  120, "r": 4.18, "theta":  0.62 },
    { "u": 1824, "v": 1080, "r": 5.90, "theta":  0.44 },
    { "u":   96, "v": 1080, "r": 5.88, "theta": -0.45 }
  ],
  "residualRmsPx": 6.4,          /* この閾値超過で再較正提案 */
  "projector": { "width": 1920, "height": 1200, "activeRegionPx": {"x":0,"y":60,"w":1920,"h":1080},
                 "geometry": "epson-builtin" }
}
```

【前提】`activeRegionPx` は第2章の投影マッピング結論（16:10 ネイティブを等倍・レターボックスで壁面へ投影し、円形の的が真円のまま歪まない設計）に従う有効表示帯。ピクセルは投影 1920×1200 ラスタで表現し、的グリッド・判定半径は本領域内に配置する（第5章 §5.1/§5.2 と整合）。上下黒帯量は現地の壁面アスペクト実測で確定【要確認】。

**targets.json**（的レイアウト。3×3 と 5×5 を切替。`hitRadiusPx` = 半径基準帰属の判定半径）
```json
{
  "layouts": {
    "3x3": { "cols": 3, "rows": 3, "marginPct": 0.08, "gapPct": 0.04, "shape": "circle", "hitRadiusPx": 130 },
    "5x5": { "cols": 5, "rows": 5, "marginPct": 0.05, "gapPct": 0.02, "shape": "circle", "hitRadiusPx": 78 }
  }
}
```
【設計注記】`hitRadiusPx` は難易度モードの `targetSizePct` に比例スケールする（的が小さいほど判定半径も縮小）。半径基準の帰属（第5章 §5.2.4 と統一）が採用する位置許容は、位置誤差合成（距離精度±40mm＋分解能＋較正残差＜30mm＋パララックス、第3章/第7章の単一表）に対し十分なマージンを持つことを P3 で検証する。

**modes.yaml**（5モード。**正典＝第5章モード表の再掲**。RFP 4-(1)〜(5)。データ駆動でスキン差替え可）
```yaml
modes:
  - id: 1
    name: "基本モード"          # RFP 4-(1)
    players: 1
    layout: "3x3"
    throwLimit: 10              # 規定投球数（第5章/受入TC-SC-01と同値）
    targetSizePct: 1.0
    win: "allHit"
  - id: 2
    name: "難易度モード"        # RFP 4-(2): 難易度で的サイズ変化
    players: 1
    layout: "3x3"
    difficulty:
      easy:   { targetSizePct: 1.30 }
      normal: { targetSizePct: 1.00 }
    hard:   { targetSizePct: 0.70 }   # 第10章 §10.4
  - id: 3
    name: "指定ターゲット"      # RFP 4-(3): 次の的を指定、命中精度を競う
    players: 1
    layout: "3x3"
    sequence: "random"
    scoreBy: "accuracy"
  - id: 4
    name: "タイムアタック"      # RFP 4-(4): 制限時間内の総スコア
    players: 1
    layout: "3x3"
    timeLimitSec: 60
    scorePerHit: 100
  - id: 5
    name: "イラスト出現"        # RFP 4-(5): 5x5, 命中で消え背景リビール, 複数人=匿名協力
    players: multi
    layout: "5x5"
    revealLayers: ["dinosaur","monster","meteor","volcano","robot"]  # 提案書③〜⑧意匠を流用(素材キー名は全章統一)
    skinId: "reveal-default"
```

**app.json**（音量・ログ・運用・ホットキー）
```json
{
  "audio": { "master": 0.8, "sfx": 0.9, "bgm": 0.5, "muteOnAttract": false },
  "attract": { "idleToAttractSec": 45, "resultTimeoutSec": 20, "loopVideo": "attract_loop.mp4" },
  "operator": { "hotkey": "Ctrl+Shift+S", "pinRequired": true },
  "logging": { "level": "Info", "dir": "C:\\ProgramData\\StrikeOutPJM\\logs",
               "rollingMb": 20, "retainDays": 30 },
  "kiosk": { "autoStart": true, "hideCursor": true, "fullscreen": "borderless", "targetFps": 60 }
}
```

【設計注記】アイドル45s、RESULT 20s、保守キー`Ctrl+Shift+S`＋PINは第10章 §10.4と同値にする。`heartbeat.lostMs`（1500ms）・センサ再接続は`network.json`を設定実体とする。

---

## 4.6 主要データ構造

不変（`record` / `readonly`）を基本とし、モジュール境界を跨ぐ値は 4.2.4 のフォールバックでも共通利用する。`HitEvent` は **(A)→(B) OSC `/hit` と 1:1 の正典スキーマ（第3章 §3.3.1）**。

```csharp
// 命中イベント（(A)→(B) OSC /hit と 1:1、単一プロセス案でも同型。playerId は持たない）
record HitEvent(
    int   Seq,                 // 連番（欠落/重複検知）
    long  TCaptureMs,          // センサー捕捉時刻(epoch ms)  ← /hit t_capture_ms
    long  TRecvMs,             // 受信時刻(遅延計測用, (B)側付与)
    float U, float V,          // 投影ピクセル [0..1919, 0..1199]（権威値）
    int   Cell,                // 的セル index（3x3:0..8 / 5x5:0..24, -1=ガター）
    int   ClusterSize,         // 点群点数（勢い/複数ボール手掛かり）
    float Confidence);         // [0,1]

// 的
record Target(
    int   Id,                  // 0..N-1（3x3=9, 5x5=25）＝Cell と一致
    int   Col, int Row,
    Rect  PxRect,              // 投影ピクセルでの外接矩形（中心・半径は hitRadiusPx）
    float SizeScale,           // 難易度で可変（RFP 4-(2)）→ hitRadius もスケール
    TargetState State);        // Idle/Highlighted(指定)/Hit/Disabled
enum TargetState { Idle, Highlighted, Hit, Disabled }

// 命中判定結果（純関数の出力。匿名＝playerId 無し）
record HitResult(
    int  TargetId,             // -1=外れ/ガター（= HitEvent.Cell を live状態で再検証した結果）
    bool IsValid,              // デバウンス/confidence/グリッド外排除後
    int  Points,
    float AccuracyPx);         // 中心からの距離（RFP 4-(3)精度評価）

// モード設定（modes.yaml をロード）
record ModeConfig(
    int    Id, string Name, bool MultiPlayer,
    string LayoutId,           // "3x3"/"5x5"
    int?   ThrowLimit, int? TimeLimitSec,
    float  BaseTargetSize,
    IReadOnlyList<string> RevealLayers,   // イラスト出現モード
    string SkinId,
    IReadOnlyDictionary<string,float> Params);

// 集計状態（匿名・協力。個人帰属を持たない＝LiDAR単独の原理的制約に整合）
record TeamState(int Score, int Throws, int Hits, IReadOnlySet<int> HitTargets);

// ゲームセッション（1プレイの不変スナップショット）
record GameSession(
    Guid   SessionId,
    int    ModeId,
    long   StartedAtMs,
    long?  EndedAtMs,
    TeamState State,           // 匿名集計（複数人=協力の共有スコア）
    IReadOnlyList<HitResult> History,
    SessionOutcome Outcome);   // InProgress/Cleared/TimeUp/Aborted
enum SessionOutcome { InProgress, Cleared, TimeUp, Aborted }

// 較正データ（calibration.json。座標系＝投影ピクセル）
record CalibrationData(
    int Version, Matrix3x3 Homography,   // 壁面(m)→投影ピクセル
    SensorPose Pose,
    IReadOnlyList<CalibPoint> ReferencePoints,
    float ResidualRmsPx, ProjectorInfo Projector);
record CalibPoint(float U, float V, float R, float Theta);  // U,V=投影ピクセル
record SensorPose(string MountEdge, float HeightM, float YawDeg);

// 心拍/センサー状態（(A)→(B) /heartbeat）
record Heartbeat(long TMs, SensorState State, float ScanHz,
                 int Tracked, float Cpu);
enum SensorState { Disconnected, Connecting, Streaming, Error }
```

**加点の純関数例（不変・非破壊。帰属＝半径基準に確定）**
```
HitResult Judge(HitEvent e, IReadOnlyList<Target> targets, HitPolicy p)
  → e.Cell を live TargetState(Highlighted/Disabled) で再検証（Disabled は無効化）
  → confidence < p.ConfidenceMin もしくは cell=-1(ガター) → IsValid=false, TargetId=-1
  → 得点算出（モード依存: 指定ターゲットは AccuracyPx で採点）
  ※帰属は「最近傍的中心から hitRadiusPx 円内」で確定（矩形内包でなく半径基準。第5章§5.2.4と統一）
GameSession Register(GameSession s, HitResult r)
  → new GameSession(... State = s.State with { Score += r.Points, Hits += (r.IsValid?1:0),
                                               HitTargets = s.State.HitTargets.Add(r.TargetId) } ...
                    History = s.History.Add(r))
```

---

## 4.7 技術スタック／依存とライセンス確認事項

| 区分 | 採用 | ライセンス | 備考/【要確認】 |
|---|---|---|---|
| ゲームエンジン | Unity（LTS 系）URP + Input System | Personal/Pro | 【要確認】無償枠の売上/資金閾値・区分 |
| ビルド | IL2CPP + Windows x64 スタンドアロン | – | VC++ 再頒布可能パッケージ同梱要否【要確認】 |
| OSC(Unity) | OscCore もしくは Rug.Osc | MIT | localhost 限定利用 |
| センサーサービス | .NET 8（自己完結 publish, win-x64） | MIT(.NET) | 外部ランタイム不要でオフライン配布可 |
| LiDAR 通信 | 北陽 SCIP2.0（TCP/`MD`/`GD`）。C# 実装 or urg_library ラッパ | urg_library の配布条件【要確認】 | C# へは urg_library(C++) を P/Invoke か、SCIP2.0 を自前実装。SDK 再頒布条件を確認 |
| 座標変換 | 自前ホモグラフィ（4点DLT/最小二乗、壁面m→投影px） | – | OpenCV 依存は回避（配布軽量化） |
| 設定(JSON) | System.Text.Json | MIT | – |
| 設定(YAML) | YamlDotNet | MIT | modes.yaml 読込 |
| ロギング | 軽量自前 or Serilog | Apache-2.0 | ローテーション/保持日数 |
| 動画(アトラクト) | Unity VideoPlayer（H.264/mp4） | – | コーデック再生可否を実機確認【要確認】 |

【要確認】各 OSS のライセンス表記（NOTICE/THIRD-PARTY-LICENSES.txt）をインストーラへ同梱し、納品物 (1) に含める。Unity ライセンス・北陽 urg_library の再頒布可否は契約前に確定。

---

## 4.8 ビルド／配布

### 4.8.1 配布物構成（RFP 納品物(1): DVD 等で既存 PC へインストール）

```
DVD (または USB) ルート
├─ Setup.exe                # Inno Setup 生成インストーラ(オフライン)
├─ payload/
│   ├─ StrikeOut/           # Unity ビルド (StrikeOut.exe + *_Data/)
│   ├─ SensorService/       # SensorService.exe(.NET8自己完結) + 依存DLL
│   ├─ config/              # 既定 network.json/sensor.json/targets.json/modes.yaml/app.json/calibration.json
│   ├─ assets/              # アトラクト動画・スキン(reveal-default 等)
│   └─ licenses/            # THIRD-PARTY-LICENSES.txt
├─ manual/                  # 納品物(2) 操作マニュアル(PDF)
└─ VERSION.txt              # 版数(例 1.0.0)・ビルドハッシュ
```

インストール先: プログラム=`C:\Program Files\StrikeOutPJM\`、可変データ/設定/ログ=`C:\ProgramData\StrikeOutPJM\`（初回のみ既定 config を配置、更新時は既存 config・calibration を保持）。

### 4.8.2 自動起動／キオスク運用

- 起動制御: 専用ランチャ `StrikeOutLauncher.exe` を Windows タスクスケジューラ（ログオン時・最上位）に登録し、(A)→(B) の順で起動、`/heartbeat` 疎通後にゲームをフォアグラウンド化。
- キオスク: Unityはボーダレス全画面、カーソル非表示、`Alt+F4`抑止。運用UIは`Ctrl+Shift+S`＋PINで呼び出す。
- 表示方式の選定理由（第6章 §6.1.5 と統一）: **排他フルスクリーンでなくボーダレス全画面を採用**する。D4「既存 PJM との共存・切替の即応性（緊急終了/切替）」が絶対条件であり、ボーダレスは前面切替が即時に行える。近年の Windows(10/11) は DWM のフリップモデル（独立フリップ/MPO）によりボーダレスでも排他に近い低遅延提示が可能で、レイテンシ予算（D6, §4.2.3）への影響は限定的。実機での提示遅延差は P3 で PJ 遅延実測と併せて確認【要確認】し、万一ボーダレスで遅延が要件を圧迫する場合のみ排他を再検討。
- 復旧: いずれかのプロセス異常終了をランチャが監視し自動再起動（4.4 の `ServiceRestart`）。
- 既存システム非改変（D4）: 本ランチャは既存 PJM の自動起動設定を変更しない。切替運用時は運用UIから `/cmd/sensor Release` でセンサーを開放してから既存アプリへ切替える手順をマニュアル化。

【要確認】施設 PC の自動ログオン/シェル差替（explorer 代替）の可否。原則は explorer を維持し、タスクスケジューラ + 全画面運用とする（既存環境影響最小）。

### 4.8.3 更新手順（検収後の初期サポート期間・軽微変更対応）

1. 現地作業は RFP に従い原則営業時間外・発注者協議のうえ実施。
2. 更新 DVD の `Setup.exe` を上書き実行（プログラムのみ更新、`ProgramData` の config/calibration は保持）。
3. 版数は `VERSION.txt` とアプリ内 About に表示。ロールバック用に旧版を `C:\Program Files\StrikeOutPJM\backup\<version>\` へ退避。
4. 更新後チェックリスト: (a) (A)(B) 起動と `/heartbeat`、(b) 較正残差 RMS が閾値内（必要時 4.5 の再較正）、(c) 全5モード起動、(d) **複数人同時（匿名協力）命中検知**、(e) レイテンシ HUD が **中央値 <100ms かつ 95%ile <130ms**（D6・付録 A9）。動作検証・確認を実施（RFP）。

【リスク】config スキーマ変更を伴う更新では旧 config と非互換になり得る。`network.json`/`calibration.json` に `version` を持たせ、起動時にマイグレーション（不足キーを既定補完し旧ファイルを `*.bak` 退避）することで既存較正の消失を防ぐ。
