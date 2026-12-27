namespace Kontraband.Physics.Tests;

public sealed class GridGroundTests
{
    // Mriežka size × size s bunkou 1 m; výška v bode (x, z) je −slope·z, ako PlaneGround(slope).
    private static GridGround SlopeGrid(int size, double origin, double slope)
    {
        var heights = new float[size * size];
        for (int row = 0; row < size; row++)
            for (int column = 0; column < size; column++)
                heights[row * size + column] = (float)(-slope * (origin + row));

        return new GridGround(origin, origin, 1, size, size, heights, new byte[size * size], new double[] { 1.0 });
    }

    private static void AssertNear(double expected, double actual, double tolerance) =>
        Assert.True(Math.Abs(actual - expected) <= tolerance, $"očakávané {expected}, namerané {actual}");

    [Fact]
    public void PlaneSlope_MatchesPlaneGround()
    {
        var grid = SlopeGrid(21, -10, 0.2);
        var plane = new PlaneGround(slope: 0.2);

        foreach (int i in new[] { -8, -4, 0, 4, 8 })
            foreach (int j in new[] { -8, -4, 0, 4, 8 })
            {
                var g = grid.Sample(i + 0.3, j + 0.6);
                var p = plane.Sample(i + 0.3, j + 0.6);

                AssertNear(p.Height, g.Height, 1e-6);
                AssertNear(p.Normal.X, g.Normal.X, 1e-6);
                AssertNear(p.Normal.Y, g.Normal.Y, 1e-6);
                AssertNear(p.Normal.Z, g.Normal.Z, 1e-6);
            }
    }

    [Fact]
    public void Height_IsBilinear()
    {
        // Vrcholy: (0,0)=0, (1,0)=1, (0,1)=2, (1,1)=3; riadok rastie s +Z.
        var grid = new GridGround(0, 0, 1, 2, 2, new float[] { 0, 1, 2, 3 }, new byte[4], new double[] { 1.0 });

        AssertNear(1.5, grid.Sample(0.5, 0.5).Height, 1e-9);
        AssertNear(0.25, grid.Sample(0.25, 0).Height, 1e-9);
    }

    [Fact]
    public void GetHeight_ReturnsVertexValues()
    {
        var grid = new GridGround(0, 0, 1, 2, 2, new float[] { 0, 1, 2, 3 }, new byte[4], new double[] { 1.0 });

        AssertNear(0, grid.GetHeight(0, 0), 1e-9);
        AssertNear(1, grid.GetHeight(1, 0), 1e-9);
        AssertNear(2, grid.GetHeight(0, 1), 1e-9);
        AssertNear(3, grid.GetHeight(1, 1), 1e-9);
    }

    [Fact]
    public void Outside_ClampsToEdge()
    {
        var grid = new GridGround(0, 0, 1, 2, 2, new float[] { 0, 1, 2, 3 }, new byte[4], new double[] { 1.0 });

        AssertNear(0, grid.Sample(-5, 0).Height, 1e-9);
        AssertNear(3, grid.Sample(9, 9).Height, 1e-9);
    }

    [Fact]
    public void Friction_ByNearestVertex_AndSetFriction()
    {
        // Vrcholy povrchov: (0,0)=0, (1,0)=1, (0,1)=0, (1,1)=1; trenie povrchu 0 je 1, povrchu 1 je 0.5.
        var grid = new GridGround(0, 0, 1, 2, 2, new float[4], new byte[] { 0, 1, 0, 1 }, new double[] { 1.0, 0.5 });

        AssertNear(1.0, grid.Sample(0.4, 0).FrictionScale, 1e-9);
        AssertNear(0.5, grid.Sample(0.6, 0).FrictionScale, 1e-9);

        grid.SetFriction(1, 0.3);
        AssertNear(0.3, grid.Sample(0.6, 0).FrictionScale, 1e-9);
    }

    [Fact]
    public void GetSurface_ReturnsNearestVertexSurface()
    {
        var grid = new GridGround(0, 0, 1, 2, 2, new float[4], new byte[] { 0, 1, 0, 1 }, new double[] { 1.0, 0.5 });

        Assert.Equal(0, grid.GetSurface(0.4, 0));
        Assert.Equal(1, grid.GetSurface(0.6, 0));
    }

    [Theory]
    [InlineData(2, 2, 3, 4)] // dĺžka výšok nesedí
    [InlineData(2, 2, 4, 3)] // dĺžka povrchov nesedí
    [InlineData(1, 2, 2, 2)] // stĺpce menej ako 2
    [InlineData(2, 1, 2, 2)] // riadky menej ako 2
    public void BadSizes_Throw(int columns, int rows, int heightCount, int surfaceCount)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
        {
            _ = new GridGround(0, 0, 1, columns, rows, new float[heightCount], new byte[surfaceCount], new double[] { 1.0 });
        });
    }

    [Fact]
    public void Vehicle_HoldsOnGridSlope()
    {
        var grid = SlopeGrid(41, -20, 0.2);
        var v = new Vehicle(TestCar.Load(), grid);
        v.PlaceOnGround(0, 0, 0);
        v.Inputs.Handbrake = 1;
        v.Inputs.TargetGear = 1;
        TestCar.Run(v, 2.0);

        var start = v.Position;
        double maxDisplacement = 0;
        TestCar.Run(v, 10.0, (veh, _) =>
        {
            maxDisplacement = Math.Max(maxDisplacement, (veh.Position - start).Length);
            return false;
        });

        Assert.True(maxDisplacement < 0.001, $"auto na mriežke sa posunulo o {maxDisplacement * 1000:F2} mm");
    }
}
