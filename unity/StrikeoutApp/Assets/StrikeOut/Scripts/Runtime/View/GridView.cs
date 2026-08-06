using System;
using System.Collections.Generic;
using StrikeOut.Core;
using UnityEngine;

namespace StrikeOut.View
{
    /// <summary>グリッド種別。</summary>
    public enum GridKind
    {
        None,
        Grid3x3,   // モード1–4 (docs/05 §5.2.2)
        Grid5x5,   // モード5 (docs/05 §5.2.3)
    }

    /// <summary>
    /// 的グリッドの表示。TargetChanged / PromptChanged を購読し的の見た目を同期する受動ビュー。
    /// レイアウト構築 (3×3/5×5) は app 側の指揮で BuildGrid* を呼ぶ。
    /// </summary>
    public sealed class GridView : MonoBehaviour
    {
        private readonly List<TargetView> _targets = new List<TargetView>();
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();
        private ViewSprites _sprites;
        private int _designatedId;

        public GridKind Kind { get; private set; } = GridKind.None;
        public IReadOnlyList<TargetView> Targets => _targets;

        /// <summary>ViewFactory から一度だけ呼ぶ。</summary>
        public void Initialize(EventBus bus, ViewSprites sprites)
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (sprites == null) throw new ArgumentNullException(nameof(sprites));
            _sprites = sprites;
            _subscriptions.Add(bus.Subscribe<TargetChanged>(OnTargetChanged));
            _subscriptions.Add(bus.Subscribe<PromptChanged>(OnPromptChanged));
        }

        /// <summary>3×3 グリッドを構築する。sizeScale は難易度による的サイズ倍率 (Hard=0.70 等)。</summary>
        public void BuildGrid3x3(float sizeScale = 1f)
        {
            Clear();
            Kind = GridKind.Grid3x3;
            for (var id = 1; id <= ViewLayout.Grid3Cols * ViewLayout.Grid3Rows; id++)
                CreateTarget(id, ViewLayout.Grid3Center(id), ViewLayout.Grid3DrawRadius, sizeScale);
        }

        /// <summary>5×5 グリッドを構築する (モード5, 視覚半径 75px)。</summary>
        public void BuildGrid5x5()
        {
            Clear();
            Kind = GridKind.Grid5x5;
            for (var id = 1; id <= ViewLayout.Grid5Cols * ViewLayout.Grid5Rows; id++)
                CreateTarget(id, ViewLayout.Grid5Center(id), ViewLayout.Grid5DrawRadius, 1f);
        }

        /// <summary>全ての的を除去する。</summary>
        public void Clear()
        {
            foreach (var t in _targets)
            {
                if (t != null) UiBuilder.SafeDestroy(t.gameObject);
            }
            _targets.Clear();
            _designatedId = 0;
            Kind = GridKind.None;
        }

        /// <summary>全的の初期状態を一括設定する (READY 時など)。</summary>
        public void SetAllStates(TargetState state)
        {
            foreach (var t in _targets)
            {
                if (t != null) t.SetVisualState(state);
            }
        }

        /// <summary>ボーナス的の指定 (モード4 等)。TargetChanged では運べないため明示 API。</summary>
        public void SetBonus(int targetId, bool bonus)
        {
            var t = Find(targetId);
            if (t != null) t.SetBonus(bonus);
        }

        public void Show() => gameObject.SetActive(true);
        public void Hide() => gameObject.SetActive(false);

        private void CreateTarget(int id, Vector2 designCenter, float drawRadius, float sizeScale)
        {
            var go = new GameObject($"Target_{id}", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(transform, false);
            UiBuilder.SetCentered(rt, designCenter, new Vector2(drawRadius * 2f, drawRadius * 2f));
            var view = go.AddComponent<TargetView>();
            view.Initialize(id, drawRadius, _sprites);
            view.SetSizeScale(sizeScale);
            view.SetVisualState(TargetState.Active);
            _targets.Add(view);
        }

        private TargetView Find(int targetId)
        {
            // 的は id 昇順で生成されるが、頑健性のため線形探索 (最大25個)
            foreach (var t in _targets)
            {
                if (t != null && t.TargetId == targetId) return t;
            }
            return null;
        }

        private void OnTargetChanged(TargetChanged e)
        {
            var t = Find(e.TargetId);
            if (t == null) return; // グリッド未構築/範囲外は無視 (落とさない)
            t.SetVisualState(e.State);
        }

        private void OnPromptChanged(PromptChanged e)
        {
            if (_designatedId == e.TargetId) return;
            var prev = Find(_designatedId);
            if (prev != null) prev.SetDesignated(false);
            var next = Find(e.TargetId);
            if (next != null) next.SetDesignated(true);
            _designatedId = e.TargetId;
        }

        private void OnDestroy()
        {
            foreach (var s in _subscriptions) s?.Dispose();
            _subscriptions.Clear();
        }
    }
}
