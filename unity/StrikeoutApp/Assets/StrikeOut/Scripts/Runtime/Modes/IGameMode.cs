using System;
using StrikeOut.Core;
using StrikeOut.Domain;

namespace StrikeOut.Modes
{
    /// <summary>モード終了理由 (docs/05 §5.5 各モードの終了条件)。</summary>
    public enum ModeEndReason
    {
        /// <summary>未終了。</summary>
        None,

        /// <summary>全的消灯 = オールクリア (モード1/2)。</summary>
        AllClear,

        /// <summary>残球 0 (モード1/2)。</summary>
        OutOfBalls,

        /// <summary>全問出題終了 (モード3)。</summary>
        AllPrompts,

        /// <summary>制限時間切れ (モード4 / 時限モード5)。</summary>
        TimeUp,
    }

    /// <summary>
    /// ゲームモードの共通契約 (docs/05 §5.5)。
    /// 判定は app 側の共通経路 1 箇所 (Judge.Resolve) が行い、モードは判定済みの
    /// <see cref="HitJudged"/> を受け取る (モードは Judge を直接呼ばない)。
    /// 時刻・乱数は注入し、コルーチンを使わない (docs/05 §5.4.1 のテスト可能性要件)。
    ///
    /// 呼び出し契約 (app 側):
    /// - 毎フレーム、受信イベントを seq 順に 1 件ずつ Judge.Resolve → OnJudged で渡し切ってから
    ///   Tick を 1 回呼ぶ (モード3 の「タイムアウト時刻以前の命中優先」等はこの順序を前提とする)。
    /// - dtSec は直前 Tick からの nowMs 差と整合させる (時限モードは両方の時間台帳を進めるため)。
    /// - IsFinished == true を検知したら Play → Result へ遷移し、以後 OnJudged / Tick を呼ばない。
    /// - セル クールダウン台帳 (TargetGrid.MarkHit) はモード側 (基底 OnJudged) が更新する。
    ///   app 側で重複して MarkHit しないこと (同値上書きのため実害はないが二重管理を避ける)。
    /// </summary>
    public interface IGameMode
    {
        /// <summary>担当モード (session.Mode と一致していること)。</summary>
        GameModeId Id { get; }

        /// <summary>終了条件成立済みか (成立後の OnJudged / Tick は無視される)。</summary>
        bool IsFinished { get; }

        /// <summary>終了理由 (未終了は None)。</summary>
        ModeEndReason EndReason { get; }

        /// <summary>セッション開始。session/grid は app が正準ファクトリで生成して渡す。</summary>
        void Start(GameSession session, TargetGrid grid, long nowMs);

        /// <summary>判定済み命中イベントの反映 (球消費・加点・的状態遷移)。</summary>
        void OnJudged(in HitJudged judged, long nowMs);

        /// <summary>毎フレームの時間進行 (タイマー・再点灯・タイムアウト処理)。</summary>
        void Tick(long nowMs, float dtSec);
    }

    /// <summary>
    /// モード実装の共通基盤: 開始検証・終了後の余剰イベント破棄 (docs/05 §5.5.1 端ケース)・
    /// セル クールダウン台帳更新・SessionUpdated 発行・コンボ窓の遅延解除。
    /// </summary>
    public abstract class GameModeBase : IGameMode
    {
        private bool _started;
        private int _lastWholeSecond = int.MinValue;   // 時限 HUD の秒単位更新用

        protected EventBus Bus { get; }
        protected GameSession Session { get; private set; }
        protected TargetGrid Grid { get; private set; }

        public GameModeId Id { get; }
        public bool IsFinished { get; private set; }
        public ModeEndReason EndReason { get; private set; }

        protected GameModeBase(GameModeId id, EventBus bus)
        {
            Bus = bus ?? throw new ArgumentNullException(nameof(bus));
            Id = id;
        }

        public void Start(GameSession session, TargetGrid grid, long nowMs)
        {
            Session = session ?? throw new ArgumentNullException(nameof(session));
            Grid = grid ?? throw new ArgumentNullException(nameof(grid));
            if (session.Mode != Id)
                throw new ArgumentException($"session.Mode={session.Mode} はモード {Id} と不一致", nameof(session));

            IsFinished = false;
            EndReason = ModeEndReason.None;
            _lastWholeSecond = int.MinValue;
            _started = true;

            OnStart(nowMs);
            PublishSession();
        }

