namespace Kontraband.Physics.Tests;

public sealed class TyreModelTests
{
    private const double Dt = TestCar.Dt;

    [Fact]
    public void ZeroSlip_ZeroForce()
    {
        var c = TestCar.Load();
        var s = new TyreState();
        for (int i = 0; i < 1000; i++)
        {
            var f = TyreModel.Step(ref s, c, 2600, 20, 0, 20, 1, Dt);
            Assert.InRange(f.Fx, -1e-9, 1e-9);
            Assert.InRange(f.Fy, -1e-9, 1e-9);
        }
    }

    [Fact]
    public void SmallSlip_MatchesStiffness()
    {
        var c = TestCar.Load();
        var s = new TyreState();
        TyreForce f = default;
        for (int i = 0; i < 1000; i++)
            f = TyreModel.Step(ref s, c, 2600, 20, 0, 20.1, 1, Dt);

        // tuhosť 20 · 2600 N na jednotku pomeru sklzu, sklz 0.005 → 260 N
        Assert.InRange(f.Fx, 260 * 0.9, 260 * 1.1);
    }

    [Fact]
    public void Force_NeverExceedsFriction()
    {
        var c = TestCar.Load();
        foreach (double fz in new[] { 500.0, 2600.0, 6000.0 })
        foreach (double vx in new[] { 0.0, 5.0, 30.0 })
        foreach (double vy in new[] { -5.0, 0.0, 5.0 })
        foreach (double wss in new[] { -10.0, 0.0, 40.0 })
        {
            var s = new TyreState();
            double bound = fz * 1.12 * 1.1;
            for (int i = 0; i < 500; i++)
            {
                var f = TyreModel.Step(ref s, c, fz, vx, vy, wss, 1, Dt);
                double mag = Math.Sqrt(f.Fx * f.Fx + f.Fy * f.Fy);
                Assert.True(mag <= bound, $"fz={fz} vx={vx} vy={vy} wss={wss} krok={i}: |F|={mag:F1} > {bound:F1}");
            }
        }
    }

    [Fact]
    public void Standstill_HoldsConstantForce()
    {
        var c = TestCar.Load();
        var s = new TyreState();
        TyreForce f = default;
        for (int i = 0; i < 100; i++)
            f = TyreModel.Step(ref s, c, 2600, 0.01, 0, 0, 1, Dt);

        // Prvý krok v kľude; až od neho sa meria sila, aby nebola ovplyvnená nízkorýchlostným tlmením.
        f = TyreModel.Step(ref s, c, 2600, 0, 0, 0, 1, Dt);
        var atStop = f;
        Assert.True(Math.Abs(atStop.Fx) > 100, $"sila v kľude je {atStop.Fx:F3} N");

        for (int i = 0; i < 60000; i++)
            f = TyreModel.Step(ref s, c, 2600, 0, 0, 0, 1, Dt);

        Assert.InRange(f.Fx - atStop.Fx, -1e-9, 1e-9);
        Assert.InRange(f.Fy - atStop.Fy, -1e-9, 1e-9);
    }

    [Fact]
    public void LockedDiagonalSlide_OpposesVelocity()
    {
        var c = TestCar.Load();
        var s = new TyreState();
        TyreForce f = default;
        for (int i = 0; i < 1000; i++)
            f = TyreModel.Step(ref s, c, 2600, 5, 5, 0, 1, Dt);

        Assert.True(f.Fx < 0, $"Fx={f.Fx}");
        Assert.True(f.Fy < 0, $"Fy={f.Fy}");
        Assert.InRange(f.Fx / f.Fy, 1 - 0.05, 1 + 0.05);
    }

    [Fact]
    public void Airborne_ZeroLoad_ResetsDeflectionAndForce()
    {
        var c = TestCar.Load();
        var s = new TyreState();
        for (int i = 0; i < 200; i++)
            TyreModel.Step(ref s, c, 2600, 20, 1, 20.5, 1, Dt);
        Assert.True(Math.Abs(s.DeflectionX) + Math.Abs(s.DeflectionY) > 0, "deformácia pred letom je nulová");

        var f = TyreModel.Step(ref s, c, 0, 20, 1, 20.5, 1, Dt);

        Assert.InRange(s.DeflectionX, -1e-12, 1e-12);
        Assert.InRange(s.DeflectionY, -1e-12, 1e-12);
        Assert.InRange(f.Fx, -1e-9, 1e-9);
        Assert.InRange(f.Fy, -1e-9, 1e-9);
    }
}
