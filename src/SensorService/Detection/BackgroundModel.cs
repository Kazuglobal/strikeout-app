namespace StrikeOut.SensorService.Detection;

/// <summary>
/// ステップ毎の背景距離プロファイル (docs/03 §3.3.2)。
///
/// 学習: 無人時の連続フレーム N 枚から、ステップ毎に
///   r_bg[i] = median(有効測距値)
///   r_sd[i] = 1.4826 · MAD(有効測距値)
/// を算出する。中央値ベースのため一過性ノイズ (埃・虫・学習中に横切ったボール) に頑健。
///
/// 無効測距値 (0 / SCIP エラーコード / 測距範囲外) は学習サンプルから除外する。
/// 有効サンプルが過半数に満たないステップは「無反射 (最大測距 max+)」として
/// r_bg = <see cref="MaxValidDistanceMm"/> に集約し、以降そのビームに現れる有効な返りは
/// 常に大きな dr を持つ前景域となる (docs/03 §3.3.2, docs/10 §10.7)。
///
/// 本クラスはフレームを蓄積する性質上ステートフルである (出力は不変値のみ)。
/// スレッドセーフではない — 走査イベントスレッド単一からの利用を前提とする。
/// </summary>
public sealed class BackgroundModel
{
    /// <summary>有効測距の下限 [mm]。UST-10LX 仕様の最小測距 0.06 m (docs/01 機器仕様)。これ未満は 0/エラーコード含め無効。</summary>
    public const int MinValidDistanceMm = 60;

    /// <summary>有効測距の上限 [mm]。UST-10LX 仕様の最大測距 10 m。超過は無効 (無反射・オーバーフロー)。</summary>
    public const int MaxValidDistanceMm = 10000;

    /// <summary>
    /// 無反射集約ビームの自己回復に要する連続安定観測フレーム数 (40 = 40Hz × 1 秒)。
    /// ボールの横断 (1〜2 フレーム) はこの窓に届かないため背景へ誤って取り込まれない。
    /// </summary>
    public const int NoReflectionRecoveryFrames = 40;

    /// <summary>回復観測の安定判定帯 [mm]。帯を外れた観測は数え直し (一過性の物体を除外)。</summary>
    public const float RecoveryStabilityBandMm = 100f;

    /// <summary>回復直後の暫定ゆらぎ r_sd [mm] (MAD 不明のため保守値。以降は EMA が追従する)。</summary>
    public const float RecoveredSigmaMm = 20f;

    private readonly int _stepCount;
    private readonly List<ushort[]> _learningFrames = new();
    private int _targetFrames;
    private float[]? _backgroundMm;
    private float[]? _sigmaMm;
    private int[]? _recoveryCount;
    private float[]? _recoveryMean;

