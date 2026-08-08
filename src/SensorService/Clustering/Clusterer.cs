using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.Clustering;

/// <summary>
/// 前景点の DBSCAN 風クラスタリング (docs/03 §3.3.4–3.3.6, docs/10 §10.4)。
/// 極座標 (RMm, ThetaRad) を直交座標 mm に変換し、ユークリッド距離が epsMm 以内の
/// 点同士を連結成分としてまとめる。点数は 1 走査あたり高々数十のため O(n^2) 走査で足りる。
/// クラスタ毎に重心 (極座標へ逆変換)・点数・広がり・平均差分量・平均強度を算出し、
/// 距離依存 minPoints (near/far)・maxSpreadMm・maxClusterSize でフィルタする。
/// パラメータはすべて <see cref="SensorTuningConfig"/> から注入 (ハードコード禁止)。
/// </summary>
public sealed class Clusterer : IClusterer
{
    /// <summary>連結判定距離の 2 乗 [mm^2] (平方根回避のため 2 乗で保持)。</summary>
    private readonly double _epsSqMm2;

    /// <summary>近域 (重心距離 ≤ farRange) の最小点数。</summary>
    private readonly int _minPointsNear;

    /// <summary>遠域 (重心距離 > farRange) の最小点数。</summary>
    private readonly int _minPointsFar;

    /// <summary>near/far 境界の重心距離 [mm] (設定は m 単位のため換算して保持)。</summary>
    private readonly double _farRangeMm;

    /// <summary>重心からの最大距離の上限 [mm]。超過は人体・腕など大きすぎる物体として棄却。</summary>
    private readonly int _maxSpreadMm;

    /// <summary>クラスタ点数の上限。超過は棄却。</summary>
    private readonly int _maxClusterSize;

    /// <summary>チューニング設定を注入して生成する。</summary>
    /// <param name="config">sensor.json 由来のチューニング設定 (docs/04 §4.5)。</param>
    /// <exception cref="ArgumentNullException">config または必須セクションが null。</exception>
    /// <exception cref="ArgumentOutOfRangeException">パラメータが定義域外。</exception>
    public Clusterer(SensorTuningConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var clustering = config.Clustering
            ?? throw new ArgumentNullException(nameof(config), "config.Clustering が null です。");
        var minPoints = clustering.MinPoints
            ?? throw new ArgumentNullException(nameof(config), "config.Clustering.MinPoints が null です。");
        var ball = config.Ball
            ?? throw new ArgumentNullException(nameof(config), "config.Ball が null です。");

        ThrowIfNotPositive(clustering.EpsMm, "clustering.epsMm");
        ThrowIfNotPositive(minPoints.Near, "clustering.minPoints.near");
        ThrowIfNotPositive(minPoints.Far, "clustering.minPoints.far");
        ThrowIfNotPositive(minPoints.FarRangeM, "clustering.minPoints.farRangeM");
        ThrowIfNotPositive(clustering.MaxSpreadMm, "clustering.maxSpreadMm");
        ThrowIfNotPositive(ball.MaxClusterSize, "ball.maxClusterSize");

        _epsSqMm2 = (double)clustering.EpsMm * clustering.EpsMm;
        _minPointsNear = minPoints.Near;
        _minPointsFar = minPoints.Far;
        _farRangeMm = minPoints.FarRangeM * 1000.0;
        _maxSpreadMm = clustering.MaxSpreadMm;
        _maxClusterSize = ball.MaxClusterSize;
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException">p または p.Points が null。</exception>
    public IReadOnlyList<Cluster> Cluster(ForegroundPoints p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var points = p.Points
            ?? throw new ArgumentNullException(nameof(p), "ForegroundPoints.Points が null です。");
        if (points.Count == 0)
        {
            return Array.Empty<Cluster>();
        }

        var (xs, ys) = ToCartesianMm(points);
        var groups = ConnectWithinEps(xs, ys);

        var clusters = new List<Cluster>(groups.Count);
        foreach (var member in groups)
        {
            var cluster = BuildFilteredCluster(points, member, xs, ys);
            if (cluster is not null)
            {
                clusters.Add(cluster);
            }
        }
        return clusters;
    }

    /// <summary>極座標 (RMm, ThetaRad) → 直交座標 mm。x = r·cosθ, y = r·sinθ。</summary>
    private static (double[] Xs, double[] Ys) ToCartesianMm(IReadOnlyList<ForegroundPoint> points)
    {
        var xs = new double[points.Count];
        var ys = new double[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            var pt = points[i];
            xs[i] = pt.RMm * Math.Cos(pt.ThetaRad);
            ys[i] = pt.RMm * Math.Sin(pt.ThetaRad);
        }
        return (xs, ys);
    }

    /// <summary>
    /// 距離 epsMm 以内の点同士を推移的に連結する連結成分探索 (DBSCAN 風、BFS)。
    /// 全点をいずれか 1 つの成分に割り当てて返す (棄却は後段フィルタで行う)。
    /// </summary>
    private List<List<int>> ConnectWithinEps(double[] xs, double[] ys)
    {
        var n = xs.Length;
        var visited = new bool[n];
        var groups = new List<List<int>>();
        var queue = new Queue<int>();

        for (var seed = 0; seed < n; seed++)
        {
            if (visited[seed])
            {
                continue;
            }
            visited[seed] = true;
            var member = new List<int> { seed };
            queue.Enqueue(seed);

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                for (var j = 0; j < n; j++)
                {
                    if (visited[j])
                    {
                        continue;
                    }
                    var dx = xs[cur] - xs[j];
                    var dy = ys[cur] - ys[j];
                    if (dx * dx + dy * dy <= _epsSqMm2)
                    {
                        visited[j] = true;
                        member.Add(j);
                        queue.Enqueue(j);
                    }
                }
            }
            groups.Add(member);
        }
        return groups;
    }

