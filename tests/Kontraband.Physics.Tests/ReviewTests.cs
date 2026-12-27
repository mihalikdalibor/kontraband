using Xunit.Abstractions;

namespace Kontraband.Physics.Tests;

public sealed class ReviewTests
{
    // Polomer z kontroly zablokovania podľa plánu (0.2866, nie nominálnych 0.2916).
    private const double WheelRadiusForLockCheck = 0.2866;
    // Celkový prevod 3. stupňa: 1.3214 · 4.0667.
    private const double Gear3TotalRatio = 1.3214 * 4.0667;
    private const double StaticCgHeight = 0.53;
    private readonly ITestOutputHelper _out;

    public ReviewTests(ITestOutputHelper output)
    {
        _out = output;
    }

    public static IEnumerable<object[]> PanicBrakeCases()
    {
        foreach (int gear in new[] { 1, 2, 3 })
        {
            foreach (double kmh in new[] { 20.0, 50.0, 80.0 })
            {
                // Na 1. stupni 80 km/h nie je v rozsahu testu.
                if (gear == 1 && kmh == 80.0)
                    continue;
                foreach (double friction in new[] { 1.0, 0.6 })
                    yield return new object[] { gear, kmh, friction };
            }
        }
    }

    [Theory]
    [MemberData(nameof(PanicBrakeCases))]
    public void PanicBrake_DoesNotStallEngine(int gear, double kmh, double frictionScale)
    {
        var v = TestCar.Create(new PlaneGround(frictionScale: frictionScale));
        v.SetForwardSpeed(kmh / 3.6, gear);
        v.Inputs.TargetGear = gear;
        v.Inputs.Throttle = 0;
        v.Inputs.Brake = 1;

        bool stalled = false, stopped = false;
        double stopTime = 0, minRpm = double.PositiveInfinity;
        TestCar.Run(v, 60.0, (veh, t) =>
        {
            if (!veh.EngineRunning)
                stalled = true;
            minRpm = Math.Min(minRpm, veh.EngineRpm);
            if (!stopped && Math.Abs(veh.ForwardSpeed) < 0.05)
            {
                stopped = true;
                stopTime = t;
            }
            return stopped && t >= stopTime + 1.0;
        });

        _out.WriteLine($"{gear}. stupeň, {kmh} km/h, trenie {frictionScale}: zastavenie v {stopTime:F2} s, najnižšie {minRpm:F0} ot./min, na konci {v.EngineRpm:F0} ot./min");
        Assert.True(stopped, $"auto sa do 60 s nezastavilo, rýchlosť {v.ForwardSpeed:F2} m/s");
        Assert.False(stalled, "motor zhasol pri prudkom brzdení");
        Assert.InRange(v.EngineRpm, 740, 860);
    }

    [Fact]
    public void SuddenStopFromOutside_DoesNotStallEngine()
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(12, 2);
        v.Inputs.TargetGear = 2;
        v.Inputs.Throttle = 0;
        TestCar.Run(v, 0.2);
        Assert.True(v.ForwardSpeed > 5, $"pred nárazom je rýchlosť iba {v.ForwardSpeed:F2} m/s");

        // Náraz zvonka: lineárna rýchlosť karosérie sa zrazu vynuluje.
        v.LinearVelocity = Vec3.Zero;

        bool stalled = false;
        double minRpm = double.PositiveInfinity;
        TestCar.Run(v, 2.0, (veh, _) =>
        {
            if (!veh.EngineRunning)
                stalled = true;
            minRpm = Math.Min(minRpm, veh.EngineRpm);
            return false;
        });

