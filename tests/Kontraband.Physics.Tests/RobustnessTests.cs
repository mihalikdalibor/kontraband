namespace Kontraband.Physics.Tests;

public sealed class RobustnessTests
{
    private const double Dt = TestCar.Dt;

    [Fact]
    public void Deterministic()
    {
        Assert.Equal(SimulateSwitchingInputs(), SimulateSwitchingInputs());
    }

    private static Vec3 SimulateSwitchingInputs()
    {
        var v = TestCar.Create(new PlaneGround(slope: 0.1));
        v.Inputs.TargetGear = 1;
        TestCar.Run(v, 10.0, (veh, t) =>
        {
            int phase = (int)(t / 0.5);
            veh.Inputs.Throttle = phase % 2 == 0 ? 1.0 : 0.0;
            veh.Inputs.Brake = phase % 3 == 0 ? 0.5 : 0.0;
            veh.Inputs.Steer = (phase % 4) * 0.25 - 0.5;
            veh.Inputs.TargetGear = 1 + phase % 3;
            return false;
        });
        return v.Position;
    }

    [Fact]
    public void RandomInputs_NoNaN()
    {
        var v = TestCar.Create(new PlaneGround(slope: 0.2));
        var rng = new Random(1);

        RunFinite(v, 60.0, (inputs, t) =>
        {
            int step = (int)Math.Round(t / Dt);
            if (step % 200 != 0)
                return;
            inputs.Throttle = rng.NextDouble();
            inputs.Brake = rng.NextDouble();
            inputs.Handbrake = rng.NextDouble() < 0.2 ? 1 : 0;
            inputs.Steer = rng.NextDouble() * 2 - 1;
            inputs.TargetGear = rng.Next(-1, 6);
            inputs.Starter = rng.NextDouble() < 0.3;
        });
    }