    /// <param name="stepCount">1 フレームの測距点数 (EndStep - StartStep + 1)</param>
    /// <param name="learnFrames">背景学習に用いるフレーム数 N (sensor.json background.learnFrames)</param>
    /// <exception cref="ArgumentOutOfRangeException">stepCount または learnFrames が 1 未満</exception>
    public BackgroundModel(int stepCount, int learnFrames)
    {
        if (stepCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(stepCount), stepCount, "測距点数は 1 以上が必要です。");
        }
        if (learnFrames <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(learnFrames), learnFrames, "背景学習フレーム数は 1 以上が必要です。");
        }

        _stepCount = stepCount;
        _targetFrames = learnFrames;
    }

    /// <summary>学習が完了し背景プロファイルが参照可能か。</summary>
    public bool IsLearned => _backgroundMm is not null;

    /// <summary>1 フレームの測距点数。</summary>
    public int StepCount => _stepCount;

    /// <summary>現在の学習目標フレーム数。</summary>
    public int TargetFrames => _targetFrames;

    /// <summary>学習中に蓄積済みのフレーム数 (学習完了後は 0 に戻る)。</summary>
    public int AccumulatedFrames => _learningFrames.Count;

    /// <summary>測距値が有効範囲 (60–10000 mm) 内か。0・SCIP エラーコード・範囲外を無効と判定する。</summary>
    public static bool IsValidDistance(ushort distanceMm)
        => distanceMm is >= MinValidDistanceMm and <= MaxValidDistanceMm;

    /// <summary>
    /// 学習用フレームを 1 枚追加する。目標フレーム数に達した時点でプロファイルを確定する。
    /// </summary>
    /// <param name="distanceMm">ステップ順の測距値 [mm] (長さ = StepCount)</param>
    /// <returns>このフレームで学習が完了した場合 true</returns>
    /// <exception cref="InvalidOperationException">学習完了後に呼び出された (先に BeginRelearn すること)</exception>
    /// <exception cref="ArgumentException">フレーム長が StepCount と不一致</exception>
    public bool AddLearningFrame(ushort[] distanceMm)
    {
        ArgumentNullException.ThrowIfNull(distanceMm);
        if (IsLearned)
        {
            throw new InvalidOperationException("背景学習は完了済みです。再学習には BeginRelearn を呼び出してください。");
        }
        if (distanceMm.Length != _stepCount)
        {
            throw new ArgumentException(
                $"フレーム長 {distanceMm.Length} が測距点数 {_stepCount} と一致しません。", nameof(distanceMm));
        }

        // 呼び出し元がバッファを再利用しても安全なよう防御的コピーで保持する。
        _learningFrames.Add((ushort[])distanceMm.Clone());

        if (_learningFrames.Count < _targetFrames)
        {
            return false;
        }

        BuildProfile();
        return true;
    }

    /// <summary>
    /// 再学習を開始する (docs/03 §3.3.2「起動時＋アトラクト移行時に再学習」)。
    /// 既存プロファイルと蓄積フレームを破棄し、指定フレーム数で学習し直す
    /// (既定より少ないフレーム数を指定した短時間の部分再学習を許容)。
    /// </summary>
    /// <param name="learnFrames">再学習に用いるフレーム数 (1 以上)</param>
    /// <exception cref="ArgumentOutOfRangeException">learnFrames が 1 未満</exception>
    public void BeginRelearn(int learnFrames)
    {
        if (learnFrames <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(learnFrames), learnFrames, "再学習フレーム数は 1 以上が必要です。");
        }

        _targetFrames = learnFrames;
        _learningFrames.Clear();
        _backgroundMm = null;
        _sigmaMm = null;
        _recoveryCount = null;
        _recoveryMean = null;
    }

    /// <summary>
    /// 無反射集約ビーム (r_bg = max+) に現れた有効測距の観測を記録し、
    /// 連続 <see cref="NoReflectionRecoveryFrames"/> フレーム安定した場合にその平均を背景へ採用する
    /// (自己回復。docs/98 high: 回復経路が無いと単発の有効測距が恒久的な偽陽性 /hit になる)。
    /// </summary>
    /// <param name="index">ステップ index</param>
    /// <param name="rMm">観測された測距値 [mm]</param>
    /// <returns>このフレームで背景への採用 (回復) が完了した場合 true</returns>
    /// <exception cref="InvalidOperationException">学習未完了</exception>
    /// <exception cref="ArgumentOutOfRangeException">index が範囲外</exception>
    public bool ObserveNoReflectionRecovery(int index, ushort rMm)
    {
        if (_backgroundMm is null || _sigmaMm is null || _recoveryCount is null || _recoveryMean is null)
        {
            throw new InvalidOperationException("背景学習が完了していないため回復観測できません。");
        }
        if (index < 0 || index >= _stepCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, $"ステップ index は 0..{_stepCount - 1} が必要です。");
        }
        if (!IsValidDistance(rMm) || _backgroundMm[index] < MaxValidDistanceMm)
        {
            return false; // 無効測距 / 無反射ビームではない → 観測対象外
        }

        if (_recoveryCount[index] == 0 || Math.Abs(rMm - _recoveryMean[index]) > RecoveryStabilityBandMm)
        {
            // 数え直し (初回、またはボール等の一過性で安定帯を外れた)
            _recoveryCount[index] = 1;
            _recoveryMean[index] = rMm;
            return false;
        }

        int n = _recoveryCount[index];
        _recoveryMean[index] = (_recoveryMean[index] * n + rMm) / (n + 1);
        _recoveryCount[index] = n + 1;
        if (_recoveryCount[index] < NoReflectionRecoveryFrames)
        {
            return false;
        }

        _backgroundMm[index] = _recoveryMean[index];
        _sigmaMm[index] = RecoveredSigmaMm;
        _recoveryCount[index] = 0;
        return true;
    }

    /// <summary>無反射回復の観測列をリセットする (当該ビームに無効測距が戻った = 連続性が切れた)。</summary>
    public void ResetNoReflectionRecovery(int index)
    {
        if (_recoveryCount is not null && index >= 0 && index < _stepCount)
        {
            _recoveryCount[index] = 0;
        }
    }

    /// <summary>ステップ index の背景距離 r_bg [mm]。無反射ビームは <see cref="MaxValidDistanceMm"/>。</summary>
    /// <exception cref="InvalidOperationException">学習未完了</exception>
    /// <exception cref="ArgumentOutOfRangeException">index が範囲外</exception>
    public float BackgroundMm(int index) => ProfileAt(_backgroundMm, index);

    /// <summary>ステップ index の背景ゆらぎ r_sd [mm] (1.4826·MAD)。無反射ビームは 0。</summary>
    /// <exception cref="InvalidOperationException">学習未完了</exception>
    /// <exception cref="ArgumentOutOfRangeException">index が範囲外</exception>
    public float SigmaMm(int index) => ProfileAt(_sigmaMm, index);

    /// <summary>
    /// 非命中区間の緩やかな背景追従 (指数移動平均。docs/03 §3.3.2 / §3.8.3)。
    /// r_bg[index] ← (1 - alpha)·r_bg[index] + alpha·rMm
    /// </summary>
    /// <param name="index">ステップ index</param>
    /// <param name="rMm">観測された有効測距値 [mm]</param>
    /// <param name="alpha">更新率 (sensor.json background.updateRate。0 &lt; alpha &lt; 1)</param>
    /// <exception cref="InvalidOperationException">学習未完了</exception>
    /// <exception cref="ArgumentOutOfRangeException">index または alpha が範囲外</exception>
    public void ApplyEma(int index, float rMm, double alpha)
    {
        if (_backgroundMm is null)
        {
            throw new InvalidOperationException("背景学習が完了していないため EMA 更新できません。");
        }
        if (index < 0 || index >= _stepCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, $"ステップ index は 0..{_stepCount - 1} が必要です。");
        }
        if (alpha is <= 0.0 or >= 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(alpha), alpha, "EMA 更新率は 0 より大きく 1 未満が必要です。");
        }

        _backgroundMm[index] = (float)((1.0 - alpha) * _backgroundMm[index] + alpha * rMm);
    }

    private float ProfileAt(float[]? profile, int index)
    {
        if (profile is null)
        {
            throw new InvalidOperationException("背景学習が完了していません。");
        }
        if (index < 0 || index >= _stepCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, $"ステップ index は 0..{_stepCount - 1} が必要です。");
        }
        return profile[index];
    }

    /// <summary>蓄積フレームからステップ毎の中央値 / MAD を確定する。</summary>
    private void BuildProfile()
    {
        var background = new float[_stepCount];
        var sigma = new float[_stepCount];
        var samples = new List<float>(_learningFrames.Count);
        int totalFrames = _learningFrames.Count;

        for (int step = 0; step < _stepCount; step++)
        {
            samples.Clear();
            foreach (ushort[] frame in _learningFrames)
            {
                ushort r = frame[step];
                if (IsValidDistance(r))
                {
                    samples.Add(r);
                }
            }

            // 有効サンプルが過半数に満たないビームは無反射 (max+) として集約する (docs/03 §3.3.2)。
            if (samples.Count * 2 <= totalFrames)
            {
                background[step] = MaxValidDistanceMm;
                sigma[step] = 0f;
                continue;
            }

            float median = Median(samples);
            background[step] = median;

            // r_sd = 1.4826 · MAD (中央絶対偏差の正規分布換算。docs/03 §3.3.2)
            var deviations = new List<float>(samples.Count);
            foreach (float s in samples)
            {
                deviations.Add(Math.Abs(s - median));
            }
            sigma[step] = 1.4826f * Median(deviations);
        }

        _backgroundMm = background;
        _sigmaMm = sigma;
        _recoveryCount = new int[_stepCount];
        _recoveryMean = new float[_stepCount];
        _learningFrames.Clear();
    }

    /// <summary>中央値 (偶数個は中央 2 値の平均)。入力リストは破壊されない。</summary>
    private static float Median(List<float> values)
    {
        var sorted = values.ToArray();
        Array.Sort(sorted);
        int mid = sorted.Length / 2;
        return sorted.Length % 2 == 1
            ? sorted[mid]
            : (sorted[mid - 1] + sorted[mid]) / 2f;
    }
}
