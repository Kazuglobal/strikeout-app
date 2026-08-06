using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.HitEmit;

/// <summary>
/// <see cref="IHitEmitter"/> 実装。<see cref="CellResolver"/> (セル帰属) → <see cref="Confidence"/> (確度受理)
/// → <see cref="Debounce"/> (セル単位 150ms) を合成し、ICD (docs/10 §10.1) 準拠の <see cref="HitEventOut"/> を生成する。
/// <para>
/// 破棄規則 (null を返す):
/// <list type="number">
///   <item>activeRegionPx の外へ gridOutlierRejectPx を超えて外れた点 (領域大外れ)。</item>
///   <item>confidence &lt; confidenceMin (docs/10 §10.4 = 0.30)。</item>
///   <item>同一セル (ガター -1 含む) のデバウンス窓内の再命中。</item>
/// </list>
/// 破棄されたイベントは Seq を消費せず、デバウンス窓も更新しない。
/// Seq は受理イベントのみに 0 起点で単調増加に付与し、レイアウト切替でもリセットしない (欠番検知のため)。
/// </para>
/// <para>
/// スレッド安全: Process / SetLayout はロックで直列化される。SetLayout はデバウンス履歴を破棄する
/// (レイアウトが変わるとセル番号の意味が変わるため)。
/// </para>
/// </summary>
public sealed class HitEmitter : IHitEmitter
{
    /// <summary>既定レイアウトID (モード1–4 = 3×3)。</summary>
    public const string DefaultLayoutId = "3x3";

    private readonly object _gate = new();
    private readonly TargetsConfig _targets;
    private readonly HitConfig _hit;
    private readonly ActiveRegionConfig _activeRegion;

    private CellResolver _resolver;
    private Debounce _debounce;
    private int _nextSeq;
    private string _layoutId;
    private float _targetSizePct;

    /// <param name="targets">的レイアウト定義 (targets.json)。</param>
    /// <param name="hit">命中判定チューニング (sensor.json hit: debounce/confidenceMin/gridOutlierRejectPx)。</param>
    /// <param name="activeRegion">有効表示帯 (calibration.json projector.activeRegionPx)。</param>
    /// <param name="layoutId">初期レイアウトID (既定 "3x3")。</param>
    /// <param name="targetSizePct">初期の的サイズ倍率 (既定 1.0)。</param>
    /// <exception cref="ArgumentNullException">targets / hit / activeRegion / layoutId が null。</exception>
    /// <exception cref="ArgumentException">layoutId 未定義、またはレイアウト値が不正。</exception>
    /// <exception cref="ArgumentOutOfRangeException">hit の各値・targetSizePct が範囲外。</exception>
    public HitEmitter(
        TargetsConfig targets,
        HitConfig hit,
        ActiveRegionConfig activeRegion,
        string layoutId = DefaultLayoutId,
        float targetSizePct = 1.0f)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(hit);
        ArgumentNullException.ThrowIfNull(activeRegion);
        if (targets.Layouts is null || targets.Layouts.Count == 0)
            throw new ArgumentException("targets.Layouts が空です。", nameof(targets));
        if (hit.CellDebounceMs < 0)
            throw new ArgumentOutOfRangeException(nameof(hit), hit.CellDebounceMs, "cellDebounceMs は 0 以上が必要です。");
        if (hit.ConfidenceMin is < 0 or > 1 || double.IsNaN(hit.ConfidenceMin))
            throw new ArgumentOutOfRangeException(nameof(hit), hit.ConfidenceMin, "confidenceMin は [0, 1] が必要です。");

        _targets = targets;
        _hit = hit;
        _activeRegion = activeRegion;
        _resolver = BuildResolver(layoutId, targetSizePct);
        _debounce = new Debounce(hit.CellDebounceMs);
        _layoutId = layoutId;
        _targetSizePct = targetSizePct;
    }

    /// <summary>現在のレイアウトID。</summary>
    public string LayoutId
    {
        get { lock (_gate) return _layoutId; }
    }

    /// <summary>現在の的サイズ倍率。</summary>
    public float TargetSizePct
    {
        get { lock (_gate) return _targetSizePct; }
    }

    /// <inheritdoc/>
    public void SetLayout(string layoutId, float targetSizePct)
    {
        // 検証と構築はロック外 (失敗時は現行レイアウトを維持)
        var resolver = BuildResolver(layoutId, targetSizePct);
        lock (_gate)
        {
            _resolver = resolver;
            // セル番号の意味が変わるためデバウンス履歴を破棄する (Seq は継続)
            _debounce = new Debounce(_hit.CellDebounceMs);
            _layoutId = layoutId;
            _targetSizePct = targetSizePct;
        }
    }

    /// <inheritdoc/>
    public HitEventOut? Process(Cluster cluster, WallPointMm wall, ProjPx px, long tCaptureMs)
    {
        ArgumentNullException.ThrowIfNull(cluster);
        if (!float.IsFinite(wall.XMm) || !float.IsFinite(wall.YMm))
            throw new ArgumentOutOfRangeException(nameof(wall), wall, "壁面座標が有限値ではありません。");

        // 純関数のためロック外で算出 (px の有限性検証は CellResolver.Resolve 内)
        var confidence = Confidence.Compute(cluster);

        lock (_gate)
        {
            var cell = _resolver.Resolve(px);
            if (cell is null)
                return null; // 領域大外れ → イベント破棄

            if (confidence < _hit.ConfidenceMin)
                return null; // 確度不足 → 破棄 (デバウンス窓は更新しない)

            if (!_debounce.TryAccept(cell.Value, tCaptureMs))
                return null; // セル単位デバウンス棄却

            var seq = _nextSeq;
            _nextSeq++;

            return new HitEventOut(
                Seq: seq,
                TCaptureMs: tCaptureMs,
                U: RoundToInt(px.U),
                V: RoundToInt(px.V),
                XWallMm: RoundToInt(wall.XMm),
                YWallMm: RoundToInt(wall.YMm),
                Cell: cell.Value,
                ClusterSize: cluster.Size,
                Confidence: confidence);
        }
    }

    /// <summary>layoutId を targets.json 定義から解決し CellResolver を構築する。</summary>
    private CellResolver BuildResolver(string layoutId, float targetSizePct)
    {
        ArgumentNullException.ThrowIfNull(layoutId);
        if (string.IsNullOrWhiteSpace(layoutId))
            throw new ArgumentException("layoutId が空です。", nameof(layoutId));
        if (!_targets.Layouts.TryGetValue(layoutId, out var layout))
        {
            throw new ArgumentException(
                $"未定義のレイアウトIDです: '{layoutId}' (定義済み: {string.Join(", ", _targets.Layouts.Keys)})",
                nameof(layoutId));
        }
        return new CellResolver(layout, _activeRegion, _hit.GridOutlierRejectPx, targetSizePct);
    }

    /// <summary>ICD の int32 フィールド用の四捨五入 (中点は 0 から遠い側へ)。</summary>
    private static int RoundToInt(float value) => (int)MathF.Round(value, MidpointRounding.AwayFromZero);
}
