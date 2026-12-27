namespace Kontraband.Physics.Tests;

public sealed class DrivetrainTests
{
    private const double Dt = TestCar.Dt;
    private const double EngineInertia = 0.15;
    private const double WheelInertia = 0.8;

    // Prevod 1. stupňa je 3.3636 · 4.0667; každé z predných kolies dostáva polovicu.
    private static readonly double[] FirstGearing = { 6.84, 6.84, 0, 0 };

    [Fact]
    public void Idle_HoldsRpm()
    {
        var v = TestCar.Create();
        double minRpm = double.PositiveInfinity, maxRpm = double.NegativeInfinity;
        TestCar.Run(v, 5.0, (veh, _) =>
        {
            minRpm = Math.Min(minRpm, veh.EngineRpm);
            maxRpm = Math.Max(maxRpm, veh.EngineRpm);
            return false;
        });

        Assert.InRange(minRpm, 750, 850);
        Assert.InRange(maxRpm, 750, 850);
        Assert.True(v.EngineRunning);
    }

    [Fact]
    public void Limiter_CapsRpm()
    {
        var v = TestCar.Create();
        v.Inputs.Throttle = 1;
        double maxRpm = 0;
        TestCar.Run(v, 3.0, (veh, _) =>
        {
            maxRpm = Math.Max(maxRpm, veh.EngineRpm);
            return false;
        });

        Assert.True(maxRpm <= 6700, $"otáčky dosiahli {maxRpm:F0}");
        // Overenie, že beh limiter naozaj dosiahne, inak by ohraničenie nebolo testované.
        Assert.True(maxRpm > 6000, $"otáčky nedosiahli limiter, max {maxRpm:F0}");
    }

    [Theory]
    [InlineData(1500.0, 100.0)]
    [InlineData(3750.0, 127.0)]
    [InlineData(6000.0, 114.6)]
    public void Engine_NetTorqueMatchesTable(double rpm, double expected)
    {
        var e = new Engine(TestCar.Load());
        e.Running = true;

        double net = e.CombustionTorque(rpm, 1, false) - e.Friction(rpm);
        Assert.InRange(net, expected - 0.1, expected + 0.1);
    }

    [Fact]
    public void Engine_StallsAndRestarts()
    {
        var e = new Engine(TestCar.Load());
        e.Running = true;
        var s = new DriveSolver();
        s.EngineSpeed = 800 * 2 * Math.PI / 60;
        double[] braked = { 5000, 5000, 5000, 5000 };

        // Zabrzdené kolesá a spojka 190 Nm: motor sa dotiahne na nulu a zhasne pod 400 ot./min.
        RunEngine(e, s, 2.0, 190, braked, starter: false);
        Assert.False(e.Running, "motor nezhasol");
        Assert.InRange(Math.Abs(s.EngineSpeed), 0.0, 1e-9);

        // Bez spojky štartér roztočí motor, ten sa vráti do behu.
        RunEngine(e, s, 2.0, 0, braked, starter: true);
        Assert.True(e.Running, "štartér motor nespustil");
        double rpm = s.EngineSpeed * 60 / (2 * Math.PI);
        Assert.True(rpm > 700, $"motor po štarte má {rpm:F0} ot./min");
    }

    // Harness iba posúva motor a kolesá; zhasnutie a štart robí sám Engine.
    private static void RunEngine(Engine e, DriveSolver s, double seconds, double clutch, double[] brake, bool starter)
    {
        double[] tyre = { 0, 0, 0, 0 };
        int steps = (int)Math.Round(seconds / Dt);
        for (int i = 0; i < steps; i++)
        {
            double rpm = s.EngineSpeed * 60 / (2 * Math.PI);
            double torque = e.CombustionTorque(rpm, 0, starter);
            s.Step(Dt, EngineInertia, WheelInertia, torque, e.Friction(rpm), clutch, FirstGearing, tyre, brake);
        }
    }

    [Fact]
    public void IdleInFirst_DoesNotCreep()
    {
        var v = TestCar.Create();
        v.Inputs.TargetGear = 1;
        var start = v.Position;
        double maxDisplacement = 0;
        TestCar.Run(v, 5.0, (veh, _) =>
        {
            maxDisplacement = Math.Max(maxDisplacement, (veh.Position - start).Length);
            return false;
        });

        Assert.True(maxDisplacement < 0.05, $"auto sa posunulo o {maxDisplacement:F3} m");
        Assert.True(v.EngineRunning);
    }

    [Fact]
    public void Reverse_DrivesBackwards()
    {
        var v = TestCar.Create();
        v.Inputs.TargetGear = -1;
        v.Inputs.Throttle = 0.5;
        TestCar.Run(v, 3.0);

        Assert.True(v.ForwardSpeed < -1, $"rýchlosť vpred je {v.ForwardSpeed:F2} m/s");
    }

    [Fact]
    public void ReverseRefusedAtSpeed()
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(50 / 3.6, 3);
        v.Inputs.TargetGear = -1;

        bool leftThird = false;
        TestCar.Run(v, 1.0, (veh, _) =>
        {
            if (veh.Gear != 3)
                leftThird = true;
            return false;
        });

