using Xunit.Abstractions;
using static Kontraband.Physics.Tests.TestSoil;
using static Kontraband.Physics.Tests.TestSoilDrive;

namespace Kontraband.Physics.Tests;

// Navijak na asfalte (iterácia 3: Winch, Vehicle.Winch).
public sealed class WinchTests
{
    private const double StrongAnchor = 1e5;

    private readonly ITestOutputHelper _out;

    public WinchTests(ITestOutputHelper output)
    {
        _out = output;
    }

    // Kotva vo vodorovnej rovine s predným hákom, distance metrov pred ním.
    private static Vec3 FrontAnchor(Vehicle car, double distance)
    {
        var hook = car.Winch.HookPosition(true);
        return new Vec3(hook.X, hook.Y, hook.Z - distance);
    }

    [Fact]
    public void Attach_OutOfRangeRefused()
    {
        var car = Make(new PlaneGround());

        Assert.False(car.Winch.Attach(FrontAnchor(car, 6), StrongAnchor));
        Assert.False(car.Winch.Attached);
    }

    [Fact]
    public void Attach_PicksNearerHook()
    {
        var car = Make(new PlaneGround());
        var rear = car.Winch.HookPosition(false);

        Assert.True(car.Winch.Attach(new Vec3(rear.X, rear.Y, rear.Z + 2), StrongAnchor));
        Assert.False(car.Winch.AtFront);
        AssertNear(2.0, car.Winch.RopeLength, 1e-6);
    }

    [Fact]
    public void Winch_PullsFreeCar()
    {
        var car = Make(new PlaneGround());
        Neutral(car);
        car.Inputs.Handbrake = 0;
        Assert.True(car.Winch.Attach(FrontAnchor(car, 4), StrongAnchor));

        var start = car.Position;
        Run(car, 10);
        double moved = (car.Position - start).Length;

        Assert.InRange(moved, 0.8, 1.4);
    }

    [Fact]
    public void Winch_StopsAtMinimumLength()
    {
        var car = Make(new PlaneGround());
        Neutral(car);
        Assert.True(car.Winch.Attach(FrontAnchor(car, 2), StrongAnchor));

        Run(car, 30);

        Assert.False(car.Winch.Winding, "navijak sa nezastavil pri minimálnej dĺžke");
        AssertNear(0.8, car.Winch.RopeLength, 0.01);
    }

    [Fact]
    public void Rope_OnlyPulls()
    {
        // Auto ide 1 m/s k kotve vpredu; lano je povolené, navijanie vypnuté.
        var car = Make(new PlaneGround());
        Assert.True(car.Winch.Attach(FrontAnchor(car, 4.5), StrongAnchor));
        car.Winch.Winding = false;
        car.SetForwardSpeed(1, 0);
        double startSpeed = car.ForwardSpeed;

        double maxTension = 0;
        Run(car, 1, (v, _) => maxTension = Math.Max(maxTension, v.Winch.Tension));

        double speedLoss = startSpeed - car.ForwardSpeed;
        _out.WriteLine($"povolené lano: najväčší ťah {maxTension:F2} N, pokles rýchlosti {speedLoss:F3} m/s");
        Assert.True(maxTension == 0, $"povolené lano ťahá silou {maxTension:F2} N");
        Assert.True(speedLoss <= 0.2, $"auto spomalilo o {speedLoss:F3} m/s, lano malo byť povolené");
    }

    [Fact]
    public void WeakAnchor_Breaks()
    {
        var car = Make(new PlaneGround(), handbrake: true);
        Neutral(car);
        Assert.True(car.Winch.Attach(FrontAnchor(car, 4), 200));

        Run(car, 2);

        Assert.True(car.Winch.Broken, "slabá kotva nepraskla pri zatiahnutej ručnej brzde");
        Assert.False(car.Winch.Attached);
    }

    [Fact]
    public void Attach_AfterBreak_ClearsBroken()
    {
        var car = Make(new PlaneGround(), handbrake: true);
        Neutral(car);
        Assert.True(car.Winch.Attach(FrontAnchor(car, 4), 200));
        Run(car, 2);
        Assert.True(car.Winch.Broken);

        Assert.True(car.Winch.Attach(FrontAnchor(car, 4), StrongAnchor));
        Assert.False(car.Winch.Broken);
    }

    [Fact]
    public void Release_And_PlaceOnGround_Detach()
    {
        var car = Make(new PlaneGround());
        Assert.True(car.Winch.Attach(FrontAnchor(car, 4), StrongAnchor));

        car.Winch.Release();
        Assert.False(car.Winch.Attached);

        Assert.True(car.Winch.Attach(FrontAnchor(car, 4), StrongAnchor));
        car.PlaceOnGround(0, 0, 0);
        Assert.False(car.Winch.Attached);
    }

    [Fact]
    public void Attach_RejectsNonFinite()
    {
        var car = Make(new PlaneGround());
        var good = FrontAnchor(car, 4);

        Assert.ThrowsAny<ArgumentException>(() => car.Winch.Attach(new Vec3(double.NaN, good.Y, good.Z), StrongAnchor));
        Assert.ThrowsAny<ArgumentException>(() => car.Winch.Attach(good, 0));
        Assert.ThrowsAny<ArgumentException>(() => car.Winch.Attach(good, -5));
    }
}
