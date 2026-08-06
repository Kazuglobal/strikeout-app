namespace StrikeOut.SensorService.Transform;

/// <summary>
/// 平面射影 (ホモグラフィ) の推定・適用に用いる対応点。
/// src 平面の点 (SrcX, SrcY) が dst 平面の点 (DstX, DstY) に写る。
/// 較正用途では src = 壁面座標 [m]、dst = 投影ピクセル [px] (docs/03 §3.2.6, docs/04 §4.5)。
/// </summary>
public readonly record struct PointCorrespondence(double SrcX, double SrcY, double DstX, double DstY)
{
    /// <summary>4 成分すべてが有限値 (NaN/Infinity でない) か。</summary>
    public bool IsFinite =>
        double.IsFinite(SrcX) && double.IsFinite(SrcY) &&
        double.IsFinite(DstX) && double.IsFinite(DstY);
}

/// <summary>
/// 3x3 平面射影行列 (ホモグラフィ)。不変オブジェクト。
/// <list type="bullet">
/// <item><see cref="Apply"/>: 同次座標での射影適用 (w で除算。w が 0 近傍なら例外)</item>
/// <item><see cref="Fit"/>: 対応点 ≥4 組からの正規化 DLT 最小二乗推定 (docs/03 §3.2.6。4 組なら厳密解)</item>
/// <item><see cref="ResidualRms"/>: 対応点集合に対する再投影残差 RMS</item>
/// </list>
/// </summary>
public sealed class Homography
{
    /// <summary>同次座標 w の縮退判定閾値。|w| がこれ未満の点は射影先が無限遠とみなし例外。</summary>
    private const double WEpsilon = 1e-9;

    /// <summary>退化配置判定: 第2最小固有値が最大固有値のこの倍率以下なら解が一意でない。</summary>
    private const double DegenerateEigenRatio = 1e-10;

    /// <summary>行優先 9 要素の内部行列 (h11..h33)。構築後は不変。</summary>
    private readonly double[] _m;

    /// <summary>
    /// 3x3 行列からホモグラフィを構築する。入力配列は防御的コピーされる。
    /// </summary>
    /// <exception cref="ArgumentNullException">matrix が null。</exception>
    /// <exception cref="ArgumentException">3x3 でない / 非有限値を含む / 第3行が全て 0 (射影不能)。</exception>
    public Homography(double[][] matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Length != 3)
            throw new ArgumentException($"ホモグラフィは 3x3 行列でなければなりません (行数 {matrix.Length})。", nameof(matrix));

        var m = new double[9];
        for (int r = 0; r < 3; r++)
        {
            var row = matrix[r];
            if (row is null || row.Length != 3)
                throw new ArgumentException($"ホモグラフィの第 {r + 1} 行は 3 要素でなければなりません。", nameof(matrix));
            for (int c = 0; c < 3; c++)
            {
                if (!double.IsFinite(row[c]))
                    throw new ArgumentException($"ホモグラフィ要素 [{r}][{c}] が非有限値です: {row[c]}", nameof(matrix));
                m[r * 3 + c] = row[c];
            }
        }

        if (m[6] == 0.0 && m[7] == 0.0 && m[8] == 0.0)
            throw new ArgumentException("ホモグラフィの第3行が全て 0 のため、同次座標 w が常に 0 となり射影できません。", nameof(matrix));

