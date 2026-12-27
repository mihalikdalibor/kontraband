namespace Kontraband.Physics.Tests;

public sealed class GravityTests
{
    private const double MassKg = 980 + 75;

    [Theory]
    [InlineData(0.0)]
    [InlineData(Math.PI)]
    public void FreeRoll_AcceleratesDownhill(double heading)
    {
        // Bez TestCar.Create: ten by auto rozbehol ešte pred meraním.
        var v = new Vehicle(TestCar.Load(), new PlaneGround(slope: 0.2));
        v.PlaceOnGround(0, 0, heading);

        double minVz = double.PositiveInfinity;
        TestCar.Run(v, 5.0, (veh, _) =>
        {
            minVz = Math.Min(minVz, veh.LinearVelocity.Z);
            return false;
        });

        // Svah stúpa smerom k −Z, takže dole je +Z; g·sinθ pri 0.2 je asi 1.92 m/s².
        Assert.True(minVz >= -1e-6, $"auto sa pohlo proti smeru svahu, min vz={minVz}");
        Assert.InRange(Math.Abs(v.ForwardSpeed), 8.72 * 0.97, 8.72 * 1.03);
    }

    [Fact]
    public void SideSlope_LoadsDownhillWheels()
    {
        var v = new Vehicle(TestCar.Load(), new PlaneGround(slope: 0.3));
        v.PlaceOnGround(0, 0, Math.PI / 2);
        v.Inputs.Handbrake = 1;
        TestCar.Run(v, 4.0);

        // Heading π/2 je pravá strana dole: +X (vpravo) sa otočí na +Z, čo je smer svahu dole.
        double rightZ = v.Orientation.Rotate(new Vec3(1, 0, 0)).Z;
        Assert.True(rightZ > 0.9, $"pravá strana nesmeruje dole svahom (z={rightZ:F3})");

        double fl = v.GetWheel(0).NormalForce;
        double fr = v.GetWheel(1).NormalForce;
        double rl = v.GetWheel(2).NormalForce;
        double rr = v.GetWheel(3).NormalForce;
        Assert.True(fr > fl, $"predná náprava: pravé {fr:F0} N, ľavé {fl:F0} N");
        Assert.True(rr > rl, $"zadná náprava: pravé {rr:F0} N, ľavé {rl:F0} N");

        double expectedSum = MassKg * 9.81 * Math.Cos(Math.Atan(0.3));
        Assert.InRange(fl + fr + rl + rr, expectedSum * 0.99, expectedSum * 1.01);
        Assert.InRange(v.TiltDegrees, 1.0, 4.0);
    }

    [Fact]
    public void SideSlope_DriftsDownhill()
    {
        var v = new Vehicle(TestCar.Load(), new PlaneGround(slope: 0.3));
        v.PlaceOnGround(0, 0, Math.PI / 2);
        v.SetForwardSpeed(30 / 3.6, 0);
        v.Inputs.Steer = 0;

        double z0 = v.Position.Z;
        TestCar.Run(v, 3.0);

        Assert.True(v.Position.Z - z0 >= 0.3, $"posun k +Z je {v.Position.Z - z0:F3} m");
    }

    [Fact]
    public void SideSlope_RolloverLimit()
    {
        var low = new Vehicle(TestCar.Load(), new PlaneGround(slope: 0.6));
        low.PlaceOnGround(0, 0, Math.PI / 2);
        low.Inputs.Handbrake = 1;
        double maxLowTilt = 0;
        TestCar.Run(low, 6.0, (veh, _) =>
        {
            maxLowTilt = Math.Max(maxLowTilt, veh.TiltDegrees);
            return false;
        });
        Assert.True(maxLowTilt < 10, $"na svahu 0.6 sa auto nakleklo o {maxLowTilt:F1}°");

        var high = new Vehicle(TestCar.Load(), new PlaneGround(slope: 1.2, frictionScale: 2));
        high.PlaceOnGround(0, 0, Math.PI / 2);
        high.Inputs.Handbrake = 1;
        double maxHighTilt = 0;
        TestCar.Run(high, 6.0, (veh, _) =>
        {
            maxHighTilt = Math.Max(maxHighTilt, veh.TiltDegrees);
            return false;
        });
        Assert.True(maxHighTilt > 45, $"na strmom svahu sa auto nakleklo najviac o {maxHighTilt:F1}°");
    }
}
