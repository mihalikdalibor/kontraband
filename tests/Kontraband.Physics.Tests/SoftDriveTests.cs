using Xunit.Abstractions;
using static Kontraband.Physics.Tests.TestSoil;
using static Kontraband.Physics.Tests.TestSoilDrive;

namespace Kontraband.Physics.Tests;

public sealed class SoftDriveTests
{
    private readonly ITestOutputHelper _out;

    public SoftDriveTests(ITestOutputHelper output)
    {
        _out = output;
    }

    [Fact]
    public void HardCells_MatchPlaneGround()
    {
        var soil = Make(Flat(0.5, surface: 0));
        var plane = Make(new PlaneGround());
        Run(soil, 5, (v, _) => Gas(v, 1));
        Run(plane, 5, (v, _) => Gas(v, 1));

        double diff = (soil.Position - plane.Position).Length;
        _out.WriteLine($"rozdiel polohy po 5 s na asfalte: {diff * 1000:F3} mm");
        Assert.True(diff < 0.001, $"pevné bunky sa líšia od PlaneGround o {diff * 1000:F2} mm");
    }

    [Fact]
    public void DrySoil_IsFirm()
    {
        var ground = Flat(0.0);
        var car = Make(ground);
        double thr = 0;
        Run(car, 8, (v, _) => Hold(v, 2, ref thr));

        double rut = 0;
        for (double z = -4; z >= -12; z -= 0.25)
            rut = Math.Max(rut, Math.Max(RutDepth(ground, -0.7, z), RutDepth(ground, 0.7, z)));

        var asphalt = Make(new PlaneGround());
        var rest = Make(Flat(0.0));
        Run(asphalt, 3);
        Run(rest, 3);
        double heightDiff = Math.Abs(rest.Position.Y - asphalt.Position.Y);

        _out.WriteLine($"suchá zem: koľaj {rut * 1000:F2} mm, výška ťažiska v kľude oproti asfaltu {heightDiff * 1000:F2} mm");
        Assert.True(rut < 0.003, $"na suchej zemi zostala koľaj {rut * 1000:F2} mm");
        Assert.True(heightDiff < 0.004, $"ťažisko na suchej zemi je o {heightDiff * 1000:F2} mm inde než na asfalte");
    }

    [Fact]
    public void SlopeHold_Dry()
    {
        var car = Make(Flat(0.2, slope: 0.2), handbrake: true);
        Run(car, 3);

        var start = car.Position;
        double maxMove = 0;
        Run(car, 5, (v, _) => maxMove = Math.Max(maxMove, (v.Position - start).Length));

        _out.WriteLine($"svah 20 %, ručná, vlhkosť 0.2: najväčší posun {maxMove * 1000:F3} mm");
        Assert.True(maxMove < 0.002, $"auto na svahu sa posunulo o {maxMove * 1000:F2} mm");
    }

    [Fact]
    public void Pressure_StiffnessNominalUnchanged()
    {
        var p = ParamSet.Parse(TestCar.SedanJson());
        double verticalStiffness = p["tyre.verticalStiffness"];
        AssertNear(2.2, p["tyre.pressureNominal"], 1e-12);

        var car = new Vehicle(TestCar.Load(), new PlaneGround());
        AssertNear(p["tyre.pressure"], car.TyrePressure, 1e-12);

        car.TyrePressure = p["tyre.pressureNominal"];
        AssertNear(verticalStiffness, car.TyreStiffness, 1e-9 * verticalStiffness);

        car.TyrePressure = 0.8;
        Assert.True(car.TyreStiffness < verticalStiffness, "pri 0.8 bar nie je tuhosť menšia než pri nominálnom tlaku");
        car.TyrePressure = 3.0;
        Assert.True(car.TyreStiffness > verticalStiffness, "pri 3.0 bar nie je tuhosť väčšia než pri nominálnom tlaku");

        car.TyrePressure = 0.1;
        AssertNear(0.5, car.TyrePressure, 1e-12);
        car.TyrePressure = 9;
        AssertNear(3.0, car.TyrePressure, 1e-12);
        car.TyrePressure = 1.5;
        car.TyrePressure = double.NaN;
        AssertNear(1.5, car.TyrePressure, 1e-12);
    }

    [Fact]
    public void Digging_HasLimit()
    {
        var ground = Flat(0.8);
        var car = Make(ground);
        Run(car, 20, (v, _) => Gas(v, 1));

        double deepest = 0, highest = 0;
        for (double x = -1.5; x <= 1.5; x += 0.03)
            for (double z = -25; z <= 5; z += 0.03)
            {
                double d = ground.DeltaAt(x, z);
                deepest = Math.Min(deepest, d);
                highest = Math.Max(highest, d);
            }

        _out.WriteLine($"po 20 s plného plynu na vlhkosti 0.8: jama {-deepest * 100:F1} cm, najvyšší nános {highest * 100:F1} cm");
        Assert.InRange(-deepest, 0.12, 0.50);
        Assert.InRange(highest, 0.02, 0.125);
    }

