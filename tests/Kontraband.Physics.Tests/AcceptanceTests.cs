using Xunit.Abstractions;

namespace Kontraband.Physics.Tests;

public sealed class AcceptanceTests
{
    private const double Dt = TestCar.Dt;
    // Polomer z kontroly zablokovania podľa plánu (0.2866, nie nominálnych 0.2916).
    private const double WheelRadiusForLockCheck = 0.2866;
    private readonly ITestOutputHelper _out;

    public AcceptanceTests(ITestOutputHelper output)
    {
        _out = output;
    }

    [Fact]
    public void Test1_ZeroTo100()
    {
        var v = TestCar.Create();
        v.Inputs.TargetGear = 1;
        TestCar.Run(v, 1.0);
        v.Inputs.Throttle = 1;

        double t = TestCar.Run(v, 60.0, (veh, _) =>
        {
            if (!veh.IsShifting && veh.EngineRpm > 6000 && veh.Inputs.TargetGear < 5)
                veh.Inputs.TargetGear += 1;
            return veh.ForwardSpeed >= 100 / 3.6;
        });

        _out.WriteLine($"0-100 km/h: {t:F2} s");
        Assert.InRange(t, 10.08, 12.32);
    }

    [Fact]
    public void Test2_TopSpeed()
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(170 / 3.6, 5);
        v.Inputs.TargetGear = 5;
        v.Inputs.Throttle = 1;

        TestCar.Run(v, 89.0);
        double kmhAt89 = v.ForwardSpeed * 3.6;
        TestCar.Run(v, 1.0);
        double kmhAt90 = v.ForwardSpeed * 3.6;

