namespace Kontraband.Physics.Tests;

public sealed class GroundTests
{
    [Fact]
    public void Slope_RisesTowardsMinusZ()
    {
        var s = new PlaneGround(slope: 0.2).Sample(0, -10);

        Assert.InRange(s.Height, 2 - 1e-12, 2 + 1e-12);
        // normála = normalize(0, 1, slope): pri slope 0.2 je jej Y zložka 1/√1.04
        double expectedUp = 1 / Math.Sqrt(1.04);
        Assert.InRange(s.Normal.Y, expectedUp - 1e-12, expectedUp + 1e-12);
    }

    [Fact]
    public void Slope_FallsTowardsPlusZ()
    {
        var s = new PlaneGround(slope: 0.2).Sample(0, 10);
        Assert.InRange(s.Height, -2 - 1e-12, -2 + 1e-12);
    }

    [Fact]
    public void Flat_DefaultsToZeroHeightAndUpNormal()
    {
        var s = new PlaneGround().Sample(3, 7);
        Assert.InRange(s.Height, -1e-12, 1e-12);
        Assert.InRange(s.Normal.X, -1e-12, 1e-12);
        Assert.InRange(s.Normal.Y, 1 - 1e-12, 1 + 1e-12);
        Assert.InRange(s.Normal.Z, -1e-12, 1e-12);
        Assert.InRange(s.FrictionScale, 1 - 1e-12, 1 + 1e-12);
    }

    [Fact]
    public void FrictionScale_IsReturnedBySample()
    {
        var s = new PlaneGround(frictionScale: 2).Sample(0, 0);
        Assert.InRange(s.FrictionScale, 2 - 1e-12, 2 + 1e-12);
    }
}
