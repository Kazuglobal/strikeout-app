# 敵対的レビュー結果 (2026-08-05)

4視点 (正しさ / ICD準拠 / 回帰・エッジ / テスト品質) の並列レビューで 30 件を指摘し、

> **対応状況 (2026-08-08 更新)**: 確定 27 件のうち **13 件を修正済み**
> (コミット 9cb089c / 81d9593 / 9ab0b54 / 752c148。再ゲート: build 0エラー / test 342件合格 / E2E exit 0)。
> 修正済み: QT未送出・u/v範囲外・relearnスレッド安全性・calib部分更新・較正上下反転・
> E2Eトートロジー・無データウォッチドッグ・時間方向ゲート・背景自己回復・Confidence半径ずれ・
> デバウンス境界・Relearn範囲ラッチ・updateRate境界。
> 残置 (仕様裁定・現地実測・スキーマ追加が必要): ME/qゲート・セル帰属方式・dr最大採用・
> 走査範囲・dr_min正典値・hit.*サブキー検査。詳細は implementation-notes.md。
各指摘を独立した反証エージェントが検証した結果 **CONFIRMED 27 / PLAUSIBLE 2 / REFUTED 1**。

> **最重要**: 2プロセスE2Eの「10/10検出」は座標規約の正しさを証明していない。
> Simulator が SensorService と同一のホモグラフィの逆写像で投球位置を生成しているため、
> 行列がどんな値でも往復は必ず成功する (トートロジー)。実際、既定 calibration.json は上下反転している。

## [CRITICAL] 無データ・ウォッチドッグが未実装 — センサー無応答時に State=Streaming のまま永久に固まる

- **場所**: `C:/Users/s1598/strikeout/src/SensorService/SensorIO/ScipClient.cs:241`
- **内容**: ReceiveFramesAsync の受信は reader.ReadLineAsync(token) のみで、読み取りタイムアウトも無データ検知も一切ない。TCP が ESTABLISHED のままデータだけ止まると受信ループは永久にブロックし、State は Streaming (=2) のまま、/heartbeat も sensor_state=2 を送り続ける。docs/03 §3.6.2 の状態機械が要求する `no-data > t_sensor_wd (500ms)` → backoff → 再接続 の経路が存在せず、SensorNetConfig(Configs.cs:15-20) にも t_sensor_wd 相当のフィールドが無い。TcpClient は既定のまま (ScipClient.cs:158) で SO_KEEPALIVE も設定していないため OS 側の救済もない。
- **再現**: 1) Simulator を起動し SensorService を接続させ「SVC: sensor streaming」を確認する。2) Simulator プロセスをサスペンド (Suspend-Process 相当) するか、実機なら LiDAR 側の LAN ケーブルをスイッチ側で抜く (FIN/RST が飛ばない切れ方にする)。3) 期待: 500ms 以内に State=Error → backoff → 再接続 (docs/03 §3.6.2、s6 NFR-R1「検知 ≤1s」)。実際: 何時間経っても State=Streaming のまま、/heartbeat は sensor_state=2 を送り続け、Unity 側は正常表示のまま命中が一切来なくなる。再接続も自己診断ログも出ない。docs/03 §3.8.2「スキャンレート 40±2Hz か → ログ警告→再接続」も同様に未実装。

## [CRITICAL] 実 calibration.json は自己矛盾（約1000px誤差）だが、それを検証する唯一のテストが何も検証していない

- **場所**: `C:/Users/s1598/strikeout/src/SensorService.Tests/Transform/CalibrationExampleTests.cs:74`
- **内容**: config/calibration.json の referencePoints は homography と全く整合しておらず（u で約775〜1035px、v で約1064〜1067px ずれ、v 符号も docs/03 §3.2.4 の `v = v0 − s·y_wall` と逆）、実質 residualRms は 1000px 超。しかし CalibrationExampleTests は (a) JSON に書いてある `residualRmsPx: 6.4` をそのまま `InRange(0,8)` するだけ、(b) 極座標→px の写像は `InRange(Math.Abs(px.U), 0f, 20000f)`（181〜183行）という無意味な帯でしか見ない、(c) 厳密一致は「検証対象外」とクラス冒頭コメントで明示的に免除している。
- **再現**: referencePoints[0] (u=96, v=120, r=4.12, θ=-0.61) を実装どおり流す: CoordinateMapper.ToWall → xs=4120·sin(-0.61)=-2360.2mm, ys=4120·cos(-0.61)+100=3476.9mm。ToProjectorPx → u = 306.5·(-2.36021)+1.1·3.47695+40.2 = -679.4、v = -0.9·(-2.36021)+305.8·3.47695+118.7 = 1184.1。期待 (96,120) に対し実際 (-679,1184)（u はキャンバス外の負値、v は上端でなく下端）。referencePoints[1] も同様に (788,1187) vs (1824,120)。Homography.ResidualRms を referencePoints から実際に再計算するテストを1本足せば即座に落ちるが、312件のどれもそれをしていない。結果、較正データが物理的に破綻していても全テスト＋E2Eが緑になる。

## [HIGH] Ctrl+C 停止時に QT が送られない — センサーを発光状態で掴んだまま終了する

- **場所**: `C:/Users/s1598/strikeout/src/SensorService/Program.cs:149`
- **内容**: ConnectAsync に cts.Token を渡すため ScipClient の受信ループ CTS がそれに linked される (ScipClient.cs:113)。Ctrl+C で cts.Cancel() すると受信ループが先に OCE で break し、finally で _activeStream=null / tcp.Dispose() される (ScipClient.cs:198-202)。その後 main の finally が呼ぶ ReleaseAsync() の TrySendQtAsync は _activeStream が null なので即 return し (ScipClient.cs:290-294)、QT は送出されない。ScipClient のクラスコメント (11行目)「ReleaseAsync は QT を送ってから切断する (既存 PJM との排他 — センサーを掴みっぱなしにしない)」という契約が、唯一の正常停止経路で必ず破られる。CLAUDE.md の「leave the existing environment untouched on start/stop」に反する。
- **再現**: 1) Simulator を --port 10940 で起動。2) SensorService を起動し「SVC: sensor streaming」まで進める。3) SensorService のコンソールで Ctrl+C を押す。4) 期待: Simulator 側に QT が届き ScipServer.ServeClientAsync の QT 分岐 (ScipServer.cs:218) が走る。実際: QT は届かず TCP が切れるだけ (log には「SVC: shutdown」のみ)。実機では BM 発光状態が残り、次に接続する既存PJM は発光中のデバイスを掴む (ScipClient.cs:223 が BM status=02「既に発光中」を許容していること自体がこの残留状態の裏付け)。なお ScipClientTests.cs:73-77 の QT 検証は ConnectAsync(CancellationToken.None) で走るため本番経路を再現しておらず、tools/run_e2e.ps1:60 は Stop-Process -Force で殺すので E2E でも一度も検証されていない。