    [Fact]
    public void BoundaryHardSoft_NoJumpNoAsphaltRut()
    {
        var ground = Split(0.8);
        var car = Make(ground);
        double thr = 0, maxForce = 0, maxJump = 0, previous = double.NaN;
        bool finite = true;
        Run(car, 5, (v, t) =>
        {
            Hold(v, 3, ref thr);
            finite &= Finite(v);

            double force = 0;
            for (int i = 0; i < 4; i++)
                force += v.GetWheel(i).LongitudinalForce;
            if (t >= 2)
            {
                maxForce = Math.Max(maxForce, Math.Abs(force));
                if (!double.IsNaN(previous))
                    maxJump = Math.Max(maxJump, Math.Abs(force - previous));
            }

            previous = force;
        });

        double asphaltRut = 0;
        for (double x = -1.5; x <= -0.6; x += 0.05)
            for (double z = -20; z <= 5; z += 0.05)
                asphaltRut = Math.Max(asphaltRut, Math.Abs(ground.DeltaAt(x, z)));

        _out.WriteLine($"hranica: najväčší skok celkovej pozdĺžnej sily {maxJump:F0} N z {maxForce:F0} N, koľaj na asfalte {asphaltRut * 1000:F3} mm");
        Assert.True(finite, "na hranici asfalt/hlina vznikla NaN alebo nekonečno");
        Assert.True(asphaltRut < 1e-9, $"na asfalte vznikla koľaj {asphaltRut * 1000:F3} mm");
        Assert.True(maxForce > 0, "auto na hranici nenesie žiadnu pozdĺžnu silu");
        Assert.True(maxJump <= 0.3 * maxForce, $"sila na hranici skočí o {maxJump:F0} N, to je nad 30 % z {maxForce:F0} N");
    }

    [Fact]
    public void Teleport_DoesNotDrawLine()
    {
        var ground = Flat(0.8);
        var car = Make(ground);
        double thr = 0;
        Run(car, 2, (v, _) => Hold(v, 2, ref thr));

        Neutral(car);
        car.PlaceOnGround(20, 20, 0);
        Run(car, 0.5);

        // Celá oblasť medzi (0, 0) a (20, 20), nielen uhlopriečka: štvorec 2 až 17 m, mriežka 1/16 m.
        double area = 0;
        for (int i = 32; i <= 272; i++)
            for (int j = 32; j <= 272; j++)
                area = Math.Max(area, Math.Abs(ground.DeltaAt(i / 16.0, j / 16.0)));

        double imprint = 0;
        for (double x = 19; x <= 21; x += 0.02)
            for (double z = 18.5; z <= 21.5; z += 0.02)
                imprint = Math.Max(imprint, -ground.DeltaAt(x, z));

        _out.WriteLine($"najväčšia zmena medzi starým a novým miestom {area * 1000:F3} mm, odtlačok na novom mieste {imprint * 1000:F1} mm");
        Assert.True(area < 1e-9, $"po teleporte vznikla zmena v oblasti medzi miestami, hĺbka {area * 1000:F3} mm");
        Assert.True(imprint > 0.001, "na novom mieste po teleporte nevznikol odtlačok");
    }

    [Fact]
    public void WorldStep_IsFast()
    {
        var car = Make(Flat(0.7));
        double thr = 0;
        Run(car, 1, (v, _) => Hold(v, 5, ref thr));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Run(car, 5, (v, _) => Hold(v, 5, ref thr));
        watch.Stop();

        double msPerStep = watch.Elapsed.TotalMilliseconds / 500;
        _out.WriteLine($"krok sveta na mäkkej zemi: {msPerStep:F3} ms (priemer, Debug alebo Release podľa behu)");
        Assert.True(msPerStep < 3.0, $"krok sveta trvá {msPerStep:F2} ms");
    }

    [Fact]
    public void SideSlide_RollsInMudOnly()
    {
        double mud = SideSlideTilt(0.8);
        double dry = SideSlideTilt(0.0);

        _out.WriteLine($"bočný šmyk 12 m/s: náklon na vlhkosti 0.8 {mud:F1}°, na vlhkosti 0 {dry:F1}°");
        Assert.True(mud > 60, $"v blate sa auto prevrátilo len na {mud:F1}°");
        Assert.True(dry < 15, $"na suchej zemi sa auto nakleslo o {dry:F1}°");
    }

    private static double SideSlideTilt(double moisture)
    {
        var car = Make(Flat(moisture));
        car.LinearVelocity = new Vec3(12, 0, 0);
        double maxTilt = 0;
        Run(car, 4, (v, _) =>
        {
            Neutral(v);
            maxTilt = Math.Max(maxTilt, Math.Abs(v.TiltDegrees));
        });
        return maxTilt;
    }

    [Fact]
    public void Memory_OnlyTouchedChunks()
    {
        var ground = Flat(0.7);
        var car = Make(ground);
        double thr = 0;
        Run(car, 5, (v, _) => Hold(v, 2, ref thr));

        _out.WriteLine($"zaberané bloky po jazde 5 s: {ground.ChunkCount} z 900");
        Assert.InRange(ground.ChunkCount, 1, 60);
    }

    [Fact]
    public void DeformGround_RejectsBadStep()
    {
        var car = Make(Flat(0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => car.DeformGround(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => car.DeformGround(-0.01));
        Assert.Throws<ArgumentOutOfRangeException>(() => car.DeformGround(0.2));
        Assert.Null(Record.Exception(() => car.DeformGround(0.1)));
    }

    [Fact]
    public void DeformGround_OnPlaneGround_DoesNothing()
    {
        var car = Make(new PlaneGround());
        var before = car.Position;
        car.DeformGround(0.01);

        Assert.Equal(before, car.Position);
    }
}