        Assert.False(leftThird, "couvacia jednotka sa zaradila pri 50 km/h");
        Assert.Equal(3, v.Gear);
    }

    [Fact]
    public void HillStart_20Percent()
    {
        // Heading 0: čelo smeruje hore svahom (−Z).
        var v = new Vehicle(TestCar.Load(), new PlaneGround(slope: 0.2));
        v.PlaceOnGround(0, 0, 0);
        v.Inputs.Handbrake = 1;
        v.Inputs.TargetGear = 1;
        double z0 = v.Position.Z;

        // Cúvnutie = posun k +Z (dole svahom).
        double maxRollback = 0;
        Func<Vehicle, double, bool> track = (veh, _) =>
        {
            maxRollback = Math.Max(maxRollback, veh.Position.Z - z0);
            return false;
        };

        TestCar.Run(v, 1.0, track);
        v.Inputs.Throttle = 1;
        TestCar.Run(v, 0.4, track);
        v.Inputs.Handbrake = 0;
        TestCar.Run(v, 5.0, track);

        Assert.True(maxRollback < 0.05, $"cúvnutie {maxRollback:F3} m");
        Assert.True(v.ForwardSpeed > 20 / 3.6, $"po 5 s je rýchlosť {v.ForwardSpeed * 3.6:F1} km/h");
    }

    [Fact]
    public void StalledInGear_HoldsCarOnGentleSlope_AndStarterRestarts()
    {
        var ground = new PlaneGround(slope: 0.05);
        var v = new Vehicle(TestCar.Load(), ground);
        v.PlaceOnGround(0, 0, Math.PI);
        v.Inputs.Handbrake = 1;
        v.Inputs.TargetGear = 1;

        // Zhasnutie živou zmenou konfigurácie: pri desatinovom momente motor nedokáže prekonať vlastné trenie.
        v.Configure(TestCar.Load(("engine.torqueScale", 0.01)));
        TestCar.Run(v, 10.0, (veh, _) => !veh.EngineRunning);
        Assert.False(v.EngineRunning, "motor s torqueScale 0.01 sa nezhasol");
        v.Configure(TestCar.Load());

        // Zhasnutý motor v zaradenej jednotke drží auto na ručnej brzde a po jej uvoľnení.
        TestCar.Run(v, 2.0);
        v.Inputs.Handbrake = 0;
        TestCar.Run(v, 1.0);
        var start = v.Position;
        double maxDisplacement = 0;
        TestCar.Run(v, 5.0, (veh, _) =>
        {
            maxDisplacement = Math.Max(maxDisplacement, (veh.Position - start).Length);
            return false;
        });
        Assert.True(maxDisplacement < 0.05, $"zhasnuté auto sa posunulo o {maxDisplacement:F3} m");
        Assert.False(v.EngineRunning, "motor sa počas držania znovu spustil");

        // Kontrola: rovnaké auto na neutráli bez ručnej brzdy sa na svahu rozbehne.
        var control = new Vehicle(TestCar.Load(), new PlaneGround(slope: 0.05));
        control.PlaceOnGround(0, 0, Math.PI);
        var controlStart = control.Position;
        TestCar.Run(control, 5.0);
        double controlRoll = (control.Position - controlStart).Length;
        Assert.True(controlRoll > 0.5, $"kontrolné auto sa na neutráli posunulo len o {controlRoll:F3} m");

        // Štartér pri ručnej brzde a v neutráli spustí motor, potom sa ustáli na voľnobehu.
        v.Inputs.Handbrake = 1;
        v.Inputs.TargetGear = 0;
        TestCar.Run(v, 1.0);
        v.Inputs.Starter = true;
        TestCar.Run(v, 2.0, (veh, _) => veh.EngineRunning);
        Assert.True(v.EngineRunning, "štartér v neutráli motor nespustil");
        v.Inputs.Starter = false;
        TestCar.Run(v, 2.0);
        Assert.InRange(v.EngineRpm, 750, 850);
    }

    [Fact]
    public void GearChangeMidShift_EndsInLastTarget()
    {
        var t = new Transmission(TestCar.Load());
        t.Gear = 1;
        t.Step(Dt, 2000, 2000, 2, 0.5);
        Assert.True(t.IsShifting, "radenie sa nezačalo");

        // Polovica radenia (0.4 s): zmena cieľa na 3.
        for (int i = 0; i < 200; i++)
            t.Step(Dt, 2000, 2000, 2, 0.5);
        for (int i = 0; i < 5000 && t.IsShifting; i++)
            t.Step(Dt, 2000, 2000, 3, 0.5);

        Assert.False(t.IsShifting, "radenie sa neskončilo");
        Assert.Equal(3, t.Gear);
    }

    // Prírastok rýchlosti za 1 s plného plynu na 3. prevode pri 60 km/h.
    private static double ThirdGearGain(params (string Key, double Value)[] overrides)
    {
        var v = TestCar.Create(overrides: overrides);
        v.SetForwardSpeed(60 / 3.6, 3);
        v.Inputs.TargetGear = 3;
        v.Inputs.Throttle = 1;
        double before = v.ForwardSpeed;
        TestCar.Run(v, 1.0);
        return v.ForwardSpeed - before;
    }

    [Fact]
    public void TorqueScale_ScalesAcceleration()
    {
        double baseline = ThirdGearGain(("engine.torqueScale", 1.0));
        double scaled = ThirdGearGain(("engine.torqueScale", 1.2));

        Assert.True(baseline > 0, $"základný prírastok je {baseline:F3} m/s");
        Assert.True(scaled >= baseline * 1.15,
            $"pri torqueScale 1.2 je prírastok {scaled:F3} m/s, základný {baseline:F3} m/s");
    }

    [Fact]
    public void GearboxEfficiency_ReducesAcceleration()
    {
        double full = ThirdGearGain(("gearbox.efficiency", 1.0));
        double lossy = ThirdGearGain(("gearbox.efficiency", 0.94));

        Assert.True(full > 0, $"prírastok pri účinnosti 1.0 je {full:F3} m/s");
        double ratio = lossy / full;
        Assert.InRange(ratio, 0.88, 0.96);
    }
}