## [HIGH] 非スレッドセーフな ForegroundDetector/BackgroundModel を OSC 受信スレッドから /bg/relearn で叩いており、背景学習が永久に完了しなくなる

- **場所**: `C:/Users/s1598/strikeout/src/SensorService/Program.cs:109`
- **内容**: detector.Relearn(frames) は oscRx.OnMessage ハンドラ内、すなわち OscUdpReceiver の受信ループスレッド (OscUdpReceiver.cs:171) から呼ばれる。一方 detector.Extract は ScipClient の受信ループスレッド (ScipClient.cs:248) から呼ばれる。ForegroundDetector.cs:18 と BackgroundModel.cs:17 は明示的に「スレッドセーフではない — 走査イベントスレッド単一からの利用を前提とする」と宣言しているのに、この前提が構成ルートで破られている。同じ Program.cs 内で emitter.SetLayout はロック済み、mapper.LoadCalibration は volatile 参照スワップで保護されているのに、detector だけ無防備。BeginRelearn の _learningFrames.Clear() (BackgroundModel.cs:114) と AddLearningFrame の _learningFrames.Add() (同:88) が競合すると List<T> の _size が壊れ、Count は進むのに要素が null のままになる。
- **再現**: 1) sensor.json の background.learnFrames=200 (既定) → 起動後 40Hz で 5 秒間が学習窓。2) その学習窓中に Unity から /bg/relearn を送る (アトラクト遷移で実際に送られる想定のコマンド)。3) List<T>.Add が size を読んだ直後に Clear が _size=0 + Array.Clear を実行し、その後 Add が _size=200 / array[199]=item を書くと、Count=200 かつ要素の大半が null のリストになる。4) Count >= _targetFrames なので BuildProfile() へ進み、foreach 内の frame[step] (BackgroundModel.cs:182) で NullReferenceException。5) 例外は Program.cs:77-81 の catch に飲まれてログ 1 行になるだけで、_backgroundMm は null のまま・_learningFrames も残る。以降フレームごとに AddLearningFrame→BuildProfile→NRE を 40Hz で繰り返し、IsLearned が二度と true にならない=命中が一切検出されなくなる。同時に 1 フレーム ≒1081×2byte のクローンが積み上がり続け 40Hz で約 80KB/s (約 288MB/時) のリークになる。復旧はプロセス再起動のみ。より軽い競合 (学習完了後の Relearn) でも Extract 側が ProfileAt(null) で InvalidOperationException を投げ 1 フレーム落ちる。SensorService.Tests/Detection/ForegroundDetectorTests.cs は Relearn を単一スレッドでしか検証していない。

## [HIGH] 既定 calibration の homography が壁面フレーム規約と上下反転・原点ズレ (E2E は同じ行列の逆写像で自作した入力なので検出不能)

- **場所**: `config/calibration.json:6`
- **内容**: CoordinateMapper の壁面フレームは「x+ 右 / y+ 上、原点=センサー正面線と壁下辺の交点」(CoordinateMapper.cs:12-13) であり、投影 px は v+ 下向き。したがって物理的に正しい homography は h[1][1] < 0 でなければならない (CoordinateMapperTests.cs:128 が `[0, -320, 1180] (y上向き壁面 → v下向きpx)` と自ら明記)。しかし出荷される config/calibration.json と、その複製である Simulator の DefaultCalibration (src/Simulator/BallScenario.cs:81) は h[1][1] = +305.8 で、上下が反転している。さらに h[0][2]/h[0][0] により壁 x=0 が u≈40px に写るため、グリッド全体が『bottom-center 取付センサー』の右側 1.16〜4.84 m に片寄る。
- **再現**: (1) 上下反転: config の H で 3x3 セル中心を逆写像すると、画面最上段 cell0/1/2 → 壁 y = 541/547/552 mm (床すれすれ)、画面最下段 cell6/7/8 → 壁 y = 2613/2619/2624 mm (2.6m の高所) になる。つまり『高い所に当てると画面下段が消える』。(2) 左右原点: 同じ逆写像で cell0..cell2 の壁 x = 1162 / 2999 / 4837 mm。全て正の側で、下辺“中央”取付 (docs/03 §3.7.1) と矛盾する。(3) 自己矛盾: config 自身の referencePoints を ToWall→Apply に通すと u 誤差 -775/-1036/-1008/-834 px、v 誤差 +1064/+1067/+699/+691 px (残差 RMS ≈ 1288 px)。ファイルは residualRmsPx=6.4 と申告し、CalibrationExampleTests.cs:74 はその申告値を Assert.InRange(0,8) するだけで実際の残差を計算しないため素通りする。(4) E2E が緑になる理由: BallScenario.CreateDefault (src/Simulator/BallScenario.cs:182) が同じ H の逆行列でセル中心 px→壁座標を作り、WallToPolar が ToWall の厳密逆演算 (BallScenario.cs:277-284) なので、H がどんな値でも 10/10 命中する。E2E は変換鎖の自己無矛盾性しか検証していない。

## [HIGH] 時間方向ゲート未実装 — 走査面内に留まる静止物が 150 ms ごとに恒久的に /hit を吐き続ける

- **場所**: `src/SensorService/HitEmit/HitEmitter.cs:119`
- **内容**: docs/10 §10.7 は、上限ゲート Δr_max 撤廃の代償として『ROI 内包判定 ＋ クラスタ点数/広がり ＋ 時間方向ゲート』の3点セットで人体・腕を棄却せよと定めている。実装は ROI (CellResolver) と点数/広がり (Clusterer) の2つのみで、時間方向ゲート (瞬間性・出現/消失の検証) がパイプラインのどこにも存在しない。ForegroundDetector.cs:12 は §10.7 を根拠に上限ゲートを持たないと宣言しているが、代替の3つ目を実装していない。cellDebounceMs=150 は発火レートを律速するだけで抑止しない。
- **再現**: 背景学習完了後、プレイヤーが的の前 (走査面内・ROI 内) に手を差し入れて静止させる。r=3000mm で幅 100mm の手は n = 100/(3000×0.0043633) ≈ 8 点、重心からの最大距離 ≈ 50mm。maxClusterSize=12・maxSpreadMm=200 を通過し、背景は面内遠方境界のため dr≫300 → Confidence.Compute = 1.000。ROI 内なので Resolve は cell を返し、Debounce だけが効くので 40Hz のうち 150ms に1回、すなわち毎秒 6.7 件の confidence=1.0 の /hit が手を引っ込めるまで無限に送出される。ボールを拾いに前へ出た人、的の前を横切るスタッフ、床に転がって走査面に残ったボールでも同様。前景点が出続ける限り EMA (ForegroundDetector.cs:115) も走らないため背景に吸収されて自然収束することもない。

