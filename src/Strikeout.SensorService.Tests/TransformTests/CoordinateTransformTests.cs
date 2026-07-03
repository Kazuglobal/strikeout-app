using Strikeout.SensorService.Model;
using Strikeout.SensorService.Transform;
using Strikeout.Shared.Config;
using Strikeout.Shared.Geometry;
using Xunit;

namespace Strikeout.SensorService.Tests.TransformTests;

public class CoordinateTransformTests
{
    private static Cluster MakeCluster(double angleDeg, double distanceMm) =>
        new(Array.Empty<ScanPoint>(), angleDeg, distanceMm, AngularSpanDeg: 0, PointCount: 1);

    [Fact]
    public void Transform_IdentityHomography_NoOriginOrRotation_ReturnsSensorLocalCartesianDirectly()
    {
        var transform = new CoordinateTransform(Homography.Identity());

        var (xWallMm, yWallMm, u, v) = transform.Transform(MakeCluster(angleDeg: 0, distanceMm: 1000));

        Assert.Equal(1000.0, xWallMm, 6);
        Assert.Equal(0.0, yWallMm, 6);
        Assert.Equal(1000.0, u, 6);
        Assert.Equal(0.0, v, 6);
    }

    [Fact]
    public void Transform_IdentityHomography_NinetyDegreeBeam_MapsToWallYAxis()
    {
        var transform = new CoordinateTransform(Homography.Identity());

        var (xWallMm, yWallMm, u, v) = transform.Transform(MakeCluster(angleDeg: 90, distanceMm: 500));

        Assert.Equal(0.0, xWallMm, 6);
        Assert.Equal(500.0, yWallMm, 6);
        Assert.Equal(0.0, u, 6);
        Assert.Equal(500.0, v, 6);
    }

    [Fact]
    public void Transform_OriginOffset_TranslatesWallCoordinates()
    {
        var transform = new CoordinateTransform(Homography.Identity(), originXMm: 1000, originYMm: 2000);

        var (xWallMm, yWallMm, u, v) = transform.Transform(MakeCluster(angleDeg: 0, distanceMm: 0));

        Assert.Equal(1000.0, xWallMm, 6);
        Assert.Equal(2000.0, yWallMm, 6);
        Assert.Equal(1000.0, u, 6);
        Assert.Equal(2000.0, v, 6);
    }

    [Fact]
    public void Transform_NinetyDegreeMountingRotation_RotatesSensorLocalXAxisOntoWallYAxis()
    {
        var transform = new CoordinateTransform(Homography.Identity(), rotationDeg: 90);

        // Sensor-local beam straight ahead (angle 0) becomes a point along wall +Y after
        // a 90-degree mounting rotation is applied.
        var (xWallMm, yWallMm, _, _) = transform.Transform(MakeCluster(angleDeg: 0, distanceMm: 200));

        Assert.Equal(0.0, xWallMm, 6);
        Assert.Equal(200.0, yWallMm, 6);
    }

    [Fact]
    public void Transform_NonIdentityHomography_AppliesScaleAndTranslateToPixelSpace()
    {
        // px = 2*wallX + 10, py = 2*wallY + 20 (see Homography.FromRowMajor semantics).
        var homography = Homography.FromRowMajor(new[]
        {
            new[] { 2.0, 0.0, 10.0 },
            new[] { 0.0, 2.0, 20.0 },
            new[] { 0.0, 0.0, 1.0 }
        });
        var transform = new CoordinateTransform(homography);

        var (xWallMm, yWallMm, u, v) = transform.Transform(MakeCluster(angleDeg: 0, distanceMm: 100));

        Assert.Equal(100.0, xWallMm, 6);
        Assert.Equal(0.0, yWallMm, 6);
        Assert.Equal(210.0, u, 6);
        Assert.Equal(20.0, v, 6);
    }

    [Fact]
    public void Transform_FromCalibrationConfig_UsesConfiguredHomographyMatrix()
    {
        var calibration = new CalibrationConfig
        {
            Homography = new[]
            {
                new[] { 2.0, 0.0, 10.0 },
                new[] { 0.0, 2.0, 20.0 },
                new[] { 0.0, 0.0, 1.0 }
            }
        };
        var transform = new CoordinateTransform(calibration);

        var (xWallMm, yWallMm, u, v) = transform.Transform(MakeCluster(angleDeg: 0, distanceMm: 100));

        Assert.Equal(100.0, xWallMm, 6);
        Assert.Equal(0.0, yWallMm, 6);
        Assert.Equal(210.0, u, 6);
        Assert.Equal(20.0, v, 6);
    }

    [Fact]
    public void Transform_NullCalibration_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new CoordinateTransform((CalibrationConfig)null!));
    }

    [Fact]
    public void Transform_NullHomography_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new CoordinateTransform((Homography)null!));
    }
}
