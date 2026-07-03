using Strikeout.SensorService.Transform;
using Strikeout.Shared.Config;
using Xunit;

namespace Strikeout.SensorService.Tests.TransformTests;

public class TargetGridMapperTests
{
    // Canonical defaults (docs/10_canonical_decisions.md, 10.2 / 10_canonical_decisions.md):
    // 1920x1200 active rect, 3x3 grid margin 80px, 5x5 grid margin 40px.
    private static CalibrationConfig DefaultCalibration() => new();

    [Theory]
    [InlineData(80.0, 80.0, 0)] // top-left corner of the margin-trimmed 3x3 grid -> cell 0
    [InlineData(960.0, 600.0, 4)] // grid center -> middle cell
    [InlineData(1839.9, 1119.9, 8)] // just inside bottom-right -> last cell
    public void MapToCell_3x3_KnownInteriorPoints_ReturnExpectedCell(double u, double v, int expectedCell)
    {
        var mapper = new TargetGridMapper(DefaultCalibration());

        var cell = mapper.MapToCell(u, v, use5x5: false);

        Assert.Equal(expectedCell, cell);
    }

    [Theory]
    [InlineData(79.9, 80.0)] // just left of the margin boundary
    [InlineData(80.0, 79.9)] // just above the margin boundary
    [InlineData(1840.0, 600.0)] // exactly on the exclusive right margin boundary
    [InlineData(960.0, 1120.0)] // exactly on the exclusive bottom margin boundary
    [InlineData(-10.0, -10.0)] // outside the display rect entirely
    [InlineData(3000.0, 3000.0)] // outside the display rect entirely
    public void MapToCell_3x3_OutsideGridOrOnMargin_ReturnsMinusOne(double u, double v)
    {
        var mapper = new TargetGridMapper(DefaultCalibration());

        var cell = mapper.MapToCell(u, v, use5x5: false);

        Assert.Equal(-1, cell);
    }

    [Theory]
    [InlineData(40.0, 40.0, 0)] // top-left corner of the margin-trimmed 5x5 grid -> cell 0
    [InlineData(1879.9, 1159.9, 24)] // just inside bottom-right -> last cell
    public void MapToCell_5x5_KnownInteriorPoints_ReturnExpectedCell(double u, double v, int expectedCell)
    {
        var mapper = new TargetGridMapper(DefaultCalibration());

        var cell = mapper.MapToCell(u, v, use5x5: true);

        Assert.Equal(expectedCell, cell);
    }

    [Theory]
    [InlineData(39.9, 40.0)]
    [InlineData(1880.0, 600.0)]
    public void MapToCell_5x5_OutsideGridOrOnMargin_ReturnsMinusOne(double u, double v)
    {
        var mapper = new TargetGridMapper(DefaultCalibration());

        var cell = mapper.MapToCell(u, v, use5x5: true);

        Assert.Equal(-1, cell);
    }

    [Fact]
    public void MapToCell_SamePoint_DiffersBetween3x3And5x5DueToDifferentMargins()
    {
        var mapper = new TargetGridMapper(DefaultCalibration());

        // (60, 60) sits inside the 3x3 grid's trimmed area (margin 80 excludes it: 60 < 80)
        // but is within the 5x5 grid's trimmed area (margin 40 includes it: 60 >= 40).
        var cell3x3 = mapper.MapToCell(60.0, 60.0, use5x5: false);
        var cell5x5 = mapper.MapToCell(60.0, 60.0, use5x5: true);

        Assert.Equal(-1, cell3x3);
        Assert.Equal(0, cell5x5);
    }

    [Fact]
    public void MapToCell_EachCellCenter_MapsToDistinctSequentialRowMajorIndex()
    {
        var calibration = new CalibrationConfig
        {
            ActiveDisplayRect = new DisplayRect { X = 0, Y = 0, Width = 300, Height = 300 },
            Grid3x3 = new GridLayout { Rows = 3, Cols = 3, MarginPx = 0 }
        };
        var mapper = new TargetGridMapper(calibration);

        // Each cell is 100x100; sample the center of every cell in row-major order.
        var expected = 0;
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var u = (col * 100.0) + 50.0;
                var v = (row * 100.0) + 50.0;

                Assert.Equal(expected, mapper.MapToCell(u, v, use5x5: false));
                expected++;
            }
        }
    }

    [Fact]
    public void MapToCell_ZeroRowsOrCols_ReturnsMinusOne()
    {
        var calibration = new CalibrationConfig
        {
            Grid3x3 = new GridLayout { Rows = 0, Cols = 3, MarginPx = 80 }
        };
        var mapper = new TargetGridMapper(calibration);

        var cell = mapper.MapToCell(500.0, 500.0, use5x5: false);

        Assert.Equal(-1, cell);
    }

    [Fact]
    public void Constructor_NullCalibration_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new TargetGridMapper(null!));
    }
}