## [HIGH] 無反射集約ビーム (r_bg=10000, r_sd=0) に自己回復経路がなく、単発の有効測距がそのまま偽陽性の /hit になる

- **場所**: `src/SensorService/Detection/BackgroundModel.cs:190`
- **内容**: 有効サンプルが過半数に満たないステップは r_bg = MaxValidDistanceMm(10000) / sigma = 0 に固定される。以降そのビームで有効測距が返ると必ず dr = 10000 - r ≥ 閾値 50mm となり前景と判定されるため (ForegroundDetector.cs:103-110)、非前景時にしか走らない EMA (ForegroundDetector.cs:115) が永久に呼ばれず、r_bg は Relearn するまで 10000 に固定されたままになる。sigma=0 なので 4·r_sd の適応保護も働かない。docs/03 §3.3.5 は far 域 min_pts=1 の許容理由を『ROI内包＋dr強＋時間デバウンスの二段構え』としているが、時間側の実装がない (別指摘) ため単点がそのまま通過する。
- **再現**: (a) 単発偽陽性: 学習中ずっと無反射だったビーム (例: 斜入射で散発的にしか返らない天井際・ガラス面) に 1 フレームだけ r=7000mm の返りが出る。dr = 3000 ≥ 50 → 前景1点 → 重心 r=7000 > farRangeMm 4000 なので minPoints=far=1 で単点クラスタが成立 → Confidence.Compute(Size=1, Spread=0, MeanDr=3000) = 0.4×0.25 + 0.3×0.5 + 0.3×1.0 = 0.55 ≥ confidenceMin 0.30 → ROI 内なら /hit が送出される (ForegroundDetectorTests.cs:224-242 がこの前景化を仕様として固定している)。(b) 恒久偽陽性: 同じビームに後から安定した反射体 (椅子・掲示物・移動した什器) が入ると、以後 40Hz のあらゆるフレームで前景点が出続け、EMA が一度も走らないため背景が追従せず、デバウンス律速で毎秒 6.7 件の /hit が Relearn まで続く。(c) 分類の崖: 判定は `samples.Count * 2 <= totalFrames`。learnFrames=200 で有効 100 フレーム→r_bg=10000 (上記の恒久偽陽性域)、101 フレーム→実測中央値 (正常) と、1 フレーム差で挙動が反転する。

## [HIGH] /calib/start で homography は再読込されるが CellResolver の activeRegionPx は古いまま（構成ルートは未テスト）

- **場所**: `C:/Users/s1598/strikeout/src/SensorService/Program.cs:113`
- **内容**: `/calib/start` ハンドラは `mapper.LoadCalibration(calib)` しか呼ばず、HitEmitter は構築時に受け取った `configs.Calibration.Projector.ActiveRegionPx` を `_activeRegion` として保持し続ける（HitEmitter.cs:66, 150）。再較正で有効表示帯が変わると、座標は新較正・セル中心とガター判定は旧領域という不整合状態のままプロセス再起動まで走り続ける。
- **再現**: calibration.json の activeRegionPx を {x:0,y:60,w:1920,h:1080} から {x:0,y:0,w:1920,h:1200} に変更して `/calib/start` を送る。ToProjectorPx は新 homography を使うが、CellResolver のセル中心は旧領域（Y=60,H=1080）由来のまま（3x3 なら中心 V=283.2/600/916.8 が 315/600/885 に更新されない）。全命中が最大 30px 系統的にずれ、_left/_right/_top/_bottom による大外れ破棄閾値も旧値のまま。Program.cs にはテストが1件も無く、HitEmitterTests も SetLayout 経路しか触らないため検出不能。docs/03 §3.8.1・docs/04 §4.4 が定める較正ウィザードの正規フローで再現する。

## [HIGH] /hit の u/v が ICD 範囲 (0–1919 / 0–1199) を超えて送出され得る（クランプなし）

- **場所**: `src/SensorService/HitEmit/HitEmitter.cs:128`
- **内容**: HitEmitter.Process は px をそのまま RoundToInt して U/V に格納し（128–129行）、ICD の範囲 0–1919 / 0–1199 へのクランプを一切行わない。CellResolver は activeRegionPx から gridOutlierRejectPx(=40) 外までを「破棄しない」ため（CellResolver.cs:92-95, 111）、u は [-40, 1960] の値を取り得る。すなわち負値および 1920 以上の u が /hit 第3引数として送出され、受信側との契約違反になる。
- **再現**: 設定は実 config どおり（calibration.json projector.activeRegionPx = {x:0,y:60,w:1920,h:1080}、sensor.json hit.gridOutlierRejectPx = 40、targets.json 3x3 hitRadiusPx=130）。
手順1: CellResolver.Resolve(new ProjPx(1955f, 600f)) を呼ぶ。_right = 0+1920+40 = 1960 なので null にならない。最近傍の cell2 中心は u=1523.2（margin=153.6, gap=76.8, cellSize=486.4）で距離 431px > 130px のためガター -1 が返る。
手順2: HitEmitter.Process(GoodCluster, wall, new ProjPx(1955f,600f), t) は cell=-1 / confidence≥0.30 / デバウンス通過で受理し、U = RoundToInt(1955f) = 1955 を持つ HitEventOut を返す。
手順3: Program.cs:69-72 がその値を /hit の第3引数として送出。
期待: docs/10 §10.1 の u は 0–1919。実際: 1955。同様に ProjPx(-40f, 600f) では u = -40（負値）。
補足: 外れ余裕がなくても ProjPx(1919.6f, 600f) → RoundToInt = 1920 となり 1 超過する（RoundToInt は AwayFromZero、HitEmitter.cs:154）。
受信側 Unity（unity/.../Net/OscHitSource.cs:260-287 HandleHit）は型と引数数しか検証せずそのまま描画層へ渡す。兄弟実装 src/Strikeout.SensorService/Pipeline/PipelineRunner.cs:90-91 は Math.Clamp(値, 0, 1919/1199) しており、契約自体は認識されている。

## [HIGH] ICD 引数順を保証するテストがゼロ。ContractsSmokeTests の『順序』テストは名前付き引数によるトートロジー

