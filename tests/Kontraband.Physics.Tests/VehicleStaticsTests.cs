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
}
