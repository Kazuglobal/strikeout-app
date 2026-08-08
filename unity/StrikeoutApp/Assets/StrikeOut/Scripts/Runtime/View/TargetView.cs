using StrikeOut.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StrikeOut.View
{
    /// <summary>
    /// 的 1 個の表示 (docs/05 §5.4.7 色覚安全パレット+形状二重符号化)。
    /// 状態は GridView から SetVisualState/SetDesignated/SetBonus で受動的に与えられる。
    /// 脈動・明滅はすべて 3Hz 以下 (光感受性配慮)。演出のみ Time 使用可の規約に従う。
    /// </summary>
    public sealed class TargetView : MonoBehaviour
    {
        private const float ActivePulseHz = 1.2f;      // 同心リング脈動
        private const float DesignatedPulseHz = 1.5f;  // 拡大脈動 (≤3Hz)
        private const float SpawnDurationSec = 0.25f;
        private const float HitShrinkDurationSec = 0.2f;

        public int TargetId { get; private set; }
        public TargetState State { get; private set; } = TargetState.Hidden;
        public bool IsDesignated { get; private set; }
        public bool IsBonus { get; private set; }

        private ViewSprites _sprites;
        private Image _image;
        private TextMeshProUGUI _numberLabel;
        private RectTransform _rt;
        private float _baseDiameterPx;
        private float _sizeScale = 1f;
        private float _stateChangedTime;

        /// <summary>生成直後に GridView から呼ぶ。drawRadiusPx は基準 (Normal=100%) の描画半径。</summary>
        public void Initialize(int targetId, float drawRadiusPx, ViewSprites sprites)
        {
            if (sprites == null) throw new System.ArgumentNullException(nameof(sprites));
            TargetId = targetId;
            _sprites = sprites;
            _baseDiameterPx = drawRadiusPx * 2f;
            _rt = (RectTransform)transform;

            _image = gameObject.GetComponent<Image>();
            if (_image == null) _image = gameObject.AddComponent<Image>();
            _image.raycastTarget = false;

            // 指定ターゲット用の番号ラベル (DESIGNATED 時のみ表示)
            _numberLabel = UiBuilder.CreateTextAt(transform, "Number", Vector2.zero,
                new Vector2(_baseDiameterPx, _baseDiameterPx), targetId.ToString(), drawRadiusPx * 0.9f,
                ViewPalette.TextPrimary);
            var numRt = (RectTransform)_numberLabel.transform;
            numRt.anchorMin = numRt.anchorMax = new Vector2(0.5f, 0.5f);
            numRt.pivot = new Vector2(0.5f, 0.5f);
            numRt.anchoredPosition = Vector2.zero;
            _numberLabel.gameObject.SetActive(false);

            ApplyVisual();
        }

        /// <summary>難易度による的サイズ倍率 (Hard=0.70 等, docs/10 §10.4)。</summary>
        public void SetSizeScale(float scale)
        {
            _sizeScale = Mathf.Clamp(scale, 0.1f, 3f);
            ApplyVisual();
        }

        /// <summary>TargetChanged イベントの反映 (GridView から)。</summary>
        public void SetVisualState(TargetState state)
        {
            if (State == state) return;
            State = state;
            _stateChangedTime = Time.time;
            ApplyVisual();
        }

        /// <summary>モード3: 指定ターゲット表示 (橙二重輪郭+番号)。</summary>
        public void SetDesignated(bool designated)
        {
            if (IsDesignated == designated) return;
            IsDesignated = designated;
            ApplyVisual();
        }

        /// <summary>モード4等: ボーナス的 (金・星型縁取り)。</summary>
        public void SetBonus(bool bonus)
        {
            if (IsBonus == bonus) return;
            IsBonus = bonus;
            ApplyVisual();
        }

        private void ApplyVisual()
        {
            if (_image == null || _sprites == null) return;

            var visible = State != TargetState.Hidden;
            _image.enabled = visible;
            if (_numberLabel != null)
                _numberLabel.gameObject.SetActive(visible && IsDesignated && State != TargetState.Extinguished);
            if (!visible) return;

            var style = ResolveStyle();
            _image.sprite = _sprites.Target(style);
            // EXTINGUISHED は半透明化 (docs/05 §5.4.7 追加符号)
            var alpha = style == TargetVisualStyle.Extinguished ? 0.55f : 1f;
            _image.color = new Color(1f, 1f, 1f, alpha);
            _rt.sizeDelta = new Vector2(_baseDiameterPx * _sizeScale, _baseDiameterPx * _sizeScale);
            _rt.localScale = Vector3.one;
        }

        private TargetVisualStyle ResolveStyle()
        {
            if (State == TargetState.Extinguished) return TargetVisualStyle.Extinguished;
            if (IsDesignated) return TargetVisualStyle.Designated;
            if (IsBonus) return TargetVisualStyle.Bonus;
            return TargetVisualStyle.Active;
        }

        private void Update()
        {
            if (_image == null || !_image.enabled) return;
            var elapsed = Time.time - _stateChangedTime;
            switch (State)
            {
                case TargetState.Spawning:
                case TargetState.Respawning:
                {
                    // スケールイン (0→1)
                    var t = Mathf.Clamp01(elapsed / SpawnDurationSec);
                    _rt.localScale = Vector3.one * Mathf.SmoothStep(0f, 1f, t);
                    break;
                }
                case TargetState.HitAnim:
                {
                    // 短い収縮 (割れ演出本体は EffectsView 側)
                    var t = Mathf.Clamp01(elapsed / HitShrinkDurationSec);
                    _rt.localScale = Vector3.one * Mathf.Lerp(1f, 0.75f, t);
                    break;
                }
                case TargetState.Active:
                {
                    var hz = IsDesignated ? DesignatedPulseHz : ActivePulseHz;
                    var amp = IsDesignated ? 0.10f : 0.05f;
                    var s = 1f + amp * (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * hz * Time.time));
                    _rt.localScale = Vector3.one * s;
                    break;
                }
                default:
                    _rt.localScale = Vector3.one;
                    break;
            }
        }
    }
}