- **場所**: `C:/Users/s1598/strikeout/src/SensorService.Tests/ContractsSmokeTests.cs:9`
- **内容**: `HitEventOut_HoldsNineIcdFieldsInOrder` は名前付き引数でレコードを構築して 9 個中 4 個のプロパティを読み返すだけで、ICD が拘束している「OSC 引数の並び」を一切検証していない（レコードのフィールド順を入れ替えても合格する）。ICD 順序が実現される唯一の箇所は Program.cs:69-72 の `oscTx.Send` 呼び出しだが、Program.cs はテスト0件。
- **再現**: Program.cs:71 の `hit.U, hit.V` を `hit.V, hit.U` に（あるいは `hit.XWallMm, hit.YWallMm` を）入れ替える。(1) 312件の単体テストは1件も落ちない（OscUdpTests:25 も OscCodecTests:20 も HitEventOut を経由せずリテラル9値を直接渡しているため）。(2) E2E も落ちない — run_e2e.ps1:154 は `SVC: hit seq=(\d+) cell=(-?\d+)` しか grep せず、Program.cs:74 の Console 行は送信済みデータグラムではなく HitEventOut から再構成しているため u/v の入替が現れない。Unity 側アサート(:181)も `cell=` と `kind=` のみ。つまり Unity には終始 (v,u) が届くのに全ゲートが緑になる。

## [HIGH] Confidence の spread 判定が「半径 vs 直径」の単位取り違えで的球と腕の優劣が逆転。テストが直径系の値を食わせて隠蔽

- **場所**: `C:/Users/s1598/strikeout/src/SensorService.Tests/HitEmit/ConfidenceTests.cs:72`
- **内容**: Clusterer が出す `Cluster.SpreadMm` は「重心からの最大距離（=半径）」（Clusterer.cs:176-183）なのに、Confidence.IdealSpreadMm=50f は docs/03 §3.3.6 の `|width−50mm|`（=直径 φ50mm）を意図している（Confidence.cs:27）。結果、confidence が最大になるのは「半径50mm=幅100mm の物体」であり、実際の φ5cm 球（半径 8〜25mm）より腕（幅150mm=半径75mm）の方が spreadScore が高くなる。
- **再現**: r=4000mm（Δp=17.5mm）で実測相当の値を流す。実球: 3点・spread≈17.5mm → spreadScore=1-|17.5-50|/100=0.675、size=min(3/4,1)=0.75、dr飽和1.0 → confidence=0.4·0.75+0.3·0.675+0.3=0.803。幅150mmの腕: 9点・spread≈75mm → spreadScore=1-|75-50|/100=0.75、size=1.0 → confidence=0.4+0.225+0.3=0.925。腕の方が高確度。ところが ConfidenceTests.BallLikeSpread_ScoresHigherThanArmLikeSpread は Make(3, 50f) と Make(3, 150f) という「直径」を渡すため 0.7>0.4 で合格してしまう。ClustererTests.SingleBall_ThreeAdjacentNearPoints_FormsOneCluster:58 が `Assert.InRange(c.SpreadMm, 0f, 15f)` と実球が 8.7mm であることを別途固定しているのに、両テストを突き合わせる検証が存在しない。同じ取り違えは config の maxSpreadMm=200（半径→実効400mm幅まで通す。docs/03 の w_arm=150mm と乖離）にも波及し、ClustererTests.ClusterWithSpreadOverMaxSpread_IsRejected:118 が「重心からの最大距離 250mm=幅500mm」を『人体・腕相当』と称して仕様固定している。

## [MEDIUM] セル帰属が docs/03 §3.2.5/§3.7.3 の gap-free セル内包でなく棄却されたディスク半径方式。テストが後者を仕様として固定

- **場所**: `C:/Users/s1598/strikeout/src/SensorService.Tests/HitEmit/CellResolverTests.cs:76`
- **内容**: docs/03 §3.2.5 は「投影ROIを隙間なく分割したグリッドセルへの内包判定（横断#16の統一結論）」、§3.7.3 は「採点境界はセルとする」と定め、docs/10 は検知アルゴリズム詳細の権威を第3章に置いている。実装は最近傍的中心から hitRadiusPx 円内という s5 方式（CellResolver.cs:130）で、テストはそれを正解として固定している。
- **再現**: 3x3 実config（region 1920×1080, marginPct=0.08, gapPct=0.04, hitRadiusPx=130）でセル寸法は 486.4×273.6px、中心間隔は水平 563.2px。ディスク直径 260px なので水平方向に 303.2px（≈0.99m @306.5px/m）のデッドゾーンが生じ、セル面積に占めるディスク面積は π·130²/(486.4·273.6)=39.9% ＝ 各セルの約60%の領域に当ててもcell=-1（MISS）になる。MidpointBetweenAdjacentCells_IsGutter と PointJustOutsideRadius_IsGutter はこれを『正しい挙動』として固定する。5x5 では hitRadiusPx=78 に対し docs/03 §3.7.2 の合成誤差 82mm（≒29px @356px/m）が判定半径の37%となり、docs/03 §3.7.3 が明示的に警告する『境界球を落とす』状態そのものだが、誤差収支に対するマージンを検証するテストは1件も無い。

## [MEDIUM] E2E は同一ホモグラフィの閉ループでトートロジー。Simulator の DefaultCalibration が config の手写しでドリフト検出なし

- **場所**: `C:/Users/s1598/strikeout/src/Simulator/BallScenario.cs:75`
- **内容**: BallScenario.CreateDefault は SensorService と同一の CellResolver でセル中心 px を求め、同一 homography の逆写像で壁座標へ戻して投球を生成する（BallScenario.cs:171-193）。SensorService はその順写像で必ず元のセル中心へ戻るため『10/10 検出・9セル全部』は構成上の恒真であり、較正が物理的に破綻していても成立する。さらに DefaultCalibration は config/calibration.json のコード内複製で、同期はコメントによる約束のみ。
- **再現**: config/calibration.json の homography を任意の非退化行列（例: 全要素×2、あるいは v 符号を反転）に差し替え、tools/e2e-config/ と Simulator.DefaultCalibration も同じ値にする。壁座標は逆写像で追随するため E2E は依然 10/10 で成功する。逆に config/calibration.json だけを更新して BallScenario.cs:78-83 の複製を更新し忘れると、両者が食い違ったまま dotnet test は全緑（両者の一致を検証するテストが存在しない。ConfigLoaderTests:104-105 は Homography.Length==3 と [2][2]==1.0 しか見ない）。E2E だけが後で不可解に失敗する。

## [MEDIUM] ME(強度付き測距)/q ゲートが実装されておらず、テストが『IntensityQ は null』を期待値として固定している

