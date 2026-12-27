using Xunit.Abstractions;
using static Kontraband.Physics.Tests.TestSoil;
using static Kontraband.Physics.Tests.TestSoilDrive;

namespace Kontraband.Physics.Tests;

public sealed class SoftAcceptanceTests
{
    // Pevnosť kotvy je vysoká, aby pri týchto testoch nepraskla skôr než navijak.
    private const double StrongAnchor = 1e5;

    private readonly ITestOutputHelper _out;

    public SoftAcceptanceTests(ITestOutputHelper output)
    {
        _out = output;
    }

    [Fact]
    public void Test6_LowerPressureSinksLess()
    {
        double s22 = FrontSinkageDriving(2.2);
        double s15 = FrontSinkageDriving(1.5);
        double s08 = FrontSinkageDriving(0.8);
        double st22 = FrontSinkageStanding(2.2);
        double st08 = FrontSinkageStanding(0.8);

        _out.WriteLine($"jazda 2 m/s, zaborenie predného kolesa: 2.2 bar {s22 * 100:F2} cm, 1.5 bar {s15 * 100:F2} cm, 0.8 bar {s08 * 100:F2} cm");
        _out.WriteLine($"státie na vlhkosti 0.7: 2.2 bar {st22 * 100:F2} cm, 0.8 bar {st08 * 100:F2} cm");
        Assert.True(s08 <= 0.85 * s22, "pri 0.8 bar nie je zaborenie aspoň o 15 % menšie než pri 2.2 bar");
        Assert.True(s22 >= s15 && s15 >= s08, "zaborenie nerastie s tlakom (2.2, 1.5, 0.8 bar)");
        Assert.True(st08 < st22, "pri státí nie je zaborenie pri 0.8 bar menšie než pri 2.2 bar");
    }

    private static double FrontSinkageDriving(double pressure)
    {
        var car = Make(Flat(0.6), pressure);
        double thr = 0, sum = 0;
        int count = 0;
        Run(car, 8, (v, t) =>
        {
            Hold(v, 2, ref thr);
            if (t >= 6)
            {
                sum += v.GetWheel(0).Sinkage;
                count++;
            }
        });
        return sum / count;
    }

    private static double FrontSinkageStanding(double pressure)
    {
        var car = Make(Flat(0.7), pressure);
        Run(car, 3);
        return car.GetWheel(0).Sinkage;
    }

    [Fact]
    public void Test7_RepeatedPassesDeepenRut()
    {
        var ground = Flat(0.6);
        var depths = new double[6];
        for (int pass = 0; pass < depths.Length; pass++)
        {
            var car = Make(ground, 2.2);
            double thr = 0;
            Run(car, 9, (v, _) => Hold(v, 2.5, ref thr));
            depths[pass] = RutDepth(ground, -0.7, -8);
        }

        _out.WriteLine("hĺbka koľaje v z = −8 po prejazdoch (cm): " + string.Join(", ", depths.Select(d => (d * 100).ToString("F2"))));
        for (int k = 1; k < depths.Length; k++)
            Assert.True(depths[k] > depths[k - 1], $"prejazd {k + 1} nie je hlbší než predošlý ({depths[k] * 100:F2} cm, {depths[k - 1] * 100:F2} cm)");
        Assert.True(depths[5] >= 1.3 * depths[0], $"šiesty prejazd {depths[5] * 100:F2} cm nie je aspoň 1.3 × prvý {depths[0] * 100:F2} cm");
        Assert.True(depths[5] - depths[4] < depths[1] - depths[0], "posledný prírastok nie je menší než prvý prírastok");
    }

