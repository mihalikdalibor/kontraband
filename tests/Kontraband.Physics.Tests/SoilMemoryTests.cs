using Xunit.Abstractions;
using static Kontraband.Physics.Tests.TestSoil;
using static Kontraband.Physics.Tests.TestSoilDrive;

namespace Kontraband.Physics.Tests;

// Pamäť zeme: rozbahnenie po prejazdoch, vedenie koľajou a zvislé steny jamy.
public sealed class SoilMemoryTests
{
    // Jemná bunka zeme: 1/16 m, body mriežky sú na násobkoch 1/16 m.
    private const double Cell = 1.0 / 16.0;

    private readonly ITestOutputHelper _out;

    public SoilMemoryTests(ITestOutputHelper output)
    {
        _out = output;
    }

    [Fact]
    public void Kneading_GrowsWithEachPass()
    {
        var ground = Flat(0.6);
        var kneading = new double[3];
        for (int pass = 0; pass < kneading.Length; pass++)
        {
            var car = Make(ground, 2.2);
            double thr = 0;
            Run(car, 9, (v, _) => Hold(v, 2.5, ref thr));
            kneading[pass] = ground.KneadingAt(-0.70, -8);
        }

        _out.WriteLine("rozbahnenie v x = −0.70, z = −8 po prejazdoch: " + string.Join(", ", kneading.Select(k => k.ToString("F3"))));
        Assert.True(kneading[1] > kneading[0], $"druhý prejazd nerozbahní viac ({kneading[1]:F3} ≤ {kneading[0]:F3})");
        Assert.True(kneading[2] > kneading[1], $"tretí prejazd nerozbahní viac ({kneading[2]:F3} ≤ {kneading[1]:F3})");
        Assert.True(kneading[2] >= 0.6, $"po treťom prejazde je rozbahnenie iba {kneading[2]:F3}");
    }

    [Fact]
    public void Rut_GuidesCarSideways()
    {
        double flat = SlideDistanceX(Flat(0.3));
        double rutted = SlideDistanceX(Rutted(0.3, 0.08));

        _out.WriteLine($"bočný posun X za 2 s: rovná zem {flat:F3} m, koľaje hĺbky 8 cm {rutted:F3} m");
        Assert.True(flat >= 0.4, $"na rovnej zemi sa auto posunulo v X len o {flat:F3} m");
        Assert.True(Math.Abs(rutted) <= 0.08, $"koľaje hĺbky 8 cm vedú auto o {rutted:F3} m do strany");
    }

    // Auto s ručnou brzdou pustené do bočného pohybu 3 m/s; vracia zmenu X za 2 s.
    private static double SlideDistanceX(DeformableGround ground)
    {
        var car = Make(ground, handbrake: true);
        car.LinearVelocity = new Vec3(3, 0, 0);
        var start = car.Position;
        Run(car, 2);
        return car.Position.X - start.X;
    }

    // Dve koľaje (x = ±0.70) od z = 4 do z = −4, každá po 0.05 m vyhĺbená Carve s polomerom 0.2.
    private static DeformableGround Rutted(double moisture, double depth)
    {
        var ground = Flat(moisture);
        for (int k = 0; k <= 160; k++)
        {
            double z = 4 - k * 0.05;
            ground.Carve(-0.70, z, 0.2, -depth, 0);
            ground.Carve(0.70, z, 0.2, -depth, 0);
        }

        return ground;
    }

    [Fact]
    public void SteepWalls_Collapse()
    {
        var ground = Flat(0.8);
        var car = Make(ground);
        Run(car, 20, (v, _) => Gas(v, 1));

        // Body celej mriežky: x = i/16 pre i od −24 do 24 (−1.5 až 1.5 m), z = j/16 pre j od −400 do 80 (−25 až 5 m).
        double steepest = 0;
        for (int i = -24; i <= 24; i++)
            for (int j = -400; j <= 80; j++)
            {
                double z = j * Cell;
                double slope = Math.Abs(ground.DeltaAt(i * Cell, z) - ground.DeltaAt((i + 1) * Cell, z)) / Cell;
                steepest = Math.Max(steepest, slope);
            }

        _out.WriteLine($"najstrmší spád steny jamy po 20 s plného plynu: {steepest:F3} (hranica 2.0)");
        Assert.True(steepest <= 2.0, $"stena jamy má sklon {steepest:F2}, steny sa nezrútili");
    }
}
