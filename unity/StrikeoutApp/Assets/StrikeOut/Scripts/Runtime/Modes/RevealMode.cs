using System;
using System.Collections.Generic;
using StrikeOut.Core;
using StrikeOut.Domain;

namespace StrikeOut.Modes
{
    /// <summary>
    /// モード5: イラスト出現 (docs/05 §5.5.5)。5×5=25 タイルのシャッターを命中で除去し、
    /// 背後の隠しイラストを漸次出現させる。複数人は匿名協力 (チーム合算)。
    /// endless はクリアで次のイラストへ、timed は制限時間内のリビール率を競う。
    /// </summary>
    public sealed class RevealMode : GameModeBase
    {
        public const string LayoutId = "5x5";

        /// <summary>隠しイラストの正準素材キー (docs/10 §10.4)。</summary>
        public static readonly string[] DefaultRevealSets =
        {
            "dinosaur", "monster", "meteor", "volcano", "robot",
        };

        private readonly IRng _rng;
        private readonly string[] _sets;
        private readonly bool _endless;
        private readonly List<string> _queue = new List<string>();   // 無重複巡回キュー

        private long _clearScanMs;   // 完成が確定した走査時刻 (同走査の余剰命中を破棄)

        /// <summary>現在の隠しイラストのキー。</summary>
        public string CurrentSetId { get; private set; }

        /// <summary>完成させたイラスト枚数。</summary>
        public int ClearedArtCount { get; private set; }

        /// <summary>除去済みタイル数 (現在のイラスト)。</summary>
        public int RemovedTiles => Grid.CountInState(TargetState.Extinguished);

        /// <param name="endless">true=クリアで次イラストへ連続 / false=時限 (制限時間内の最大リビール率)。</param>
        public RevealMode(EventBus bus, IRng rng, bool endless = true, IReadOnlyList<string> sets = null)
            : base(GameModeId.Reveal, bus)
        {
            _rng = rng ?? throw new ArgumentNullException(nameof(rng), "イラスト巡回の決定性のため IRng が必要");
            _endless = endless;

            var source = sets ?? DefaultRevealSets;
            if (source.Count == 0)
                throw new ArgumentException("隠しイラストは 1 種以上必要", nameof(sets));
            _sets = new string[source.Count];
            for (int i = 0; i < source.Count; i++) _sets[i] = source[i];
        }

        protected override void OnStart(long nowMs)
        {
            RequireGrid(Acceptance.Rect, 25);
            RequireTimed(!_endless);

            ClearedArtCount = 0;
            _clearScanMs = long.MinValue;
            _queue.Clear();
            CurrentSetId = null;
            LoadNextArt();
        }

        /// <summary>完成が確定した走査の余剰命中は破棄する (§5.5.5 端ケース)。</summary>
        protected override bool ShouldAccept(in HitJudged judged, long tMs) => tMs != _clearScanMs;

        protected override void OnJudgedCore(in HitJudged judged, long tMs, long nowMs)
        {
            var outcome = Session.ApplyJudge(judged.Result, tMs);
            if (!outcome.IsHit) return;

            Session.AddScore(Scoring.Mode5TileScore(outcome.ComboMultiplier));
            SetTargetState(judged.Result.TargetId, TargetState.Extinguished);
            Bus.Publish(new RevealProgress(CurrentSetId, RemovedTiles, Grid.Count));

            if (!Grid.AllInState(TargetState.Extinguished)) return;

            // 1 枚完成。
            _clearScanMs = tMs;
            ClearedArtCount++;
            Session.AddScore(Scoring.Mode5ClearBonus);

            if (_endless)
            {
                LoadNextArt();   // エンドレス: 次のイラストへ差し替えて継続
            }
            else
            {
                Session.AddScore(Scoring.Mode5TimeBonus(Session.TimeLeftSec));
                Finish(ModeEndReason.AllClear);
            }
        }

        protected override void OnTickCore(long nowMs, float dtSec)
        {
            if (_endless) return;

            Session.AdvanceTime(dtSec);
            if (!Session.IsTimeUp) return;

            // 時間切れ: 未完成のリビール率をスコアへ反映済みの状態で終了する
            // (タイル除去分は都度加点済み。残時間ボーナスは 0)。
            Finish(ModeEndReason.TimeUp);
        }

        /// <summary>無重複キューから次のイラストを取り出し、全タイルをシャッターで覆い直す。</summary>
        private void LoadNextArt()
        {
            if (_queue.Count == 0) RefillQueue();

            CurrentSetId = _queue[0];
            _queue.RemoveAt(0);

            ResetAllTargets(TargetState.Active);
            _clearScanMs = long.MinValue;
            Bus.Publish(new RevealProgress(CurrentSetId, 0, Grid.Count));
        }

        /// <summary>全素材をシャッフルしてキューへ補充する (直前のイラストとの連続を避ける)。</summary>
        private void RefillQueue()
        {
            _queue.AddRange(_sets);

            // Fisher-Yates (IRng 注入で決定的)。
            for (int i = _queue.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (_queue[i], _queue[j]) = (_queue[j], _queue[i]);
            }

            if (_sets.Length > 1 && _queue[0] == CurrentSetId)
            {
                (_queue[0], _queue[_queue.Count - 1]) = (_queue[_queue.Count - 1], _queue[0]);
            }
        }
    }
}