- **場所**: `C:/Users/s1598/strikeout/src/SensorService.Tests/SensorIO/ScipClientTests.cs:70`
- **内容**: docs/10 §10.1 は confidence を「点数・幅・dr強度・q強度から合成」と定め、docs/03 §3.6.1/§3.9.2 は主コマンドを ME、色別ゲート q_floor(r) を必須設計としているが、ScipCodec に BuildMe が無く ScipClient は BuildMd のみを送る。Confidence.Compute は MeanQ を式から除外している（Confidence.cs:18）。テストはこの欠落を退行として検出するどころか `Assert.Null(frames[0].IntensityQ)` で正解として固定している。
- **再現**: ScipClientTests:70 が IntensityQ==null を主張し、ScipServer.cs:263 は ME を『本シミュレータのスコープ外』として未対応コマンド扱いにする。ConfidenceTests のファクトリ Make(...) は MeanQ:0f 固定（ConfidenceTests.cs:12）で q を一度も変化させないため、confidence 式から q 項が欠けていること自体を検出する手段が無い。docs/10 §10.8 が P0 リスクに挙げる暗色球の未検知（q ゲート依存）は、現状のテストスイートでは一切ガードされていない。implementation-notes.md の Deviations にもこの逸脱の記載が無い。

## [MEDIUM] 同一走査・同一セルの複数クラスタで『dr 最大を採用』(docs/03 §3.3.7) が未実装かつ未カバー

- **場所**: `C:/Users/s1598/strikeout/src/SensorService.Tests/HitEmit/HitEmitterTests.cs:38`
- **内容**: docs/03 §3.3.7 は「同一走査内で同一セルに複数クラスタが入った場合は最も手前（dr 最大）の1つを命中とし、他は近接デバウンス」と定めるが、実装は Program.cs:59 の foreach 順（=クラスタ探索のシード順=ステップ順）で最初に来たクラスタを採用し、後続は Debounce が同時刻差 0 で機械的に棄却する。dr による選択はコード上どこにも無い。
- **再現**: 同一走査（同一 tCaptureMs）で cell 4 に2クラスタを流す: 先に MeanDrMm=100 の小さい方、次に MeanDrMm=800 の手前の方。HitEmitter.Process の1回目が受理され seq を消費し、2回目は Debounce.TryAccept(4, 同一tMs) が diff=0 ≤ 150 で false を返して捨てられる。仕様上採用されるべき dr=800 の方が捨てられる。HitEmitterTests は SameCellWithinDebounceWindow_ReturnsNull で同一の GoodCluster() を2回渡すため、どちらが選ばれたかを原理的に区別できず、この規則を検証するテストが1件も無い。

## [MEDIUM] 前景しきい値 Δr_min が正典 60mm ではなく lightCurtain.offsetFromWallMm(50) に置き換えられ、テストがその結合を仕様として固定

- **場所**: `C:/Users/s1598/strikeout/src/SensorService.Tests/Detection/ForegroundDetectorTests.cs:168`
- **内容**: docs/03 §3.3.3/§3.9.2 の `dr_min_mm: 60`（Δr_min = max(60mm, 4·r_sd)）に対し、実装は据付幾何パラメータである走査面オフセット d を流用して基準値 50mm としている（ForegroundDetector.cs:71、コード自身が『50 mm ≒ docs 既定 60 mm』と代用を認めている）。テストは `offsetFromWallMm` を引数にとって閾値を動かす形で書かれており、この不当な結合を『正しい設計』として固定している。
- **再現**: Extract_DrBelowThreshold_IsNotForeground_AtThresholdIsForeground は dr=49 棄却 / dr=50 受理を主張する。正典どおり 60mm なら dr=50 は棄却されるべきで、このテストは仕様違反を追認している。さらに docs/10 §10.4 が許容する範囲内で config の offsetFromWallMm を 50→80（sensor.json の allowedRangeMm=[50,80] の上限）に変えるだけで、据付位置を変えただけで前景しきい値が 80mm へ跳ね上がり検出感度が 1.6 倍鈍る。SensorTuningConfig に dr_min 用フィールドが存在しない（Configs.cs:31）ため正典値は表現不能で、この退行を検出するテストも存在しない。

## [MEDIUM] 送信先ホストが "127.0.0.1" ハードコードで network.json の bind を無視（唯一の真実源が破れている）

- **場所**: `src/SensorService/Program.cs:35`
- **内容**: Program.cs:35 は `new OscUdpSender("127.0.0.1", configs.Network.Unity.ListenPort)` とホストを固定しており、network.json の unity.bind を読まない。ConfigLoader は unity.bind / sensorService.bind を必須キーとして IPAddress.TryParse まで検証する（ConfigLoader.cs:251-257）のに、値はコード中のどこからも参照されない死んだ設定になっている。OscUdpReceiver.cs:53 も sensorService.bind を無視して IPAddress.Loopback 固定。docs/10 §10.1 は「network.json を唯一の正典とする」と定めており、これに反する。
- **再現**: 手順: config/network.json の unity.bind を "127.0.0.1" → "127.0.0.2" に変更してサービスを起動する。
期待: /hit・/heartbeat が 127.0.0.2:9100 へ送出される（または不整合としてロード時にエラーになる）。
実際: 何のエラーも警告も出ずに 127.0.0.1:9100 へ送出され続ける。さらに起動ログ Program.cs:144 が `SVC: osc tx=127.0.0.1:{ListenPort}` と、設定値ではなくハードコード値を出力するため、運用者はログからも食い違いに気づけない（grep で bind の使用箇所を探しても src/SensorService 配下に 0 件）。

## [MEDIUM] E2E が Simulator と SensorService で同一の CellResolver・同一ホモグラフィを共有しており座標規約を検証しない（既定較正は上下反転している）

- **場所**: `src/Simulator/BallScenario.cs:171`
- **内容**: BallScenario.CreateDefault は投球の壁座標を「SensorService と同じ CellResolver が出したセル中心 px」を「同じホモグラフィの逆行列」で戻して生成する（178-190行）。したがって 2プロセス E2E の 10/10 検出は座標規約の正しさを一切検証しない。実際、既定較正（BallScenario.cs:81 の h[1] = [-0.9, 305.8, 118.7]、config/calibration.json と同値）は壁 y+（上）を投影 v+（下）へ写す上下反転になっているが、E2E は成功してしまう。
- **再現**: 手計算で確認可能。CellResolver の 3x3 セル中心 V は activeRegion(y=60,h=1080), marginPct .08, gapPct .04 より cell0=283.2 / cell6=916.8。
これを h の逆写像で壁面へ戻すと（v = -0.9x + 305.8y + 118.7）、cell0（画面上段左）→ 壁 y ≈ 0.54 m、cell6（画面下段左）→ 壁 y ≈ 2.61 m。
CoordinateMapper.cs:10-12 の規約では壁フレームの y+ は「壁の上方向」（センサーは bottom-center 取付）なので、画面の上段が壁の下方、画面の下段が壁の上方に対応する = 上下反転。正しい規約なら h[1][1] は負でなければならない。
期待: 投影画像で上段の的を狙って当てた球が cell 0–2 として報告される。実際: cell 6–8 として報告される。
それでも tools/run_e2e.ps1:161-169 の「9セル全検出」は合格する。Simulator が同じ反転した逆写像で投球座標を作っているため、反転が相殺されるから。加えて BallScenario.cs:71-97 は calibration.json / targets.json の値をコードへ複製しており（コメントで「更新時は追随させること」と手動同期を要求）、config が唯一の真実源になっていない。