        _m = m;
    }

    /// <summary>
    /// 点 (x, y) に射影を適用する。同次座標 [x, y, 1]ᵀ に行列を掛け、w で除算した結果を返す。
    /// </summary>
    /// <exception cref="ArgumentException">x または y が非有限値。</exception>
    /// <exception cref="InvalidOperationException">同次座標 w が 0 近傍 (射影先が無限遠)。</exception>
    public (double X, double Y) Apply(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
            throw new ArgumentException($"射影対象の点が非有限値です: ({x}, {y})");

        double u = _m[0] * x + _m[1] * y + _m[2];
        double v = _m[3] * x + _m[4] * y + _m[5];
        double w = _m[6] * x + _m[7] * y + _m[8];

        if (Math.Abs(w) < WEpsilon)
            throw new InvalidOperationException(
                $"点 ({x}, {y}) の同次座標 w = {w} が 0 近傍のため射影できません (射影先が無限遠)。");

        return (u / w, v / w);
    }

    /// <summary>内部行列の深いコピーを 3x3 配列で返す (内部状態は変更されない)。</summary>
    public double[][] ToMatrix() => new[]
    {
        new[] { _m[0], _m[1], _m[2] },
        new[] { _m[3], _m[4], _m[5] },
        new[] { _m[6], _m[7], _m[8] },
    };

    /// <summary>
    /// 対応点集合に対する再投影残差の RMS (√(平均 ‖H(src) − dst‖²)) を返す。単位は dst 側に従う。
    /// </summary>
    /// <exception cref="ArgumentNullException">correspondences が null。</exception>
    /// <exception cref="ArgumentException">対応点が 0 組 / 非有限値を含む。</exception>
    /// <exception cref="InvalidOperationException">いずれかの src 点で w が 0 近傍。</exception>
    public double ResidualRms(IReadOnlyList<PointCorrespondence> correspondences)
    {
        ArgumentNullException.ThrowIfNull(correspondences);
        if (correspondences.Count == 0)
            throw new ArgumentException("残差計算には対応点が 1 組以上必要です。", nameof(correspondences));
        ValidateFinite(correspondences);

        double sumSq = 0.0;
        for (int i = 0; i < correspondences.Count; i++)
        {
            var c = correspondences[i];
            var (px, py) = Apply(c.SrcX, c.SrcY);
            double dx = px - c.DstX;
            double dy = py - c.DstY;
            sumSq += dx * dx + dy * dy;
        }
        return Math.Sqrt(sumSq / correspondences.Count);
    }

    /// <summary>
    /// 対応点 ≥4 組から正規化 DLT (Hartley 正規化 + AᵀA の最小固有ベクトル) で
    /// ホモグラフィを最小二乗推定する。対応点 4 組なら厳密解。
    /// </summary>
    /// <exception cref="ArgumentNullException">correspondences が null。</exception>
    /// <exception cref="ArgumentException">対応点が 4 組未満 / 非有限値を含む。</exception>
    /// <exception cref="InvalidOperationException">退化配置 (同一直線上・同一点など) で解が一意に定まらない。</exception>
    public static Homography Fit(IReadOnlyList<PointCorrespondence> correspondences)
    {
        ArgumentNullException.ThrowIfNull(correspondences);
        if (correspondences.Count < 4)
            throw new ArgumentException(
                $"ホモグラフィ推定には対応点が 4 組以上必要です (現在 {correspondences.Count} 組)。", nameof(correspondences));
        ValidateFinite(correspondences);

        // Hartley 正規化 (重心を原点、平均距離を √2 へ)。数値条件を改善する
        var (scx, scy, ss) = ComputeNormalization(correspondences, useSrc: true);
        var (dcx, dcy, sd) = ComputeNormalization(correspondences, useSrc: false);

        // AᵀA (9x9 対称) を直接蓄積 (A は 2M x 9 の DLT 行列。docs/03 §3.2.6)
        var ata = NewSquare(9);
        var row = new double[9];
        for (int i = 0; i < correspondences.Count; i++)
        {
            var c = correspondences[i];
            double x = (c.SrcX - scx) * ss;
            double y = (c.SrcY - scy) * ss;
            double bx = (c.DstX - dcx) * sd;
            double by = (c.DstY - dcy) * sd;

            FillRow(row, -x, -y, -1.0, 0.0, 0.0, 0.0, bx * x, bx * y, bx);
            AccumulateOuter(ata, row);
            FillRow(row, 0.0, 0.0, 0.0, -x, -y, -1.0, by * x, by * y, by);
            AccumulateOuter(ata, row);
        }

        var (values, vectors) = JacobiEigenSymmetric(ata);

        // 固有値 (絶対値) の最小・第2最小・最大を特定
        int iMin = 0, iSecond = -1;
        double maxAbs = 0.0;
        for (int i = 1; i < 9; i++)
        {
            if (Math.Abs(values[i]) < Math.Abs(values[iMin])) iMin = i;
        }
        for (int i = 0; i < 9; i++)
        {
            maxAbs = Math.Max(maxAbs, Math.Abs(values[i]));
            if (i == iMin) continue;
            if (iSecond < 0 || Math.Abs(values[i]) < Math.Abs(values[iSecond])) iSecond = i;
        }
        if (Math.Abs(values[iSecond]) <= maxAbs * DegenerateEigenRatio)
            throw new InvalidOperationException(
                "対応点が退化配置 (同一直線上・同一点など) のため、ホモグラフィが一意に定まりません。");

        // 最小固有値の固有ベクトル = 正規化空間のホモグラフィ ĥ
        var hn = new[]
        {
            new[] { vectors[0][iMin], vectors[1][iMin], vectors[2][iMin] },
            new[] { vectors[3][iMin], vectors[4][iMin], vectors[5][iMin] },
            new[] { vectors[6][iMin], vectors[7][iMin], vectors[8][iMin] },
        };

        // 非正規化: H = Tdst⁻¹ · Ĥ · Tsrc
        var tSrc = new[]
        {
            new[] { ss, 0.0, -ss * scx },
            new[] { 0.0, ss, -ss * scy },
            new[] { 0.0, 0.0, 1.0 },
        };
        var tDstInv = new[]
        {
            new[] { 1.0 / sd, 0.0, dcx },
            new[] { 0.0, 1.0 / sd, dcy },
            new[] { 0.0, 0.0, 1.0 },
        };
        var h = Multiply3x3(tDstInv, Multiply3x3(hn, tSrc));

        NormalizeScaleInPlace(h);
        EnsureNonSingular(h);
        return new Homography(h);
    }

    // ---------------------------------------------------------------
    // 内部ヘルパー
    // ---------------------------------------------------------------

    private static void ValidateFinite(IReadOnlyList<PointCorrespondence> correspondences)
    {
        for (int i = 0; i < correspondences.Count; i++)
        {
            if (!correspondences[i].IsFinite)
                throw new ArgumentException(
                    $"対応点 [{i}] に非有限値 (NaN/Infinity) が含まれています: {correspondences[i]}", nameof(correspondences));
        }
    }

    /// <summary>片側 (src/dst) の重心と等方スケール (平均距離 → √2) を求める。</summary>
    private static (double Cx, double Cy, double Scale) ComputeNormalization(
        IReadOnlyList<PointCorrespondence> corr, bool useSrc)
    {
        int n = corr.Count;
        double cx = 0.0, cy = 0.0;
        for (int i = 0; i < n; i++)
        {
            cx += useSrc ? corr[i].SrcX : corr[i].DstX;
            cy += useSrc ? corr[i].SrcY : corr[i].DstY;
        }
        cx /= n;
        cy /= n;

        double meanDist = 0.0;
        for (int i = 0; i < n; i++)
        {
            double dx = (useSrc ? corr[i].SrcX : corr[i].DstX) - cx;
            double dy = (useSrc ? corr[i].SrcY : corr[i].DstY) - cy;
            meanDist += Math.Sqrt(dx * dx + dy * dy);
        }
        meanDist /= n;

        if (meanDist < 1e-12)
            throw new InvalidOperationException(
                $"{(useSrc ? "src" : "dst")} 側の対応点がすべて同一点に縮退しており、ホモグラフィを推定できません。");

        return (cx, cy, Math.Sqrt(2.0) / meanDist);
    }

    private static double[][] NewSquare(int n)
    {
        var m = new double[n][];
        for (int i = 0; i < n; i++) m[i] = new double[n];
        return m;
    }

    private static void FillRow(
        double[] row,
        double a0, double a1, double a2, double a3, double a4,
        double a5, double a6, double a7, double a8)
    {
        row[0] = a0; row[1] = a1; row[2] = a2;
        row[3] = a3; row[4] = a4; row[5] = a5;
        row[6] = a6; row[7] = a7; row[8] = a8;
    }

    /// <summary>ata += row·rowᵀ (対称行列への外積蓄積)。</summary>
    private static void AccumulateOuter(double[][] ata, double[] row)
    {
        for (int i = 0; i < 9; i++)
        {
            if (row[i] == 0.0) continue;
            for (int j = 0; j < 9; j++) ata[i][j] += row[i] * row[j];
        }
    }

    private static double[][] Multiply3x3(double[][] a, double[][] b)
    {
        var r = NewSquare(3);
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                r[i][j] = a[i][0] * b[0][j] + a[i][1] * b[1][j] + a[i][2] * b[2][j];
        return r;
    }

    /// <summary>h33 (十分大きければ) または最大絶対値要素でスケール正規化する。</summary>
    private static void NormalizeScaleInPlace(double[][] h)
    {
        double maxAbs = 0.0;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                maxAbs = Math.Max(maxAbs, Math.Abs(h[i][j]));
        if (maxAbs <= 0.0)
            throw new InvalidOperationException("推定されたホモグラフィが零行列に縮退しました (対応点の退化配置)。");

        double divisor = Math.Abs(h[2][2]) > maxAbs * 1e-9 ? h[2][2] : maxAbs;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                h[i][j] /= divisor;
    }

    /// <summary>行列式がスケール比で 0 近傍なら退化とみなし例外。</summary>
    private static void EnsureNonSingular(double[][] h)
    {
        double det =
            h[0][0] * (h[1][1] * h[2][2] - h[1][2] * h[2][1])
            - h[0][1] * (h[1][0] * h[2][2] - h[1][2] * h[2][0])
            + h[0][2] * (h[1][0] * h[2][1] - h[1][1] * h[2][0]);
        double maxAbs = 0.0;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                maxAbs = Math.Max(maxAbs, Math.Abs(h[i][j]));
        if (Math.Abs(det) <= maxAbs * maxAbs * maxAbs * 1e-12)
            throw new InvalidOperationException(
                "推定されたホモグラフィが特異 (行列式 ≈ 0) です。対応点が退化配置でないか確認してください。");
    }

    /// <summary>
    /// 対称行列の Jacobi 固有値分解 (巡回スイープ)。9x9 程度では機械精度まで確実に収束する。
    /// 戻り値: (固有値配列, 固有ベクトルを「列」に持つ行列)。決定的 (乱数・時刻不使用)。
    /// </summary>
    private static (double[] Values, double[][] Vectors) JacobiEigenSymmetric(double[][] a)
    {
        int n = a.Length;
        var v = NewSquare(n);
        for (int i = 0; i < n; i++) v[i][i] = 1.0;

        for (int sweep = 0; sweep < 100; sweep++)
        {
            double off = 0.0, diag = 0.0;
            for (int p = 0; p < n; p++)
            {
                diag += a[p][p] * a[p][p];
                for (int q = p + 1; q < n; q++) off += a[p][q] * a[p][q];
            }
            if (off <= 1e-28 * Math.Max(diag, 1e-300)) break;

            for (int p = 0; p < n - 1; p++)
            {
                for (int q = p + 1; q < n; q++)
                {
                    double apq = a[p][q];
                    if (Math.Abs(apq) < 1e-300) continue;

                    double theta = (a[q][q] - a[p][p]) / (2.0 * apq);
                    double t = theta >= 0.0
                        ? 1.0 / (theta + Math.Sqrt(theta * theta + 1.0))
                        : 1.0 / (theta - Math.Sqrt(theta * theta + 1.0));
                    double c = 1.0 / Math.Sqrt(t * t + 1.0);
                    double s = t * c;

                    for (int k = 0; k < n; k++)
                    {
                        double akp = a[k][p], akq = a[k][q];
                        a[k][p] = c * akp - s * akq;
                        a[k][q] = s * akp + c * akq;
                    }
                    for (int k = 0; k < n; k++)
                    {
                        double apk = a[p][k], aqk = a[q][k];
                        a[p][k] = c * apk - s * aqk;
                        a[q][k] = s * apk + c * aqk;
                    }
                    for (int k = 0; k < n; k++)
                    {
                        double vkp = v[k][p], vkq = v[k][q];
                        v[k][p] = c * vkp - s * vkq;
                        v[k][q] = s * vkp + c * vkq;
                    }
                }
            }
        }

        var values = new double[n];
        for (int i = 0; i < n; i++) values[i] = a[i][i];
        return (values, v);
    }
}