        public void OnJudged(in HitJudged judged, long nowMs)
        {
            EnsureStarted();
            if (IsFinished) return;   // 終了確定後の余剰イベントは破棄 (§5.5.1 / §5.5.5 端ケース)

            // クールダウン・コンボ基準は走査確定時刻 t_capture_ms (不正値のみ受信時刻で代用 = Judge と同規則)。
            long tMs = judged.Raw.TCaptureMs > 0 ? judged.Raw.TCaptureMs : nowMs;
            if (!ShouldAccept(judged, tMs)) return;

            var kind = judged.Result.Kind;
            if (kind == HitJudgeKind.Hit || kind == HitJudgeKind.HitDead)
                Grid.MarkHit(judged.Result.TargetId, tMs);   // Judge は純関数のため台帳更新は本層の責務

            OnJudgedCore(judged, tMs, nowMs);
            PublishSession();
        }

        public void Tick(long nowMs, float dtSec)
        {
            EnsureStarted();
            if (IsFinished) return;
            if (dtSec < 0f)
                throw new ArgumentOutOfRangeException(nameof(dtSec), dtSec, "経過時間は 0 以上");

            Session.ExpireCombo(nowMs);   // コンボ窓 2.0s 超過の遅延解除 (HUD 表示同期)
            OnTickCore(nowMs, dtSec);
            if (!IsFinished && Session.IsTimed) PublishSessionOnSecondChange();
        }

        // ---- 派生モードのフック ----

        /// <summary>開始処理 (グリッド検証・的初期化・モード固有状態の準備)。</summary>
        protected abstract void OnStart(long nowMs);

        /// <summary>判定反映 (tMs = 走査確定時刻, nowMs = フレーム時刻)。</summary>
        protected abstract void OnJudgedCore(in HitJudged judged, long tMs, long nowMs);

        /// <summary>時間進行 (既定は何もしない)。</summary>
        protected virtual void OnTickCore(long nowMs, float dtSec) { }

        /// <summary>受理判定 (モード4 の timeUp 境界、モード5 のクリア同走査破棄など)。false で完全無視。</summary>
        protected virtual bool ShouldAccept(in HitJudged judged, long tMs) => true;

        // ---- 共通ヘルパー ----

        /// <summary>終了確定。以後の OnJudged / Tick は無視される。</summary>
        protected void Finish(ModeEndReason reason)
        {
            if (IsFinished) return;
            if (reason == ModeEndReason.None)
                throw new ArgumentOutOfRangeException(nameof(reason), reason, "終了理由に None は指定できない");
            IsFinished = true;
            EndReason = reason;
            PublishSession();
        }

        /// <summary>的状態を変更し TargetChanged を発行する。</summary>
        protected void SetTargetState(int targetId, TargetState state)
        {
            Grid.SetState(targetId, state);
            Bus.Publish(new TargetChanged(targetId, state));
        }

        /// <summary>全的を指定状態に初期化し、各的の TargetChanged を発行する。</summary>
        protected void ResetAllTargets(TargetState state)
        {
            Grid.ResetAll(state);
            for (int id = 1; id <= Grid.Count; id++)
                Bus.Publish(new TargetChanged(id, state));
        }

        /// <summary>セッションスナップショットを発行する (HUD 更新トリガ)。</summary>
        protected void PublishSession()
        {
            Bus.Publish(new SessionUpdated(Session.ToSnapshot()));
        }

        /// <summary>グリッド形状の検証 (Start 時)。</summary>
        protected void RequireGrid(Acceptance acceptance, int count)
        {
            if (Grid.Acceptance != acceptance || Grid.Count != count)
                throw new ArgumentException(
                    $"モード {Id} は {acceptance}/{count}的 のグリッドが必要 (実際: {Grid.Acceptance}/{Grid.Count}的)");
        }

        /// <summary>時限セッションであることの検証 (Start 時)。</summary>
        protected void RequireTimed(bool timed)
        {
            if (Session.IsTimed != timed)
                throw new ArgumentException(
                    $"モード {Id} は timed={timed} のセッションが必要 (実際: {Session.IsTimed})");
        }

        private void EnsureStarted()
        {
            if (!_started)
                throw new InvalidOperationException($"モード {Id} は未開始 (Start を先に呼ぶこと)");
        }

        private void PublishSessionOnSecondChange()
        {
            int whole = (int)Math.Ceiling(Session.TimeLeftSec);
            if (whole == _lastWholeSecond) return;
            _lastWholeSecond = whole;
            PublishSession();
        }
    }
}