## [MEDIUM] 前景ゲートのしきい値に正典 dr_min_mm=60 ではなく lightCurtain.offsetFromWallMm を流用（据付幾何と検知感度が結合）

- **場所**: `src/SensorService/Detection/ForegroundDetector.cs:71`
- **内容**: Δr_min の基準値として docs/03 §3.9.2 の正典 `dr_min_mm: 60` ではなく、走査面オフセット `lightCurtain.offsetFromWallMm`（config/sensor.json = 50）を流用している。値が正典と不一致（50 ≠ 60）である上、据付幾何パラメータの変更が検知感度を無関係に変えてしまう。config/sensor.json には dr_min_mm 相当のキーが存在しないため、正典値を設定で表現する手段がない。
- **再現**: 手順: config/sensor.json の lightCurtain.offsetFromWallMm を 50 → 80 に変更する（allowedRangeMm=[50,80] 内、docs/10 §10.4 の走査面オフセット許容範囲 50–80mm 内なので据付上は正当な変更）。ConfigLoader は検証を通す（ConfigLoader.cs:262-270）。
期待: 走査面の据付位置を変えただけなので前景判定しきい値は変わらない（正典 Δr_min = max(60mm, 4·r_sd)）。
実際: ForegroundDetector.cs:71 で _baseThresholdMm = 80 となり、104行 `MathF.Max(_baseThresholdMm, 4f * SigmaMm(i))` の下限が 50mm → 80mm へ 60% 上昇する。逆に既定設定のままでも下限は 50mm で、正典の 60mm を満たさない（背景ジッタ棄却が正典より甘い）。
コード自身のコメント（69-71行）が「専用フィールドが無いため近縁な d を採用」と代替であることを認めている。

## [MEDIUM] 前景しきい値 Δr_min の基準に据付パラメータ lightCurtain.offsetFromWallMm を流用しており、正典値 60mm と不一致かつ据付変更で検知感度が変わる

- **場所**: `src/SensorService/Detection/ForegroundDetector.cs:71`
- **内容**: docs/03 §3.3.3 は `Δr_min`（既定 60mm、= max(60mm, 4·r_sd[i])）と定め、§3.9.2 の設定正典も `dr_min_mm: 60` を持つ。実装は専用フィールドが無いことを理由に走査面オフセット d (config/sensor.json lightCurtain.offsetFromWallMm = 50) を基準値に流用しており、正典より 10mm 緩い 50mm で運用される。加えて、この2つは物理的に無関係な量 (d は据付位置、Δr_min は背景ジッタ棄却しきい値) であるため、据付側の変更が検知しきい値を巻き添えにする。
- **再現**: (1) 正典逸脱: 静止壁 (r_sd=0) の背景 3000mm に対し dr=50mm の返りが前景になる (ForegroundDetectorTests.cs:167-180 が `dr = 50 ≥ 50 → 前景` を固定)。センサー確度は ±40mm (docs/03) なので、正典の 60mm では棄却されるジッタが 50mm 運用では通る。(2) 巻き添え: config/sensor.json の allowedRangeMm は [50, 80] で、現地据付公差の範囲で offsetFromWallMm を 80 に変えるのは正当な設定変更だが、その瞬間 Δr_min の基準値も 50→80mm (+60%) に跳ね、背景が近い領域 (面内遠方境界が手前にあるステップ) の弱い命中が dr < 80 で取りこぼされる。設定ファイル上そのような副作用は読み取れない。

## [MEDIUM] Confidence.IdealSpreadMm が直径 50mm 前提だが Cluster.SpreadMm は重心からの最大距離 (半径) — 球らしさ判定が反転している

- **場所**: `src/SensorService/HitEmit/Confidence.cs:27`
- **内容**: Clusterer.BuildFilteredCluster (Clusterer.cs:176-183) の SpreadMm は `max(|p - centroid|)` すなわち重心からの最大距離＝半径である。一方 Confidence は IdealSpreadMm = 50f を『φ5cm 球の理想クラスタ幅』(直径) として `1 - |spread - 50|/100` を計算する。半径量に直径の基準値を当てているため係数2の取り違えとなり、spreadScore が最大になるのは半径 50mm＝差し渡し 100mm の物体、つまりボールの2倍の大きさ (手・拳) である。実球は減点される。
- **再現**: ClustererTests.cs:58 が実測どおり『r=2000mm の隣接3点ボール → SpreadMm ∈ [0,15]』と固定している。この実球で spreadScore = 1 - (50-5.8)/100 = 0.558、confidence = 0.767。同条件の遠域単点ボール (ClustererTests.cs:99 が SpreadMm=0 を固定) は spreadScore = 0.5。対して r=3000mm の手 (差し渡し 100mm → 8点・SpreadMm=50mm) は spreadScore = 1.0 で confidence = 1.000、前腕 (150mm → 11点・SpreadMm=75mm) でも 0.925 となり、遠域の実球 0.725 (r=4800mm, 2点) を上回る。ConfidenceTests.cs:75 の BallLikeSpread_ScoresHigherThanArmLikeSpread は『球=50f / 腕=150f』と置いているが、SpreadMm の実際の意味では 50f 側こそ腕相当であり、テストが誤りを固定化している。

## [MEDIUM] ステップ範囲不一致ラッチから復帰できず、例外メッセージが実装されていない回復手段 (Relearn) を案内している

