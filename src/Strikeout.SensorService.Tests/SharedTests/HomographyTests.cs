using Strikeout.Shared.Geometry;
using Xunit;

namespace Strikeout.SensorService.Tests.SharedTests;

public class HomographyTests
{
    // A pure scale+translate map (a degenerate homography with zero projective terms):
    // px = 100 + 0.5 * wallXMm, py = 200 + 0.5 * wallYMm.
    private static IReadOnlyList<(double wallXMm, double wallYMm, double px, double py)> SquareCorrespondence() => new (double, double, double, double)[]
    {
        (0, 0, 100, 200),
        (1000, 0, 600, 200),
        (1000, 1000, 600, 700),
        (0, 1000, 100, 700)
    };

    [Fact]
    public void Estimate_ThenApplyToPixel_MatchesKnownAffineTransform_AtInteriorPoint()
    {
        var homography = Homography.Estimate(SquareCorrespondence());

        var (px, py) = homography.ApplyToPixel(500, 500);

        Assert.Equal(350.0, px, 3);
        Assert.Equal(450.0, py, 3);
    }

    [Theory]
    [InlineData(0, 0, 100, 200)]
    [InlineData(1000, 0, 600, 200)]
    [InlineData(1000, 1000, 600, 700)]
    [InlineData(0, 1000, 100, 700)]
    public void Estimate_ThenApplyToPixel_MatchesTrainingCorners(double wallX, double wallY, double expectedPx, double expectedPy)
    {
        var homography = Homography.Estimate(SquareCorrespondence());

        var (px, py) = homography.ApplyToPixel(wallX, wallY);

        Assert.Equal(expectedPx, px, 3);
        Assert.Equal(expectedPy, py, 3);
    }

    [Fact]
    public void ApplyInverse_RoundTripsBackToOriginalWallCoordinates()
    {
        var homography = Homography.Estimate(SquareCorrespondence());

        var (px, py) = homography.ApplyToPixel(732.0, 214.0);
        var (wallX, wallY) = homography.ApplyInverse(px, py);

        Assert.Equal(732.0, wallX, 3);
        Assert.Equal(214.0, wallY, 3);
    }

    [Fact]
    public void FromRowMajor_ThenToRowMajor_RoundTripsTheMatrixAndBehavior()
    {
        var estimated = Homography.Estimate(SquareCorrespondence());
        var matrix = estimated.ToRowMajor();

        var reconstructed = Homography.FromRowMajor(matrix);
        var (px, py) = reconstructed.ApplyToPixel(500, 500);

        Assert.Equal(350.0, px, 3);
        Assert.Equal(450.0, py, 3);
    }

    [Fact]
    public void Identity_MapsPixelsUnchanged()
    {
        var homography = Homography.Identity();

        var (px, py) = homography.ApplyToPixel(123.0, 456.0);

        Assert.Equal(123.0, px, 6);
        Assert.Equal(456.0, py, 6);
    }

    [Fact]
    public void Estimate_WithFewerThanFourPoints_Throws()
    {
        var points = new (double, double, double, double)[]
        {
            (0, 0, 0, 0),
            (1, 0, 1, 0),
            (1, 1, 1, 1)
        };

        Assert.Throws<ArgumentException>(() => Homography.Estimate(points));
    }
}