        _out.WriteLine($"po náraze: najnižšie {minRpm:F0} ot./min, na konci {v.EngineRpm:F0} ot./min");
        Assert.False(stalled, "motor zhasol po náraze zvonka");
        Assert.True(v.EngineRunning, "motor po 2 s od nárazu nebeží");
    }

    [Fact]
    public void Abs_WorksInReverse()
    {
        var withAbs = ReverseBrakeLocks(absEnabled: 1);
        var withoutAbs = ReverseBrakeLocks(absEnabled: 0);
        _out.WriteLine($"ABS zapnutý: vzoriek nad 10 km/h {withAbs.Samples}, zablokovaných {withAbs.Locked}; ABS vypnutý: zablokovaných predných {withoutAbs.FrontLocked} z {withoutAbs.Samples}");

        Assert.True(withAbs.Samples > 0, "couvanie nad 10 km/h sa nezachytilo");
        Assert.Equal(0, withAbs.Locked);
        Assert.True(withoutAbs.FrontLocked > 0, "kontrola: bez ABS sa pri couvaní nezablokovalo žiadne predné koleso");
    }

    // Vracia počet vzoriek nad 10 km/h, počet vzoriek so zablokovaným kolesom a počet vzoriek so zablokovaným predným kolesom.
    private static (int Samples, int Locked, int FrontLocked) ReverseBrakeLocks(double absEnabled)
    {
        var v = TestCar.Create(overrides: ("abs.enabled", absEnabled));
        v.SetForwardSpeed(-10, 0);
        v.Inputs.Brake = 1;

        int samples = 0, locked = 0, frontLocked = 0;
        TestCar.Run(v, 3.0, (veh, _) =>
        {
            double speed = Math.Abs(veh.ForwardSpeed);
            if (speed > 10 / 3.6)
            {
                samples++;
                bool anyLocked = false, frontIsLocked = false;
                for (int i = 0; i < 4; i++)
                {
                    if (Math.Abs(veh.GetWheel(i).SpinRate) * WheelRadiusForLockCheck < 0.05 * speed)
                    {
                        anyLocked = true;
                        if (i < 2)
                            frontIsLocked = true;
                    }
                }
                if (anyLocked)
                    locked++;
                if (frontIsLocked)
                    frontLocked++;
            }
            return false;
        });
        return (samples, locked, frontLocked);
    }

    [Fact]
    public void FirstGear_EngagesWhileRollingBack()
    {
        // Heading 0: čelo ide hore svahom (−Z), auto sa kotúľa dozadu (+Z).
        var v = new Vehicle(TestCar.Load(), new PlaneGround(slope: 0.2));
        v.PlaceOnGround(0, 0, 0);
        TestCar.Run(v, 0.7);
        Assert.True(v.ForwardSpeed < -0.5, $"pred zaradením sa auto nerozbieha dozadu, rýchlosť {v.ForwardSpeed:F2} m/s");

        v.Inputs.TargetGear = 1;
        v.Inputs.Throttle = 1;
        TestCar.Run(v, 6.0);

        _out.WriteLine($"po 6 s: prevod {v.Gear}, rýchlosť {v.ForwardSpeed:F2} m/s");
        Assert.Equal(1, v.Gear);
        Assert.True(v.ForwardSpeed > 3, $"po 6 s je rýchlosť vpred {v.ForwardSpeed:F2} m/s");
    }

    [Fact]
    public void HardLanding_DoesNotBounceHigh()
    {
        var v = DropFromOneMetre();
        bool loaded = false;
        double maxCg = double.NegativeInfinity;

        void Sample(Vehicle veh)
        {
            if (!loaded && AllWheelsLoaded(veh))
                loaded = true;
            if (loaded)
                maxCg = Math.Max(maxCg, veh.Position.Y);
        }

        TestCar.Run(v, 3.0, (veh, _) =>
        {
            Sample(veh);
            return false;
        });
        Sample(v);

        Assert.True(loaded, "ani po 3 s nemajú všetky kolesá zaťaženie");
        double rebound = maxCg - StaticCgHeight;
        _out.WriteLine($"najväčší odraz ťažiska nad statickú výšku {StaticCgHeight} m: {rebound:F3} m");
        Assert.True(rebound <= 0.20, $"ťažisko sa po dopade zdvihlo o {rebound:F3} m nad statickú výšku");
    }

    [Theory]
    [InlineData("mass.kerb", 50.0)]
    [InlineData("clutch.maxTorque", -1.0)]
    [InlineData("clutch.launchRpmSpan", -400.0)]
    [InlineData("susp.reboundFront", 40000.0)]
    [InlineData("tyre.verticalStiffness", 20000000.0)]
    public void Config_UnstableOrImpossibleValues_ThrowWithKey(string key, double value)
    {
        var ex = Assert.Throws<ArgumentException>(() =>
        {
            TestCar.Load((key, value));
        });
        Assert.Contains(key, ex.Message);
    }

    [Fact]
    public void SetForwardSpeed_ClearsRotation()
    {
        var v = TestCar.Create();
        v.AngularVelocity = new Vec3(0, 3, 0);
        v.SetForwardSpeed(20, 3);
        Assert.InRange(v.AngularVelocity.Length, 0, 1e-9);
    }

    [Fact]
    public void SetForwardSpeed_ZeroSpeed_ClearsRotation()
    {
        var v = TestCar.Create();
        v.AngularVelocity = new Vec3(0, 3, 0);
        v.SetForwardSpeed(0, 0);
        Assert.InRange(v.AngularVelocity.Length, 0, 1e-9);
    }

    [Fact]
    public void LiveCgHeightChange_DoesNotThrowCar()
    {
        var v = TestCar.Create();
        v.Configure(TestCar.Load(("body.cgHeight", 0.60)));

        double minNormalForce = double.PositiveInfinity, maxSpeed = 0;
        void Sample(Vehicle veh)
        {
            for (int i = 0; i < 4; i++)
                minNormalForce = Math.Min(minNormalForce, veh.GetWheel(i).NormalForce);
            maxSpeed = Math.Max(maxSpeed, veh.LinearVelocity.Length);
        }

        TestCar.Run(v, 2.0, (veh, _) =>
        {
            Sample(veh);
            return false;
        });
        Sample(v);

        _out.WriteLine($"po zmene ťažiska: najmenšia normálová sila {minNormalForce:F1} N, najväčšia rýchlosť {maxSpeed:F3} m/s");
        Assert.True(minNormalForce > 0, $"koleso stratilo kontakt, najmenšia normálová sila {minNormalForce:F1} N");
        Assert.True(maxSpeed < 0.2, $"auto sa po zmene ťažiska rozbehlo, rýchlosť {maxSpeed:F3} m/s");
    }

    [Fact]
    public void AntiRollBar_ReducesRoll()
    {
        double withBars = MaxCornerTilt();
        double withoutBars = MaxCornerTilt(("susp.antiRollFront", 0), ("susp.antiRollRear", 0));
        _out.WriteLine($"najväčší náklon v zákrute: so stabilizátormi {withBars:F2}°, bez nich {withoutBars:F2}°");
        Assert.True(withoutBars - withBars >= 0.8, $"stabilizátory znížili náklon iba o {withoutBars - withBars:F2}°");
    }

    private static double MaxCornerTilt(params (string Key, double Value)[] overrides)
    {
        var v = TestCar.Create(overrides: overrides);
        v.SetForwardSpeed(60 / 3.6, 3);
        v.Inputs.TargetGear = 3;
        v.Inputs.Throttle = 0.3;
        v.Inputs.Steer = 0.3;
        return MaxDuring(v, 2.0, veh => veh.TiltDegrees);
    }

    [Fact]
    public void BumpStop_LimitsTravel()
    {
        double soft = MaxDuring(DropFromOneMetre(("susp.stopStiffness", 1000)), 3.0, MaxTravel);
        double standard = MaxDuring(DropFromOneMetre(), 3.0, MaxTravel);
        _out.WriteLine($"najväčší zdvih tlmiča po páde: štandardný doraz {standard:F3} m, doraz 1000 N/m {soft:F3} m");
        Assert.True(soft - standard >= 0.03, $"doraz zníži zdvih iba o {soft - standard:F3} m");
    }

    [Fact]
    public void Clutch_LocksInSteadyDriving()
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(60 / 3.6, 3);
        v.Inputs.TargetGear = 3;
        v.Inputs.Throttle = 0.3;
        TestCar.Run(v, 2.0);

        double wheelSideRpm = (v.GetWheel(0).SpinRate + v.GetWheel(1).SpinRate) / 2 * Gear3TotalRatio * 30 / Math.PI;
        double diff = Math.Abs(v.EngineRpm - wheelSideRpm);
        _out.WriteLine($"spojka {v.ClutchEngagement:F4}, motor {v.EngineRpm:F1} ot./min, kolesá {wheelSideRpm:F1} ot./min");
        Assert.Equal(1.0, v.ClutchEngagement, 6);
        Assert.True(diff < 5, $"motor {v.EngineRpm:F1} ot./min a kolesá {wheelSideRpm:F1} ot./min sa líšia o {diff:F1}");
    }

    [Fact]
    public void UpperStepLimit_DrivesTheSame()
    {
        var (fine, fineShifted) = ZeroToSixty(0.001);
        var (coarse, coarseShifted) = ZeroToSixty(0.002);
        double relative = Math.Abs(coarse - fine) / fine;
        _out.WriteLine($"0–60 km/h: dt 0.001 → {fine:F3} s, dt 0.002 → {coarse:F3} s, rozdiel {relative * 100:F2} %");

        Assert.True(fineShifted && coarseShifted, "pri jednom z krokov sa nezaradila 2. rýchlosť");
        Assert.True(relative < 0.02, $"rozdiel časov je {relative * 100:F2} %");
    }

    // Rozbeh z 0 na 60 km/h na 1. stupni s radením na 2. pri 6000 ot./min; vracia čas a či sa zaradila 2.
    private static (double Seconds, bool Shifted) ZeroToSixty(double dt)
    {
        var v = TestCar.Create();
        v.Inputs.TargetGear = 1;
        int settleSteps = (int)Math.Round(1.0 / dt);
        for (int i = 0; i < settleSteps; i++)
            v.Step(dt);
        v.Inputs.Throttle = 1;

        bool shifted = false;
        int steps = 0;
        while (v.ForwardSpeed < 60 / 3.6)
        {
            if (v.Gear == 1 && !v.IsShifting && v.EngineRpm > 6000)
                v.Inputs.TargetGear = 2;
            if (v.Gear == 2)
                shifted = true;
            v.Step(dt);
            steps++;
            if (steps * dt > 60)
                Assert.Fail("auto sa do 60 s nedostalo na 60 km/h");
        }
        return (steps * dt, shifted);
    }

    // Auto spadne z 1 m na rovine; ťažisko je Position.Y.
    private static Vehicle DropFromOneMetre(params (string Key, double Value)[] overrides)
    {
        var v = new Vehicle(TestCar.Load(overrides), new PlaneGround());
        v.PlaceOnGround(0, 0, 0);
        var p = v.Position;
        v.Position = new Vec3(p.X, p.Y + 1, p.Z);
        return v;
    }

    // Najväčšia hodnota metriky počas behu, vrátane stavu na konci.
    private static double MaxDuring(Vehicle v, double seconds, Func<Vehicle, double> metric)
    {
        double max = double.NegativeInfinity;
        TestCar.Run(v, seconds, (veh, _) =>
        {
            max = Math.Max(max, metric(veh));
            return false;
        });
        return Math.Max(max, metric(v));
    }

    private static double MaxTravel(Vehicle v)
    {
        double max = double.NegativeInfinity;
        for (int i = 0; i < 4; i++)
            max = Math.Max(max, v.GetWheel(i).SuspensionTravel);
        return max;
    }

    private static bool AllWheelsLoaded(Vehicle v)
    {
        for (int i = 0; i < 4; i++)
        {
            if (!(v.GetWheel(i).NormalForce > 0))
                return false;
        }
        return true;
    }
}