- **場所**: `C:/Users/s1598/strikeout/src/SensorService/Detection/ForegroundDetector.cs:143`
- **内容**: EnsureModel は初回フレームの StartStep/EndStep を _startStep/_endStep にラッチし、以降不一致なら InvalidOperationException を投げる (160-165行)。その例外メッセージは「センサ設定変更時は Relearn で再学習してください」と案内しているが、Relearn(frames) は _model が非 null の場合 _model.BeginRelearn(frames) を呼ぶだけで (143行)、_model も _startStep/_endStep もリセットしない。したがって案内どおり /bg/relearn を送っても EnsureModel は同じ例外を投げ続ける。ScanFrame の StartStep/EndStep はデバイスのエコーバック由来 (ScipCodec.ParseMdFrame:261-263 → ScipClient.cs:248) であり、要求値ではなく応答値なので、再接続時にデバイスが別範囲をエコーすればラッチと恒久的に食い違う。
- **再現**: 1) SensorService を起動し 0..1080 で背景学習を完了させる。2) 何らかの理由でデバイス (または Simulator) が別ステップ範囲をエコーする状態にする — 例えば Simulator を停止し、--scenario で別レンジを返す構成の SCIP スタブへ再接続させる。ScipCodec 側は echo と距離点数が自己整合していれば正常に通す (ScipCodec.cs:301-309) のでフレーム自体は届く。3) 以降 Extract が毎フレーム InvalidOperationException を投げ、Program.cs:77-81 が「走査フレーム処理に失敗」を 40Hz でログするだけになる。4) 案内どおり Unity から /bg/relearn を送る。5) 期待: 新しいステップ範囲で背景を学習し直して復帰。実際: BeginRelearn はモデル内部を消すだけで _startStep/_endStep のラッチが残るため、EnsureModel が同じ例外を投げ続け永久に復帰しない。State は Streaming・heartbeat も正常のまま命中がゼロになり、20MB のログが回り続ける。復旧はプロセス再起動のみ。

## [MEDIUM] sensor.json の hit.* サブキーが欠落・綴り違いでも 0 として無言で通り、デバウンスと confidence ゲートが丸ごと無効化される

- **場所**: `C:/Users/s1598/strikeout/src/SensorService/Config/ConfigLoader.cs:292`
- **内容**: ConfigLoader は自身のコメント (66-68行) で「bool 等の値型キーは欠落すると既定値へ化けて検出できないため、デシリアライズ前に存在検査する」と述べているが、存在検査はトップレベル 5 キーのみ。hit 配下は RequireNonNegative(cellDebounceMs) / ConfidenceMin ∈ [0,1] / RequireNonNegative(gridOutlierRejectPx) と、いずれも 0 が合法な検証しか持たない。HitConfig は positional record (Configs.cs:41) なので欠落キーは既定 0 になる。さらに SerializerOptions は PropertyNameCaseInsensitive を設定していない (ConfigLoader.cs:53-58) ため、camelCase の綴り違い (例 cellDebounceMS) も未マッチ→0 になる。結果 cellDebounceMs=0 でセルデバウンス無効 (docs/10 §10.4 正典値 150ms)、confidenceMin=0 で確度ゲート無効 (正典値 0.30) が検出されずに通る。heartbeat.intervalMs や clustering.epsMm は RequirePositive で同種のミスを捕捉できているので、hit 節だけが検証の穴になっている。
- **再現**: 1) config/sensor.json の hit 節を `"hit": {}` にする (あるいは cellDebounceMs を cellDebounceMS と綴り違いにする)。2) SensorService を起動する。3) 期待: ConfigLoadException で hit.cellDebounceMs の欠落を報告。実際: 検証を全て通過して起動し、HitEmitter は Debounce(0) + ConfidenceMin=0 で動く。4) 1 球で 1 セルに複数フレーム分の検知が乗ると (Debounce.TryAccept は tMs-last=25 > 0 で全て受理)、docs/10 §10.4 が禁じている二重加点がそのまま /hit として送出される。同時に confidence < 0 が成立しないため、ノイズクラスタも全て命中として Unity へ流れる。ログにも警告は一切出ない。

## [MEDIUM] background.updateRate の許容範囲が ConfigLoader と ForegroundDetector で食い違い、1.0 指定が起動時クラッシュになる

- **場所**: `C:/Users/s1598/strikeout/src/SensorService/Config/ConfigLoader.cs:274`
- **内容**: ConfigLoader は `bg.UpdateRate is <= 0 or > 1` で弾く=許容域 (0, 1]。一方 ForegroundDetector.cs:55 は `is < 0.0 or >= 1.0` で弾く=許容域 [0, 1)。両端で不一致しており、1.0 は ConfigLoader を通過するが ForegroundDetector のコンストラクタで ArgumentException になる。Program.cs:28 の new ForegroundDetector(configs.Sensor) は try/catch の外なので未捕捉例外としてプロセスが落ち、ConfigLoadException が本来提供するはずの「どのファイルのどのキーか」というメッセージ (ConfigLoader.cs:9-25) は一切出ない。逆に 0.0 は ForegroundDetector と BackgroundModel.ApplyEma の設計 (ForegroundDetector.cs:112 の `_emaAlpha > 0.0` ガードで EMA 無効化を明示的にサポート) では正当なのに ConfigLoader が拒否するため設定できない。BackgroundModel.ApplyEma:148 も (0,1) なので、範囲が外れているのは ConfigLoader 側。
- **再現**: 1) config/sensor.json の background.updateRate を 0.002 → 1.0 に変更する。2) SensorService を起動する。3) 期待: ConfigLoadException で「sensor.json: 'background.updateRate' = 1 は …」という設定エラーメッセージ。実際: 検証を通過したあと Program.cs:28 で Unhandled exception: System.ArgumentException: background.updateRate は 0 以上 1 未満が必要です の生スタックトレースを吐いて異常終了する。逆に updateRate を 0 (EMA 追従なし) にすると ConfigLoader が「(0, 1] の範囲でなければなりません」で拒否し、実装が対応している設定を選べない。

## [LOW] MD 要求の走査ステップ範囲が 0..1080 固定で、正典 scan_range 180..900 を満たさず設定でも変更できない