        _out.WriteLine($"maximálka: {kmhAt90:F2} km/h, zmena za poslednú sekundu: {kmhAt90 - kmhAt89:F3} km/h");
        Assert.InRange(kmhAt90, 176.7, 195.3);
        Assert.InRange(Math.Abs(kmhAt90 - kmhAt89), 0.0, 0.2);
    }

    [Fact]
    public void Test3_Braking()
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(100 / 3.6, 0);
        var start = v.Position;
        var brake = new ModulatedBrake();
        bool anyWheelLocked = false;

        TestCar.Run(v, 30.0, (veh, _) =>
        {
            brake.Apply(veh);
            if (veh.ForwardSpeed > 10 / 3.6)
            {
                for (int i = 0; i < 4; i++)
                {
                    double wheelSpeed = Math.Abs(veh.GetWheel(i).SpinRate) * WheelRadiusForLockCheck;
                    if (wheelSpeed < 0.05 * Math.Abs(veh.ForwardSpeed))
                        anyWheelLocked = true;
                }
            }
            return Math.Abs(veh.ForwardSpeed) < 0.1;
        });

        double distance = (v.Position - start).Length;
        _out.WriteLine($"brzdná dráha: {distance:F2} m, zablokované koleso: {anyWheelLocked}");
        Assert.InRange(distance, 40.0, 45.0);
        Assert.False(anyWheelLocked, "pri modulovanom brzdení sa koleso nad 10 km/h zablokovalo");
    }

    [Fact]
    public void Test3b_Abs()
    {
        var withAbs = StopFromHundred(abs: true);
        var withoutAbs = StopFromHundred(abs: false);

        _out.WriteLine($"ABS: dráha {withAbs.Distance:F2} m, zablokované {withAbs.AnyLocked}");
        _out.WriteLine($"bez ABS: dráha {withoutAbs.Distance:F2} m, predné zablokované {withoutAbs.FrontLocked}");
        Assert.False(withAbs.AnyLocked, "s ABS sa koleso zablokovalo");
        Assert.True(withoutAbs.FrontLocked, "bez ABS sa predné kolesá nezablokovali");
        Assert.True(withAbs.Distance < withoutAbs.Distance, "s ABS nie je dráha kratšia");
    }

    private static (double Distance, bool AnyLocked, bool FrontLocked) StopFromHundred(bool abs)
    {
        var v = TestCar.Create(overrides: ("abs.enabled", abs ? 1.0 : 0.0));
        v.SetForwardSpeed(100 / 3.6, 0);
        v.Inputs.Brake = 1;
        var start = v.Position;
        bool anyLocked = false, frontLocked = false;

        TestCar.Run(v, 30.0, (veh, _) =>
        {
            if (veh.ForwardSpeed > 10 / 3.6)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (Math.Abs(veh.GetWheel(i).SpinRate) * WheelRadiusForLockCheck < 0.05 * Math.Abs(veh.ForwardSpeed))
                    {
                        anyLocked = true;
                        if (i < 2)
                            frontLocked = true;
                    }
                }
            }
            return Math.Abs(veh.ForwardSpeed) < 0.1;
        });

        return ((v.Position - start).Length, anyLocked, frontLocked);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(Math.PI)]
    [InlineData(Math.PI / 2)]
    public void Test4_HandbrakeOnSlope(double heading)
    {
        var v = new Vehicle(TestCar.Load(), new PlaneGround(slope: 0.2));
        v.PlaceOnGround(0, 0, heading);
        v.Inputs.Handbrake = 1;
        TestCar.Run(v, 3.0);

        var start = v.Position;
        double maxDisplacement = 0;
        TestCar.Run(v, 60.0, (veh, _) =>
        {
            maxDisplacement = Math.Max(maxDisplacement, (veh.Position - start).Length);
            return false;
        });

        _out.WriteLine($"heading {heading:F3}: najväčší posun {maxDisplacement * 1000:F2} mm");
        Assert.InRange(maxDisplacement, 0.0, 0.01);
    }

    [Theory]
    [InlineData(60.0, -1.0)]
    [InlineData(60.0, 1.0)]
    [InlineData(80.0, -1.0)]
    [InlineData(80.0, 1.0)]
    [InlineData(110.0, -1.0)]
    [InlineData(110.0, 1.0)]
    public void Test5_SteerStep(double kmh, double direction)
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(kmh / 3.6, 3);
        v.Inputs.TargetGear = 3;
        v.Inputs.Throttle = 0;

        double maxTilt = 0;
        int bothSaturatedSteps = 0;
        TestCar.Run(v, 4.0, (veh, t) =>
        {
            veh.Inputs.Steer = direction * Math.Min(1.0, t / 0.2);
            maxTilt = Math.Max(maxTilt, veh.TiltDegrees);
            if (veh.GetWheel(0).Saturation >= 1 && veh.GetWheel(1).Saturation >= 1)
                bothSaturatedSteps++;
            return false;
        });

        double saturatedSeconds = bothSaturatedSteps * Dt;
        _out.WriteLine($"{kmh} km/h, smer {direction}: najväčší náklon {maxTilt:F2}°, obe predné v saturácii {saturatedSeconds:F3} s");
        Assert.True(maxTilt < 15, $"náklon {maxTilt:F1}° pri {kmh} km/h");
        Assert.True(saturatedSeconds >= 0.5, $"predné kolesá v saturácii len {saturatedSeconds:F3} s");
    }

    [Fact]
    public void Test5_Control_HighCgRollsOver()
    {
        var v = TestCar.Create(overrides: ("body.cgHeight", 1.0));
        v.SetForwardSpeed(80 / 3.6, 3);
        v.Inputs.TargetGear = 3;
        v.Inputs.Throttle = 0;

        double maxTilt = 0;
        TestCar.Run(v, 4.0, (veh, t) =>
        {
            veh.Inputs.Steer = Math.Min(1.0, t / 0.2);
            maxTilt = Math.Max(maxTilt, veh.TiltDegrees);
            return false;
        });

        _out.WriteLine($"kontrola s ťažiskom 1.0 m: najväčší náklon {maxTilt:F1}°");
        Assert.True(maxTilt > 45, $"vysoké ťažisko sa neprevrátilo, náklon {maxTilt:F1}°");
    }
}