    /// <summary>
    /// 連結成分から Cluster を構築し、フィルタを適用する。棄却時は null。
    /// 判定順: 点数超過 → スプレッド超過 → 距離依存最小点数
    /// (docs/03 §3.3.5–3.3.6: 人体・腕は幅で、単点スパイクは距離依存 min_pts で棄却)。
    /// </summary>
    private Cluster? BuildFilteredCluster(
        IReadOnlyList<ForegroundPoint> points, List<int> member, double[] xs, double[] ys)
    {
        var size = member.Count;
        if (size > _maxClusterSize)
        {
            return null; // 大きすぎる物体 (人体・腕など)
        }

        var cx = 0.0;
        var cy = 0.0;
        var sumDr = 0.0;
        var sumQ = 0.0;
        foreach (var i in member)
        {
            cx += xs[i];
            cy += ys[i];
            sumDr += points[i].DrMm;
            sumQ += points[i].Q;
        }
        cx /= size;
        cy /= size;

        var spreadSqMm2 = 0.0;
        foreach (var i in member)
        {
            var dx = xs[i] - cx;
            var dy = ys[i] - cy;
            spreadSqMm2 = Math.Max(spreadSqMm2, dx * dx + dy * dy);
        }
        var spreadMm = Math.Sqrt(spreadSqMm2);
        if (spreadMm > _maxSpreadMm)
        {
            return null; // 広がり超過 (人体・腕など大きすぎる物体)
        }

        var centroidRMm = Math.Sqrt(cx * cx + cy * cy);
        var minPoints = centroidRMm <= _farRangeMm ? _minPointsNear : _minPointsFar;
        if (size < minPoints)
        {
            return null; // 距離依存最小点数未満 (単点スパイク等)
        }

        return new Cluster(
            RMm: (float)centroidRMm,
            ThetaRad: (float)Math.Atan2(cy, cx),
            Size: size,
            SpreadMm: (float)spreadMm,
            MeanDrMm: (float)(sumDr / size),
            MeanQ: (float)(sumQ / size));
    }

    /// <summary>0 以下のパラメータを ArgumentOutOfRangeException として弾く。</summary>
    private static void ThrowIfNotPositive(double value, string name)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                name, value, $"{name} は正の値でなければなりません。");
        }
    }
}