    [Fact]
    public void Step_DoesNotAllocate()
    {
        var v = TestCar.Create();
        v.Inputs.TargetGear = 1;
        v.Inputs.Throttle = 0.5;
        v.Inputs.Steer = 0.3;

        for (int i = 0; i < 1000; i++)
            v.Step(Dt);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
            v.Step(Dt);
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void ConfigureWhileDriving_KeepsState()
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(80 / 3.6, 3);
        v.Inputs.TargetGear = 3;
        v.Inputs.Throttle = 0.5;
        TestCar.Run(v, 0.5);

        var position = v.Position;
        var velocity = v.LinearVelocity;
        double rpm = v.EngineRpm;
        var travel = new double[4];
        for (int i = 0; i < 4; i++)
            travel[i] = v.GetWheel(i).SuspensionTravel;

        v.Configure(TestCar.Load(("tyre.friction", 0.5), ("abs.enabled", 1)));

        Assert.Equal(position, v.Position);
        Assert.Equal(velocity, v.LinearVelocity);
        Assert.Equal(rpm, v.EngineRpm);
        for (int i = 0; i < 4; i++)
            Assert.Equal(travel[i], v.GetWheel(i).SuspensionTravel);

        RunFinite(v, 2.0);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.001)]
    [InlineData(0.0021)]
    public void Step_DtOutsideRange_Throws(double dt)
    {
        var v = TestCar.Create();
        Assert.Throws<ArgumentOutOfRangeException>(() => v.Step(dt));
    }

    [Fact]
    public void Step_DtAtUpperLimit_IsAccepted()
    {
        var v = TestCar.Create();
        v.Inputs.TargetGear = 1;
        v.Inputs.Throttle = 1;
        for (int i = 0; i < 500; i++)
        {
            v.Step(0.002);
            Assert.True(IsFinite(v), $"stav nie je konečný v kroku {i}");
        }
    }

    [Fact]
    public void Airborne_WheelsCarryNoLoad_AndDriveWheelsSpinUp()
    {
        var v = TestCar.Create();
        var p = v.Position;
        v.Position = new Vec3(p.X, p.Y + 10, p.Z);
        // Jeden krok, aby stav kolies zodpovedal zdvihnutému autu skôr než začne meranie.
        v.Step(TestCar.Dt);
        v.Inputs.TargetGear = 1;
        v.Inputs.Throttle = 1;

        // Pri páde z 10 m sa kolesá nedotknú zeme ani za 1 s.
        bool loaded = false;
        TestCar.Run(v, 1.0, (veh, _) =>
        {
            for (int i = 0; i < 4; i++)
            {
                if (Math.Abs(veh.GetWheel(i).NormalForce) > 0)
                    loaded = true;
            }
            return false;
        });

        Assert.False(loaded, "vo vzduchu je na kolese nenulová normálová sila");
        Assert.True(v.GetWheel(0).SpinRate > 0, "poháňané ľavé predné koleso sa netočí");
        Assert.True(v.GetWheel(1).SpinRate > 0, "poháňané pravé predné koleso sa netočí");
        Assert.True(IsFinite(v));
    }

    [Fact]
    public void FlippedUpsideDown_StepsStayFinite()
    {
        var v = TestCar.Create();
        var p = v.Position;
        v.Orientation = Quat.FromAxisAngle(new Vec3(1, 0, 0), Math.PI);
        v.Position = new Vec3(p.X, p.Y + 0.5, p.Z);
        v.Inputs.TargetGear = 1;
        v.Inputs.Throttle = 0.5;
        v.Inputs.Steer = 0.5;

        RunFinite(v, 3.0);
    }

    [Fact]
    public void Throttle_AboveOne_IsClampedToOne()
    {
        Assert.Equal(RunFromSpeed(i => i.Throttle = 1), RunFromSpeed(i => i.Throttle = 5));
    }

    [Fact]
    public void Throttle_NaN_IsTreatedAsZero()
    {
        Assert.Equal(RunFromSpeed(i => i.Throttle = 0), RunFromSpeed(i => i.Throttle = double.NaN));
    }

    [Fact]
    public void Brake_BelowZero_IsClampedToZero()
    {
        Assert.Equal(RunFromSpeed(i => i.Brake = 0), RunFromSpeed(i => i.Brake = -3));
    }

    [Fact]
    public void Steer_AboveOne_IsClampedToOne()
    {
        Assert.Equal(RunFromSpeed(i => i.Steer = 1), RunFromSpeed(i => i.Steer = 5));
    }

    [Fact]
    public void Steer_NaN_IsTreatedAsZero()
    {
        Assert.Equal(RunFromSpeed(i => i.Steer = 0), RunFromSpeed(i => i.Steer = double.NaN));
    }

    [Fact]
    public void TargetGear_AboveFive_IsClampedToFive()
    {
        Assert.Equal(RunFromSpeed(i => i.TargetGear = 5), RunFromSpeed(i => i.TargetGear = 9));
    }

    [Fact]
    public void TargetGear_BelowMinusOne_IsClampedToMinusOne()
    {
        // V stave na mieste je couvanie povolené, takže zaradenie −7 musí skončiť na −1.
        var v = TestCar.Create();
        v.Inputs.TargetGear = -7;
        TestCar.Run(v, 1.0);
        Assert.Equal(-1, v.Gear);
    }

    // Vozidlo ide 30 km/h na 3. stupni; vstup sa nastaví až po rozbehu a potom sa beží 2 s.
    private static Vec3 RunFromSpeed(Action<VehicleInputs> set)
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(30 / 3.6, 3);
        v.Inputs.TargetGear = 3;
        set(v.Inputs);
        TestCar.Run(v, 2.0);
        return v.Position;
    }

    private static void RunFinite(Vehicle v, double seconds, Action<VehicleInputs, double>? drive = null)
    {
        bool finite = true;
        double firstBadTime = -1;
        TestCar.Run(v, seconds, (veh, t) =>
        {
            drive?.Invoke(veh.Inputs, t);
            if (finite && !IsFinite(veh))
            {
                finite = false;
                firstBadTime = t;
            }
            return false;
        });

        if (finite && !IsFinite(v))
        {
            finite = false;
            firstBadTime = seconds;
        }
        Assert.True(finite, $"stav nie je konečný od t = {firstBadTime:F3} s");
    }

    private static bool IsFinite(Vehicle v)
    {
        if (!IsFinite(v.Position) || !IsFinite(v.LinearVelocity) || !IsFinite(v.AngularVelocity))
            return false;
        var q = v.Orientation;
        if (!double.IsFinite(q.W) || !double.IsFinite(q.X) || !double.IsFinite(q.Y) || !double.IsFinite(q.Z))
            return false;
        if (!double.IsFinite(v.ForwardSpeed) || !double.IsFinite(v.TiltDegrees) || !double.IsFinite(v.EngineRpm))
            return false;
        for (int i = 0; i < 4; i++)
        {
            var w = v.GetWheel(i);
            if (!double.IsFinite(w.NormalForce) || !double.IsFinite(w.LongitudinalForce) ||
                !double.IsFinite(w.LateralForce) || !double.IsFinite(w.SlipRatio) ||
                !double.IsFinite(w.Saturation) || !double.IsFinite(w.SuspensionTravel) ||
                !double.IsFinite(w.SpinRate))
                return false;
        }
        return true;
    }

    private static bool IsFinite(Vec3 v) =>
        double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
}
