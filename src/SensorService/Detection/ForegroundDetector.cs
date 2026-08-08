using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.Detection;

/// <summary>
/// ライトカーテン前景抽出 (docs/03 §3.3.3, docs/10 §10.7)。
///
/// 走査面は壁と平行 (Model A) であり、背景 r_bg は面内遠方境界または無反射 (max+)。
/// ボールは背景より手前を横切るため、前景条件は下限ゲートのみ:
///   dr_i = r_bg[i] - r_i,  foreground(i) := dr_i ≥ Δr_min[i]
///   Δr_min[i] = max(基準しきい値, 4·r_sd[i])   … 背景ゆらぎ棄却が主目的
/// 上限 dr ゲートは持たない (より手前 = 正当な命中。docs/10 §10.7 で撤廃確定)。
///
/// 無効測距値 (0 / エラーコード / 60–10000 mm 範囲外) は背景学習・前景判定の両方から除外する。
/// 学習未完了の間は Extract がフレームを背景学習に充当し、前景 0 件を返す。
/// 学習完了後は、非前景かつ有効な測距値で背景を緩やかに指数移動平均更新する (docs/03 §3.3.2)。
///
/// スレッドセーフではない — 走査イベントスレッド単一からの利用を前提とする。
/// </summary>
public sealed class ForegroundDetector : IForegroundDetector
{
    // UST-10LX の角度規約 (docs/03 §3.2.2 / §3.3.1 の例と整合):
    // 1 回転 1440 ステップ (Δθ = 0.25°)、正面 = step 540 (θ = 0)。step 180 → θ = -π/2。
    private const int StepsPerRevolution = 1440;
    private const int FrontStep = 540;
    private const float StepAngleRad = (float)(2.0 * Math.PI / StepsPerRevolution);

    private readonly float _baseThresholdMm;
    private readonly double _emaAlpha;

    private BackgroundModel? _model;
    private int _startStep;
    private int _endStep;
    private int _pendingLearnFrames;

    /// <param name="config">検知チューニング設定 (config/sensor.json)。しきい値・学習フレーム数の正典。</param>
    /// <exception cref="ArgumentNullException">config またはその必須セクションが null</exception>
    /// <exception cref="ArgumentException">設定値が不正 (learnFrames ≤ 0、updateRate 範囲外、offsetFromWallMm ≤ 0)</exception>
    public ForegroundDetector(SensorTuningConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (config.Background is null)
        {
            throw new ArgumentException("background セクションがありません (config/sensor.json)。", nameof(config));
        }
        if (config.LightCurtain is null)
        {
            throw new ArgumentException("lightCurtain セクションがありません (config/sensor.json)。", nameof(config));
        }
        if (config.Background.LearnFrames <= 0)
        {
            throw new ArgumentException(
                $"background.learnFrames は 1 以上が必要です (指定値: {config.Background.LearnFrames})。", nameof(config));
        }
        if (config.Background.UpdateRate is < 0.0 or >= 1.0)
        {
            throw new ArgumentException(
                $"background.updateRate は 0 以上 1 未満が必要です (指定値: {config.Background.UpdateRate})。", nameof(config));
        }
        if (config.LightCurtain.OffsetFromWallMm <= 0)
        {
            throw new ArgumentException(
                $"lightCurtain.offsetFromWallMm は 1 以上が必要です (指定値: {config.LightCurtain.OffsetFromWallMm})。", nameof(config));
        }

        _pendingLearnFrames = config.Background.LearnFrames;

        // Δr_min の基準値。SensorTuningConfig に専用フィールド (docs/03 §3.9.2 dr_min_mm) が
        // 無いため、物理的に近縁な走査面オフセット d (壁より手前の面位置。50 mm ≒ docs 既定 60 mm、
        // センサ精度 ±40 mm を上回る) を基準に採用し、ステップ毎に max(基準, 4·r_sd) で適応させる。
        _baseThresholdMm = config.LightCurtain.OffsetFromWallMm;

        _emaAlpha = config.Background.UpdateRate;
    }