    [Fact]
    public void Test8_RutDeeperThanClearanceGroundsCar()
    {
        var deep = Make(Rutted(0.25));
        double deepLoad = deep.BodyGroundLoad;
        var deepStart = deep.Position;
        Run(deep, 6, (v, _) => Gas(v, 0.5));
        double deepMoved = (deep.Position - deepStart).Length;

        var shallow = Make(Rutted(0.08));
        double shallowLoad = shallow.BodyGroundLoad;
        var shallowStart = shallow.Position;
        Run(shallow, 6, (v, _) => Gas(v, 0.5));
        double shallowMoved = (shallow.Position - shallowStart).Length;

        _out.WriteLine($"koľaj 25 cm: spodok nesie {deepLoad:F0} N, za 6 s posun {deepMoved:F2} m");
        _out.WriteLine($"koľaj 8 cm: spodok nesie {shallowLoad:F0} N, za 6 s posun {shallowMoved:F2} m");
        Assert.True(deepLoad > 3000, $"koľaj hlbšia než svetlá výška nosí spodkom iba {deepLoad:F0} N");
        Assert.True(deepMoved < 0.5, $"auto v hlbokej koľaji sa posunulo o {deepMoved:F2} m");
        Assert.InRange(shallowLoad, 0.0, 1e-6);
        Assert.True(shallowMoved > 5, $"auto v plytkej koľaji sa posunulo len o {shallowMoved:F2} m");
    }

    // Dve koľaje (x = ±0.70) od z = 4 do z = −4, každá po 0.05 m vyhĺbená Carve s polomerom 0.2.
    private static DeformableGround Rutted(double depth)
    {
        var ground = Flat(0.2);
        for (int k = 0; k <= 160; k++)
        {
            double z = 4 - k * 0.05;
            ground.Carve(-0.70, z, 0.2, -depth, 0);
            ground.Carve(0.70, z, 0.2, -depth, 0);
        }

        return ground;
    }

    [Fact]
    public void Test10_FullThrottleBuriesCar_WinchPullsOut()
    {
        double maxForce = ParamSet.Parse(TestCar.SedanJson())["winch.maxForce"];
        var ground = Flat(0.75);
        var car = Make(ground, 2.2);

        var start = car.Position;
        Run(car, 10, (v, _) => Gas(v, 1));
        double buried = (car.Position - start).Length;
        double sink = car.GetWheel(0).Sinkage;
        _out.WriteLine($"plný plyn 10 s na vlhkosti 0.75: posun {buried:F2} m, zaborenie predného kolesa {sink * 100:F1} cm");
        Assert.True(buried < 1.0, $"auto sa po zakopnutí posunulo o {buried:F2} m");
        Assert.True(sink > 0.15, $"predné koleso sa zaborilo len o {sink * 100:F1} cm");

        Neutral(car);
        var hook = car.Winch.HookPosition(true);
        // Kotva 4.5 m pred predným hákom, 0.5 m nad zemou.
        var anchor = new Vec3(hook.X, ground.Sample(hook.X, hook.Z - 4.5).Height + 0.5, hook.Z - 4.5);
        Assert.True(car.Winch.Attach(anchor, StrongAnchor), "navijak sa nedal pripojiť ku kotve 4.5 m pred autom");

        var pullStart = car.Position;
        double maxTension = 0;
        Run(car, 25, (v, _) => maxTension = Math.Max(maxTension, v.Winch.Tension));
        double pulled = (car.Position - pullStart).Length;
        _out.WriteLine($"navijak 25 s: posun {pulled:F2} m, najväčší ťah {maxTension:F0} N (limit {maxForce:F0} N)");
        Assert.True(pulled >= 2.0, $"navijak vytiahol auto len o {pulled:F2} m");
        Assert.True(maxTension <= maxForce + 1e-6, $"ťah lana {maxTension:F0} N prekročil navijak {maxForce:F0} N");
    }

    [Fact]
    public void Test10_LowerPressureFreesCar()
    {
        var car = Make(Flat(0.7), 2.2);

        var start = car.Position;
        Run(car, 4, (v, _) => Gas(v, 0.5));
        double stuck = (car.Position - start).Length;

        car.TyrePressure = 0.8;
        var from = car.Position;
        double thr = 0;
        Run(car, 12, (v, _) => Hold(v, 2, ref thr));
        double freed = (car.Position - from).Length;

        _out.WriteLine($"plyn 0.5 pri 2.2 bar 4 s: posun {stuck:F2} m; potom 0.8 bar a 2 m/s 12 s: posun {freed:F2} m");
        Assert.True(stuck < 0.5, $"pri 2.2 bar sa auto posunulo o {stuck:F2} m");
        Assert.True(freed > 8, $"pri 0.8 bar sa auto posunulo len o {freed:F2} m");
    }
}