- **場所**: `src/SensorService/Program.cs:36`
- **内容**: Program.cs:36 は `new ScipClient(configs.Network.Sensor, log: ...)` と startStep/endStep を省略して構築するため、ScipClient.cs:46-47 の既定引数 ScipCodec.MinStep=0 / MaxStep=1080（ScipCodec.cs:40,43）が使われ、MD 要求が 270° 全域固定になる。docs/03 §3.9.2 の正典 `scan_range: { start_step: 180, end_step: 900 }`（および §3.6.1 の例 BuildMd(180, 900, ...)）と一致せず、config/*.json のどのキーからも変更できない。
- **再現**: 手順: サービスを起動し、Simulator 側（src/Simulator/ScipServer.cs）が受け取る MD コマンド文字列を確認する。
期待: docs/03 §3.9.2 の scan_range に従い "MD0180090000000\n" 相当（721 ビーム）。
実際: ScipCodec.BuildMd(0, 1080, 0, 0, 0)（ScipClient.cs:228）により "MD0000108000000\n"（1081 ビーム）。
config/network.json の sensor 節にも config/sensor.json にも走査範囲のキーが存在しないため、設定ファイル側で正典値へ寄せることもできない（Contracts/Configs.cs:15-20 SensorNetConfig に該当フィールドなし）。

## [LOW] ME（強度付き測距）を発行しないため q 値の経路が存在せず、docs/10 §10.8 の色別ゲートが実装不能

- **場所**: `src/SensorService/SensorIO/ScipClient.cs:228`
- **内容**: ハンドシェイクで MD（距離のみ）しか発行せず、ScanFrame を 4 引数で生成する（248行）ため IntensityQ が常に null になる。結果として ForegroundPoint.Q ≡ 0、Cluster.MeanQ ≡ 0 となり、docs/03 §3.9.2 の `command: ME` および docs/10 §10.8 の「ME（強度付き測距）の q 値による色別ゲートを設計へ組込む」というデータ経路そのものが欠落している。
- **再現**: 手順: ScipClient.HandshakeAsync（228行）を追う。BuildMd(_startStep, _endStep, 0, 0, 0) のみで ME 相当のコマンド生成関数は ScipCodec に存在しない（BuildBm/BuildQt/BuildMd のみ、ScipCodec.cs:158,161,177）。
連鎖: ScipClient.cs:248 `new ScanFrame(_tick(), frame.StartStep, frame.EndStep, frame.DistanceMm)` → IntensityQ=null → ForegroundDetector.cs:109 `float q = f.IntensityQ is { } intensity ? intensity[i] : 0f` で常に 0 → Clusterer.cs:171,202 で MeanQ=0 → Confidence.cs:18 が「ME 未使用時に 0 のため既定合成には含めない」と q 項を除外。
期待: docs/10 §10.8 の P0 隣接リスク（暗色球が反射不足で未検知）を検出・緩和するための q 値がイベント経路に流れること。実際: 反射強度は一度もセンサーから取得されず、色別 q ゲートは実装以前にデータが存在しない。

## [LOW] CalibrationExampleTests の往復・再フィット検証は構成上の恒真（トートロジー）

- **場所**: `C:/Users/s1598/strikeout/src/SensorService.Tests/Transform/CalibrationExampleTests.cs:118`
- **内容**: FitInverse(forward) は forward 自身の厳密対応点から逆写像をフィットしている（52-66行）。その逆写像で px→壁面に戻し、再び forward で px に戻して一致を主張する `RealCalibration_ReferencePixels_MapToPlausibleWallRegionAndRoundTrip`(118-120行) と `RealCalibration_DltRefit_...ReproducesHomography`(140-151行) は、任意の非退化ホモグラフィで必ず成立し、実 calibration.json の中身を一切検証していない。
- **再現**: calibration.json の homography を任意の非退化行列（例: [[1,0,0],[0,1,0],[0,0,1]] や [[999,0,-5000],[0,-999,7000],[0,0,1]]）に差し替えても、FitInverse がその行列の厳密逆を返すため両テストとも合格する。テスト自身のコメント（142行『厳密対応点による再フィットは元の homography と同じ射影を与える』）が恒真であることを認めている。実データを読み込むテストクラスでありながら、実データ固有の性質を1つも検証していない。

## [LOW] SCIP 受信ブロックの行数・行長に上限がなく、誤った接続先や暴走デバイスでメモリが際限なく伸びる

- **場所**: `C:/Users/s1598/strikeout/src/SensorService/SensorIO/ScipClient.cs:271`
- **内容**: ReadNonEmptyBlockAsync は空行が来るまで lines に無制限に積み、LineReader は LF が現れない限り _buffer を倍々に Array.Resize し続ける (346-378行)。ScipCodec は MaxDataCharsPerLine=64 という行長上限を定義している (ScipCodec.cs:46) のに、受信側ではこれも行数上限も一切強制していない。SCIP として不正な相手 (別サービスが同ポートに居る、host/port の設定ミス) に当たった場合、プロトコル例外で Error→再接続に落ちるのではなく、メモリを食い潰す方向へ振れる。
- **再現**: 1) config/network.json の sensor.host/port を、TCP は accept するが LF なしのバイト列を延々送ってくるエンドポイントに向ける (例: 別デバイスのバイナリストリーム、あるいは `nc -l` に /dev/zero を流す)。2) SensorService を起動する。3) 期待: 一定サイズを超えた時点で ScipProtocolException を投げ、SetState(Error) → backoff → 再接続 に落ちる。実際: LineReader._buffer が 4096 から倍々に伸び続け、あるいは lines が積み上がり続けて、プロトコルエラーにならないままプロセスのメモリが単調増加し、最終的に OutOfMemoryException で落ちる。

## [LOW] セルデバウンスがちょうど 150ms 後の命中を棄却する（境界が正典のクールダウン解釈および兄弟実装と不一致）

- **場所**: `src/SensorService/HitEmit/Debounce.cs:40`
- **内容**: TryAccept は `tMs - last <= WindowMs` で棄却するため、前回受理からちょうど 150ms 後の再命中を落とす。docs/10 §10.4 は「セル命中クールダウン 150 ms」であり、150ms 経過時点ではクールダウンが明けている解釈が自然。兄弟実装 src/Strikeout.SensorService/Debounce/CellDebouncer.cs:42 は `elapsedMs < _debounceMs` で 150ms ちょうどを受理しており、同一リポジトリ内の 2 実装で境界の振る舞いが食い違っている。
- **再現**: 手順: var d = new Debounce(150); d.TryAccept(4, 1000) → true; d.TryAccept(4, 1150) を呼ぶ。
期待: true（150ms のクールダウンが満了しているため受理）。
実際: false（1150-1000 = 150 <= 150 で棄却）。
テストは境界を通っていない: SensorService.Tests/HitEmit/HitEmitterTests.cs:45 は 1_151（151ms）のみ、DebounceTests も 150 ちょうどのケースを持たないため、この不一致は全 312 件のテストで捕捉されない。

## [LOW] デバウンス境界がちょうど 150ms を棄却（docs/03 §3.3.6 は「未満」）。テストが off-by-one を仕様として固定

- **場所**: `C:/Users/s1598/strikeout/src/SensorService.Tests/HitEmit/DebounceTests.cs:28`
- **内容**: docs/03 §3.3.6 の除去条件は「同一セルで直前ヒットから T_debounce 未満」＝ 差がちょうど 150ms なら受理されるべきだが、Debounce.TryAccept は `tMs - last <= WindowMs` で棄却する（Debounce.cs:40）。テスト `SecondHit_AtExactWindowBoundary_IsRejected` がこの棄却を正解として固定している。
- **再現**: cell=4 に t=1000 と t=1150 で命中を与えると2件目が棄却される。仕様上は 150ms 未満のみ棄却なので受理が正しい。同一プロジェクト内でも implementation-notes.md D-8 はコンボ窓について『2.0s 以内 = 差 2000ms ちょうどは継続』と逆の境界解釈を採っており、境界規約が統一されていない。HitEmitterTests:45 も 1_151 を使って 1_150 の挙動を避けているため、境界の誤りが露見しない。