    /// <inheritdoc/>
    public bool IsLearned => _model?.IsLearned ?? false;

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException">f が null</exception>
    /// <exception cref="ArgumentException">フレーム構造が不正 (配列長とステップ範囲の不一致等)</exception>
    /// <exception cref="InvalidOperationException">走査ステップ範囲が初回フレームと不一致</exception>
    public ForegroundPoints Extract(ScanFrame f)
    {
        ValidateFrame(f);
        BackgroundModel model = EnsureModel(f);

        if (!model.IsLearned)
        {
            model.AddLearningFrame(f.DistanceMm);
            return new ForegroundPoints(f.TMs, Array.Empty<ForegroundPoint>());
        }

        var points = new List<ForegroundPoint>();
        for (int i = 0; i < f.DistanceMm.Length; i++)
        {
            ushort r = f.DistanceMm[i];
            if (!BackgroundModel.IsValidDistance(r))
            {
                // 無効測距値は前景判定から除外 (EMA 更新もしない)。
                // 無反射ビームの回復観測列も連続性が切れたためリセットする。
                model.ResetNoReflectionRecovery(i);
                continue;
            }

            float bg = model.BackgroundMm(i);

            // 無反射集約ビーム (bg = max+) の自己回復 (docs/98 high):
            // 有効測距が連続 40 フレーム安定したらそれを新しい背景として採用する。
            // 採用完了フレームは前景にしない (以降 dr ≈ 0)。採用前の観測は従来どおり
            // 大きな dr の前景となる (一過性のボールは 1〜2 フレームで回復窓に届かない)。
            if (bg >= BackgroundModel.MaxValidDistanceMm
                && model.SigmaMm(i) == 0f
                && model.ObserveNoReflectionRecovery(i, r))
            {
                continue;
            }

            float dr = bg - r;
            float thresholdMm = MathF.Max(_baseThresholdMm, 4f * model.SigmaMm(i));

            if (dr >= thresholdMm)
            {
                int step = f.StartStep + i;
                float q = f.IntensityQ is { } intensity ? intensity[i] : 0f;
                points.Add(new ForegroundPoint(step, r, ThetaRad(step), dr, q));
            }
            else if (_emaAlpha > 0.0)
            {
                // 非前景の有効測距値のみ背景を緩やかに追従させる (温度ドリフト等対策)。
                model.ApplyEma(i, r, _emaAlpha);
            }
        }

        return new ForegroundPoints(f.TMs, points);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// 既存プロファイルを破棄し、指定フレーム数で背景を学習し直す (部分再学習 =
    /// 既定 learnFrames より少ないフレーム数での短時間再学習を許容)。
    /// 再学習中の Extract はフレームを学習に充当し前景 0 件を返す。
    /// 初回フレーム受信前に呼ばれた場合は初期学習フレーム数の上書きとして扱う。
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">frames が 1 未満</exception>
    public void Relearn(int frames)
    {
        if (frames <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frames), frames, "再学習フレーム数は 1 以上が必要です。");
        }

        // モデルごと破棄して次フレームで作り直す。ステップ範囲もラッチし直すため、
        // センサ設定変更による範囲不一致 (EnsureModel の例外) からの回復経路として機能する
        // (docs/98 medium: 従来は BeginRelearn が旧範囲を保持し、案内どおり Relearn しても回復不能だった)。
        _pendingLearnFrames = frames;
        _model = null;
    }

    /// <summary>ステップ番号 → 走査角 [rad] (正面 step 540 を 0 とする UST-10LX 規約)。</summary>
    private static float ThetaRad(int step) => (step - FrontStep) * StepAngleRad;

    /// <summary>初回フレームで背景モデルを生成し、以降はステップ範囲の一貫性を検証する。</summary>
    private BackgroundModel EnsureModel(ScanFrame f)
    {
        if (_model is null)
        {
            _startStep = f.StartStep;
            _endStep = f.EndStep;
            _model = new BackgroundModel(f.EndStep - f.StartStep + 1, _pendingLearnFrames);
            return _model;
        }

        if (f.StartStep != _startStep || f.EndStep != _endStep)
        {
            throw new InvalidOperationException(
                $"走査ステップ範囲が初回フレームと不一致です (初回: {_startStep}..{_endStep}, 今回: {f.StartStep}..{f.EndStep})。" +
                "センサ設定変更時は Relearn で再学習してください。");
        }
        return _model;
    }

    /// <summary>フレーム構造の妥当性検証 (握りつぶさず即時に不正を報告する)。</summary>
    private static void ValidateFrame(ScanFrame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.DistanceMm is null)
        {
            throw new ArgumentException("DistanceMm が null です。", nameof(f));
        }
        if (f.StartStep < 0 || f.EndStep < f.StartStep)
        {
            throw new ArgumentException(
                $"ステップ範囲が不正です (StartStep: {f.StartStep}, EndStep: {f.EndStep})。", nameof(f));
        }

        int expected = f.EndStep - f.StartStep + 1;
        if (f.DistanceMm.Length != expected)
        {
            throw new ArgumentException(
                $"DistanceMm 長 {f.DistanceMm.Length} がステップ範囲の点数 {expected} と一致しません。", nameof(f));
        }
        if (f.IntensityQ is { } q && q.Length != expected)
        {
            throw new ArgumentException(
                $"IntensityQ 長 {q.Length} がステップ範囲の点数 {expected} と一致しません。", nameof(f));
        }
    }
}
