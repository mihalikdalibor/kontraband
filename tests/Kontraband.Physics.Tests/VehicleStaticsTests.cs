namespace Kontraband.Physics.Tests;

public sealed class VehicleStaticsTests
{
    private const double TotalMassKg = 980 + 75;

    [Fact]
    public void RestsOnFlat()
    {
        var v = TestCar.Create();
        var start = v.Position;
        double maxDisplacement = 0;
        TestCar.Run(v, 5.0, (veh, _) =>
        {
            maxDisplacement = Math.Max(maxDisplacement, (veh.Position - start).Length);
            return false;
        });

        Assert.InRange(maxDisplacement, 0.0, 0.0001);

        double total = 0, front = 0;
        for (int i = 0; i < 4; i++)
        {
            double fz = v.GetWheel(i).NormalForce;
            total += fz;
            if (i < 2)
                front += fz;
        }
        double weight = TotalMassKg * 9.81;
        Assert.InRange(total, weight * 0.995, weight * 1.005);
        Assert.InRange(front / total, 0.6 * (1 - 0.015), 0.6 * (1 + 0.015));

        // Pozícia karosérie je ťažisko; podložie je na y = 0.
        Assert.InRange(v.Position.Y, 0.53 - 0.005, 0.53 + 0.005);
    }

    [Fact]
    public void StopsWithoutOscillation()
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(30 / 3.6, 0);
        v.Inputs.Brake = 0.3;

        double stopped = TestCar.Run(v, 30.0, (veh, _) => Math.Abs(veh.ForwardSpeed) < 0.05);
        Assert.True(stopped < 30.0, "auto sa v 30 s nezastavilo");

        TestCar.Run(v, 5.0);

        double maxSpeed = 0;
        TestCar.Run(v, 1.0, (veh, _) =>
        {
            maxSpeed = Math.Max(maxSpeed, Math.Abs(veh.ForwardSpeed));
            return false;
        });
        Assert.True(maxSpeed < 0.001, $"rýchlosť 5 s po zastavení dosiahla {maxSpeed:G3} m/s");
    }

    [Fact]
    public void CargoCompressesSuspension()
    {
        var v = TestCar.Create(overrides: ("mass.cargo", 300.0));

        // Auto sa po položení na pružiny usadí až za niekoľko sekúnd.
        TestCar.Run(v, 5.0);

        // Statické stlačenie z pružín: F·podiel / tuhosť, pre každú nápravu polovica kolies.
        double frontTravel = 300 * 9.81 * 0.6 / 2 / 17700;
        double rearTravel = 300 * 9.81 * 0.4 / 2 / 14600;
        for (int i = 0; i < 2; i++)
            Assert.InRange(v.GetWheel(i).SuspensionTravel, frontTravel * 0.9, frontTravel * 1.1);
        for (int i = 2; i < 4; i++)
            Assert.InRange(v.GetWheel(i).SuspensionTravel, rearTravel * 0.9, rearTravel * 1.1);

        var start = v.Position;
        double maxDisplacement = 0;
        TestCar.Run(v, 2.0, (veh, _) =>
        {
            maxDisplacement = Math.Max(maxDisplacement, (veh.Position - start).Length);
            return false;
        });
        Assert.InRange(maxDisplacement, 0.0, 0.001);
    }

    [Fact]
    public void SteerRight_TurnsRight()
    {
        double Drive(double steer)
        {
            var v = TestCar.Create();
            v.SetForwardSpeed(30 / 3.6, 3);
            v.Inputs.TargetGear = 3;
            v.Inputs.Steer = steer;
            TestCar.Run(v, 2.0);
            return v.Position.X;
        }

        double right = Drive(0.3);
        double left = Drive(-0.3);

        Assert.True(right > 1, $"X po zatočení doprava je {right:F3} m");
        Assert.InRange(right + left, -0.001, 0.001);
    }

    [Fact]
    public void AcceptedGear_KeepsGearWhenReverseRefused()
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(50 / 3.6, 3);
        v.Inputs.TargetGear = -1;
        TestCar.Run(v, 1.0);

        Assert.Equal(3, v.AcceptedGear);
    }

    [Fact]
    public void AcceptedGear_FollowsReverseAtStandstill()
    {
        var v = TestCar.Create();
        v.Inputs.TargetGear = -1;
        TestCar.Run(v, 2.0);

        Assert.Equal(-1, v.AcceptedGear);
    }

    [Fact]
    public void WheelLyingOnSide_IsCarriedOnlyByTyreWidth()
    {
        // Spodné kolesá nesú auto hranou šírky pneumatiky (0.0875 m od náboja), nie celým polomerom.
        var clear = LyingOnSide(0.15);
        for (int i = 0; i < 4; i++)
            Assert.Equal(0.0, clear.GetWheel(i).NormalForce);

        var touching = LyingOnSide(0.05);
        Assert.True(touching.GetWheel(1).NormalForce > 0, "spodné pravé predné koleso sa nedotýka zeme");
        Assert.True(touching.GetWheel(3).NormalForce > 0, "spodné pravé zadné koleso sa nedotýka zeme");
        Assert.Equal(0.0, touching.GetWheel(0).NormalForce);
        Assert.Equal(0.0, touching.GetWheel(2).NormalForce);
    }

    [Fact]
    public void SmallCamber_ChangesLoadLittle()
    {
        // Pri státí na rovine je náklon nulový: šírka pneumatiky tu nesmie meniť zaťaženie kolies.
        var wide = TestCar.Create();
        var thin = TestCar.Create(overrides: ("tyre.width", 0.01));
        for (int i = 0; i < 4; i++)
        {
            double reference = thin.GetWheel(i).NormalForce;
            Assert.True(reference > 0, $"koleso {i} nemá záťaž");
            Assert.InRange(wide.GetWheel(i).NormalForce, reference * 0.995, reference * 1.005);
        }
    }

    // Auto na rovine, otočené o 90° okolo osi vpred; výška náboja spodných predných kolies je hubHeight.
    private static Vehicle LyingOnSide(double hubHeight)
    {
        const double frontTrack = 1.406;
        var v = new Vehicle(TestCar.Load(), new PlaneGround());
        v.PlaceOnGround(0, 0, 0);
        v.Orientation = Quat.FromAxisAngle(new Vec3(0, 0, -1), Math.PI / 2);
        v.Position = new Vec3(0, hubHeight + frontTrack / 2, 0);
        v.Step(TestCar.Dt);
        return v;
    }
}
