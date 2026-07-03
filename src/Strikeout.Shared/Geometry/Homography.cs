namespace Strikeout.Shared.Geometry;

/// <summary>
/// A 3x3 planar homography mapping wall-plane millimeter coordinates to projector
/// pixel coordinates (and back). Estimated via a direct linear transform (DLT) from
/// four or more point correspondences, solved by plain Gaussian elimination on the
/// normal equations (no external linear-algebra dependency).
/// </summary>
public sealed class Homography
{
    private readonly double[,] _forward; // wall(mm) -> pixel
    private readonly double[,] _inverse; // pixel -> wall(mm)

    private Homography(double[,] forward)
    {
        _forward = forward;
        _inverse = Invert3x3(forward);
    }

    /// <summary>The identity homography (pixel coordinates equal wall-mm coordinates).</summary>
    public static Homography Identity() => new(new double[,]
    {
        { 1, 0, 0 },
        { 0, 1, 0 },
        { 0, 0, 1 }
    });

    /// <summary>Builds a homography from an existing 3x3 row-major matrix (e.g. loaded from config).</summary>
    public static Homography FromRowMajor(double[][] rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Length != 3 || rows.Any(row => row.Length != 3))
        {
            throw new ArgumentException("Homography matrix must be 3x3.", nameof(rows));
        }

        var matrix = new double[3, 3];
        for (var r = 0; r < 3; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                matrix[r, c] = rows[r][c];
            }
        }

        return new Homography(matrix);
    }

    /// <summary>Exports the forward (wall-mm -> pixel) matrix as a 3x3 row-major jagged array.</summary>
    public double[][] ToRowMajor() => new[]
    {
        new[] { _forward[0, 0], _forward[0, 1], _forward[0, 2] },
        new[] { _forward[1, 0], _forward[1, 1], _forward[1, 2] },
        new[] { _forward[2, 0], _forward[2, 1], _forward[2, 2] }
    };

    /// <summary>
    /// Estimates a homography from four or more (wallXMm, wallYMm, px, py) correspondences
    /// using DLT with the bottom-right element fixed to 1 and least squares over the rest.
    /// </summary>
    public static Homography Estimate(IReadOnlyList<(double wallXMm, double wallYMm, double px, double py)> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count < 4)
        {
            throw new ArgumentException("Homography estimation requires at least 4 point correspondences.", nameof(points));
        }

        const int unknowns = 8; // h11,h12,h13,h21,h22,h23,h31,h32 (h33 fixed to 1)
        var ata = new double[unknowns, unknowns];
        var atb = new double[unknowns];

        foreach (var (x, y, xp, yp) in points)
        {
            AccumulateNormalEquations(ata, atb, new[] { x, y, 1, 0, 0, 0, -x * xp, -y * xp }, xp);
            AccumulateNormalEquations(ata, atb, new[] { 0, 0, 0, x, y, 1, -x * yp, -y * yp }, yp);
        }

        var h = SolveLinearSystem(ata, atb);

        var matrix = new double[3, 3]
        {
            { h[0], h[1], h[2] },
            { h[3], h[4], h[5] },
            { h[6], h[7], 1.0 }
        };

        return new Homography(matrix);
    }

    /// <summary>Maps a wall-plane millimeter coordinate to a projector pixel coordinate.</summary>
    public (double Px, double Py) ApplyToPixel(double wallXMm, double wallYMm) => Apply(_forward, wallXMm, wallYMm);

    /// <summary>Maps a projector pixel coordinate back to a wall-plane millimeter coordinate.</summary>
    public (double WallXMm, double WallYMm) ApplyInverse(double px, double py) => Apply(_inverse, px, py);

    private static (double, double) Apply(double[,] matrix, double x, double y)
    {
        var denom = matrix[2, 0] * x + matrix[2, 1] * y + matrix[2, 2];
        if (Math.Abs(denom) < 1e-9)
        {
            throw new InvalidOperationException("Homography transform is degenerate (denominator near zero) for this input.");
        }

        var outX = (matrix[0, 0] * x + matrix[0, 1] * y + matrix[0, 2]) / denom;
        var outY = (matrix[1, 0] * x + matrix[1, 1] * y + matrix[1, 2]) / denom;
        return (outX, outY);
    }

    private static void AccumulateNormalEquations(double[,] ata, double[] atb, double[] row, double rhs)
    {
        var n = row.Length;
        for (var i = 0; i < n; i++)
        {
            atb[i] += row[i] * rhs;
            for (var j = 0; j < n; j++)
            {
                ata[i, j] += row[i] * row[j];
            }
        }
    }

    /// <summary>Solves A x = b via Gaussian elimination with partial pivoting.</summary>
    private static double[] SolveLinearSystem(double[,] a, double[] b)
    {
        var n = b.Length;
        var m = (double[,])a.Clone();
        var rhs = (double[])b.Clone();

        for (var pivot = 0; pivot < n; pivot++)
        {
            var maxRow = pivot;
            var maxVal = Math.Abs(m[pivot, pivot]);
            for (var r = pivot + 1; r < n; r++)
            {
                if (Math.Abs(m[r, pivot]) > maxVal)
                {
                    maxVal = Math.Abs(m[r, pivot]);
                    maxRow = r;
                }
            }

            if (maxVal < 1e-9)
            {
                throw new InvalidOperationException(
                    "Homography estimation matrix is singular; point correspondences may be degenerate (collinear or duplicated).");
            }

            if (maxRow != pivot)
            {
                for (var c = 0; c < n; c++)
                {
                    (m[pivot, c], m[maxRow, c]) = (m[maxRow, c], m[pivot, c]);
                }

                (rhs[pivot], rhs[maxRow]) = (rhs[maxRow], rhs[pivot]);
            }

            for (var r = pivot + 1; r < n; r++)
            {
                var factor = m[r, pivot] / m[pivot, pivot];
                for (var c = pivot; c < n; c++)
                {
                    m[r, c] -= factor * m[pivot, c];
                }

                rhs[r] -= factor * rhs[pivot];
            }
        }

        var x = new double[n];
        for (var r = n - 1; r >= 0; r--)
        {
            var sum = rhs[r];
            for (var c = r + 1; c < n; c++)
            {
                sum -= m[r, c] * x[c];
            }

            x[r] = sum / m[r, r];
        }

        return x;
    }

    private static double[,] Invert3x3(double[,] m)
    {
        var det =
            m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) -
            m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) +
            m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

        if (Math.Abs(det) < 1e-9)
        {
            throw new InvalidOperationException("Homography matrix is singular and cannot be inverted.");
        }

        var invDet = 1.0 / det;
        var inv = new double[3, 3];

        inv[0, 0] = (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) * invDet;
        inv[0, 1] = (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) * invDet;
        inv[0, 2] = (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) * invDet;

        inv[1, 0] = (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) * invDet;
        inv[1, 1] = (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) * invDet;
        inv[1, 2] = (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) * invDet;

        inv[2, 0] = (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) * invDet;
        inv[2, 1] = (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) * invDet;
        inv[2, 2] = (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) * invDet;

        return inv;
    }
}
