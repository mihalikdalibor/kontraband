namespace Kontraband.Physics.Tests;

public sealed class DriveSolverTests
{
    private const double Dt = TestCar.Dt;
    private const double EngineInertia = 0.15;
    private const double WheelInertia = 0.8;

    // Celkový prevod 1. stupňa; každé z predných kolies dostáva polovicu.
    private const double TotalRatio = 3.3636 * 4.0667;
    private static readonly double[] Gearing = { 0.5 * TotalRatio, 0.5 * TotalRatio, 0, 0 };

    [Fact]
    public void OpenDifferential_EqualTorque()
    {
        var s = new DriveSolver();
        s.EngineSpeed = 300;
        double[] tyre = { -100, -300, 0, 0 };
        double[] brake = { 0, 0, 0, 0 };
        double w0 = s.WheelSpeed[0], w1 = s.WheelSpeed[1];

        s.Step(Dt, EngineInertia, WheelInertia, 100, 0, 50, Gearing, tyre, brake);

        // Rozdielne odpory musia dať rozdielny rast ω, inak test nič nedokazuje.
        double raw0 = s.WheelSpeed[0] - w0;
        double raw1 = s.WheelSpeed[1] - w1;
        Assert.True(Math.Abs(raw0 - raw1) > 0.1, "odpory kolies sú rovnaké");

        // Po odrátaní tyreTorque musí byť zmena ω rovnaká na oboch kolesách.
        double drive0 = raw0 * WheelInertia / Dt - tyre[0];
        double drive1 = raw1 * WheelInertia / Dt - tyre[1];
        Assert.InRange(drive0, drive1 - 1e-6, drive1 + 1e-6);
        // Pohon musí existovať, inak by rovnosť platila aj pri nulovom momente.
        Assert.True(drive0 > 0, $"hnací moment na kolese 0 je {drive0:F3} Nm");
        Assert.True(drive0 >= 100, $"hnací moment na kolese 0 je len {drive0:F3} Nm");
    }

    [Fact]
    public void Clutch_LocksWithinCapacity()
    {
        var s = new DriveSolver();
        s.EngineSpeed = 100;
        for (int i = 0; i < 4; i++)
            s.WheelSpeed[i] = 10;
        double[] zero = { 0, 0, 0, 0 };

        for (int i = 0; i < 100; i++)
            s.Step(Dt, EngineInertia, WheelInertia, 0, 0, 1e6, Gearing, zero, zero);

        double locked = 0;
        for (int i = 0; i < 4; i++)
            locked += Gearing[i] * s.WheelSpeed[i];
        Assert.InRange(s.EngineSpeed, locked - 0.01, locked + 0.01);
    }

    [Fact]
    public void Clutch_LimitsTorque()
    {
        var s = new DriveSolver();
        s.EngineSpeed = 300;
        double[] zero = { 0, 0, 0, 0 };

        s.Step(Dt, EngineInertia, WheelInertia, 200, 0, 50, Gearing, zero, zero);

        Assert.True(Math.Abs(s.ClutchTorque) <= 50 + 1e-9, $"|ClutchTorque|={Math.Abs(s.ClutchTorque)}");
        // Spojka má prenášať moment, inak by bolo ohraničenie triviálne splnené.
        Assert.True(Math.Abs(s.ClutchTorque) > 1, "spojka neprenáša žiadny moment");
    }

    [Fact]
    public void Brake_HoldsExactlyZero()
    {
        var s = new DriveSolver();
        double[] tyre = { 200, 200, 200, 200 };
        double[] brake = { 300, 300, 300, 300 };

        for (int i = 0; i < 1000; i++)
        {
            s.Step(Dt, EngineInertia, WheelInertia, 0, 0, 190, Gearing, tyre, brake);
            for (int w = 0; w < 4; w++)
                Assert.Equal(0.0, s.WheelSpeed[w]);
        }
    }

    [Fact]
    public void EngineFriction_StopsEngineWithoutReversing()
    {
        var s = new DriveSolver();
        s.EngineSpeed = 100;
        double[] zero = { 0, 0, 0, 0 };

        for (int i = 0; i < 5000; i++)
        {
            s.Step(Dt, EngineInertia, WheelInertia, 0, 14, 0, Gearing, zero, zero);
            Assert.True(s.EngineSpeed >= -1e-12, $"motor sa roztočil spätne: {s.EngineSpeed}");
        }

        Assert.InRange(Math.Abs(s.EngineSpeed), 0, 1e-9);
    }
}
