using Xunit.Abstractions;
using static Kontraband.Physics.Tests.TestSoil;
using static Kontraband.Physics.Tests.TestSoilDrive;

namespace Kontraband.Physics.Tests;

// Testy z nezávislého prehľadu: prechod medzi povrchmi, stojace auto, hĺbka jamy, živé ladenie,
// susedné bloky, vzduch, navijak a tlak pri vysokej rýchlosti.
public sealed class SoilReviewTests
{
    // Jemná bunka zeme: 1/16 m.
    private const double Cell = 1.0 / 16.0;
    private const double StrongAnchor = 1e5;

    private readonly ITestOutputHelper _out;

    public SoilReviewTests(ITestOutputHelper output)
    {
        _out = output;
    }

    // Pás 121 × 121 buniek: hlina a asfalt rozdelené priečne na z = −8.
    // dirtFirst: hlina pre z > −8, asfalt pre z ≤ −8; inak naopak.
    private static DeformableGround Strip(double moisture, bool dirtFirst)
    {
        const int size = 121;
        const double origin = -60;
        var heights = new float[size * size];
        var surfaces = new byte[size * size];
        var moist = new float[size * size];
        for (int row = 0; row < size; row++)
        {
            double z = origin + row;
            bool dirt = dirtFirst ? z > -8 : z <= -8;
            for (int column = 0; column < size; column++)
            {
                int k = row * size + column;
                surfaces[k] = dirt ? (byte)2 : (byte)0;
                moist[k] = (float)moisture;
            }
        }

        return new DeformableGround(origin, origin, 1.0, size, size, heights, surfaces, moist, Config());
    }

    [Theory]
    [InlineData(3.0, true, 1)]
    [InlineData(3.0, false, 1)]
    [InlineData(5.0, true, 2)]
    [InlineData(5.0, false, 2)]
    [InlineData(8.0, true, 2)]
    [InlineData(8.0, false, 2)]
    public void CrossingToAsphalt_NoForceJump(double speed, bool dirtFirst, int gear)
    {
        var ground = Strip(0.6, dirtFirst);
        var car = Make(ground);
        car.SetForwardSpeed(speed, gear);
        double thr = 0;

        double maxSum = 0, maxJump = 0, maxNormalJump = 0;
        double prevSum = 0;
        double[] prevNormal = new double[4];
        bool prevInWindow = false;

        // Po každom kroku sveta 10 krokov po 1 ms; DeformGround raz za 10 krokov.
        for (int world = 0; world < 2000 && car.Position.Z > -14; world++)
        {
            Hold(car, speed, ref thr, gear);
            for (int k = 0; k < 10; k++)
            {
                car.Step(TestCar.Dt);

                double sum = 0;
                var normal = new double[4];
                for (int i = 0; i < 4; i++)
                {
                    var w = car.GetWheel(i);
                    sum += w.LongitudinalForce;
                    normal[i] = w.NormalForce;
                }

                maxSum = Math.Max(maxSum, Math.Abs(sum));
                bool inWindow = car.Position.Z >= -8 - 2.5 && car.Position.Z <= -8 + 2.5;
                if (inWindow && prevInWindow)
                {
                    maxJump = Math.Max(maxJump, Math.Abs(sum - prevSum));
                    for (int i = 0; i < 4; i++)
                        maxNormalJump = Math.Max(maxNormalJump, Math.Abs(normal[i] - prevNormal[i]));
                }

                prevSum = sum;
                prevNormal = normal;
                prevInWindow = inWindow;
            }

            car.DeformGround(0.01);
        }

        _out.WriteLine($"rýchlosť {speed} m/s, hlina najprv {dirtFirst}: najväčšia |suma Fx| {maxSum:F0} N, " +
                       $"najväčší skok sumy {maxJump:F1} N ({100 * maxJump / maxSum:F1} %), najväčší skok normálovej sily {maxNormalJump:F1} N");
        Assert.True(car.Position.Z <= -14, $"auto neprešlo z = −14, je na z = {car.Position.Z:F2}");
        Assert.True(maxSum > 0, "auto nenesie pozdĺžnu silu");
        Assert.True(maxJump <= 0.3 * maxSum, $"suma pozdĺžnej sily skočí o {maxJump:F0} N, to je nad 30 % z {maxSum:F0} N");
        Assert.True(maxNormalJump <= 2000, $"normálová sila jedného kolesa skočí o {maxNormalJump:F0} N");
    }

    [Fact]
    public void ParkedCar_LeavesGroundUntouched()
    {
        var ground = Flat(0.7);
        var car = Make(ground, handbrake: true, settleSeconds: 5);
        DrainDirty(ground);

        Run(car, 5);

        bool anyDirty = ground.TryTakeDirtyChunk(out _, out _);
        _out.WriteLine($"zaparkované auto za 5 s zmenilo bloky: {anyDirty}");
        Assert.False(anyDirty, "zaparkované auto stále mení zem");
    }

    [Theory]
    [InlineData(0.0, 0.16)]
    [InlineData(0.5, 0.34)]
    public void Digging_StopsAtSoftLayerDepth(double moisture, double limit)
    {
        var ground = Flat(moisture);
        var car = Make(ground);

        // Auto držané navijakom zozadu: kotva 4 m za zadným hákom, pevnosť 1e6 N, lano pevne.
        var hook = car.Winch.HookPosition(false);
        Assert.True(car.Winch.Attach(new Vec3(hook.X, hook.Y, hook.Z + 4), 1e6), "kotva zozadu sa nedala pripojiť");
        car.Winch.Winding = false;

        Run(car, 60, (v, _) => Gas(v, 1));

        double deepest = 0;
        for (int i = -32; i <= 32; i++)
            for (int j = -96; j <= 128; j++)
                deepest = Math.Min(deepest, ground.DeltaAt(i * Cell, j * Cell));

        _out.WriteLine($"vlhkosť {moisture}: najhlbšia jama {-deepest * 100:F2} cm (limit {limit * 100:F0} cm)");
        Assert.True(deepest >= -limit, $"jama {-deepest * 100:F1} cm je hlbšia než vrstva {limit * 100:F0} cm");
    }

    [Fact]
    public void LiveSoftness_ChangesSinkage()
    {
        var ground = Flat(0.5);
        var car = Make(ground);
        Run(car, 2);
        double before = car.GetWheel(0).Sinkage;

        ground.Configure(Config(("soil.softness", 3)));
        Run(car, 2);
        double after = car.GetWheel(0).Sinkage;

        _out.WriteLine($"zaborenie predného kolesa: pred zmenou {before * 1000:F2} mm, po zmene mäkkosti 3 {after * 1000:F2} mm");
        Assert.True(after >= 1.3 * before, $"zmena mäkkosti za jazdy nezmenila zaborenie ({after * 1000:F2} mm z {before * 1000:F2} mm)");
    }

    [Fact]
    public void LiveMoisture_ChangesSinkage()
    {
        var ground = Flat(0.5);
        var car = Make(ground);
        Run(car, 2);
        double before = car.GetWheel(0).Sinkage;

        ground.Configure(Config(("soil.moistureOffset", 0.4)));
        Run(car, 2);
        double after = car.GetWheel(0).Sinkage;

        _out.WriteLine($"zaborenie predného kolesa: pred zmenou {before * 1000:F2} mm, po pridaní vlhkosti 0.4 {after * 1000:F2} mm");
        Assert.True(after >= 1.3 * before, $"zmena vlhkosti za jazdy nezmenila zaborenie ({after * 1000:F2} mm z {before * 1000:F2} mm)");
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(63, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(30, false)]
    [InlineData(63, false)]
    public void ChunkBorder_MarksNeighbour(int local, bool alongX)
    {
        // Blok (15, 15) začína v bode x = 0, z = 0; lokálny index L je na súradnici L/16 m.
        var ground = Flat(0.5);
        double x = alongX ? local * Cell : 30 * Cell;
        double z = alongX ? 30 * Cell : local * Cell;
        ground.Carve(x, z, 0.05, -0.1, 0);

        var dirty = DrainDirty(ground);
        int neighbour = local <= 1 ? -1 : local == 63 ? 1 : 0;
        _out.WriteLine($"lokálny index {local} ({(alongX ? "x" : "z")}): zmenené bloky {string.Join(" ", dirty)}");

        Assert.Contains((15, 15), dirty);
        if (neighbour != 0)
            Assert.Contains(alongX ? (15 + neighbour, 15) : (15, 15 + neighbour), dirty);
        Assert.Equal(neighbour == 0 ? 1 : 2, dirty.Count);
    }

    [Fact]
    public void AirborneWheel_HasNoSinkage()
    {
        var ground = Flat(0.5);
        var car = Make(ground);
        ground.Carve(0, 0, 2.0, -0.2, 0);
        car.Position += new Vec3(0, 2, 0);

        Run(car, 0.01);
        double maxSinkage = 0;
        Run(car, 0.2, (v, _) => maxSinkage = Math.Max(maxSinkage, MaxSinkage(v)));
        maxSinkage = Math.Max(maxSinkage, MaxSinkage(car));

        _out.WriteLine($"najväčšie zaborenie vo vzduchu {maxSinkage * 1000:F3} mm");
        Assert.True(maxSinkage <= 1e-9, $"vo vzduchu má koleso zaborenie {maxSinkage * 1000:F3} mm");
    }

    private static double MaxSinkage(Vehicle v)
    {
        double m = 0;
        for (int i = 0; i < 4; i++)
            m = Math.Max(m, v.GetWheel(i).Sinkage);
        return m;
    }

    [Fact]
    public void Attach_TooCloseRefused()
    {
        var car = Make(new PlaneGround());
        var hook = car.Winch.HookPosition(true);

        Assert.False(car.Winch.Attach(new Vec3(hook.X, hook.Y, hook.Z - 0.6), StrongAnchor), "kotva 0.6 m pred hákom sa prijala");
        Assert.False(car.Winch.Attached);
        Assert.False(car.Winch.Attach(hook, StrongAnchor), "kotva priamo na háku sa prijala");
        Assert.False(car.Winch.Attached);
    }

    [Fact]
    public void Winch_PullsAtHook()
    {
        var car = Make(new PlaneGround());
        Neutral(car);
        car.Inputs.Handbrake = 0;
        var hook = car.Winch.HookPosition(true);
        Assert.True(car.Winch.Attach(new Vec3(hook.X + 4, hook.Y, hook.Z), StrongAnchor), "kotva 4 m vpravo sa nedala pripojiť");

        double start = HeadingDegrees(car);
        Run(car, 3);
        double turned = HeadingDegrees(car) - start;

        _out.WriteLine($"navijak 4 m vpravo, 3 s: otočenie {turned:F2}°");
        Assert.True(turned >= 3.0, $"auto sa otočilo len o {turned:F2}° doprava");
    }

    // Smer auta v stupňoch: 0 pri pohľade k −Z, kladné doprava (+X).
    private static double HeadingDegrees(Vehicle car)
    {
        var f = car.Orientation.Rotate(new Vec3(0, 0, -1));
        return Math.Atan2(f.X, -f.Z) * 180 / Math.PI;
    }

    [Fact]
    public void Rope_SlipsAtMaximumPull()
    {
        var car = new Vehicle(TestCar.Load(("winch.maxForce", 1500.0)), new PlaneGround());
        car.PlaceOnGround(0, 0, 0);
        car.Inputs.Handbrake = 1;
        Run(car, 1);
        Neutral(car);

        double stiffness = ParamSet.Parse(TestCar.SedanJson())["winch.stiffness"];
        var hook = car.Winch.HookPosition(true);
        Assert.True(car.Winch.Attach(new Vec3(hook.X, hook.Y, hook.Z - 4), StrongAnchor), "kotva 4 m vpredu sa nedala pripojiť");

        double maxTension = 0, maxStretch = 0;
        Run(car, 10, (v, _) =>
        {
            maxTension = Math.Max(maxTension, v.Winch.Tension);
            maxStretch = Math.Max(maxStretch, v.Winch.Distance - v.Winch.RopeLength);
        });

        double stretchLimit = 1500 / stiffness + 0.001;
        _out.WriteLine($"ťah najviac {maxTension:F1} N (limit 1500), predĺženie lana najviac {maxStretch * 1000:F2} mm (limit {stretchLimit * 1000:F2} mm)");
        Assert.True(maxTension <= 1500 + 1e-6, $"ťah lana {maxTension:F1} N prekročil 1500 N");
        Assert.True(maxStretch <= stretchLimit, $"lano sa predĺžilo o {maxStretch * 1000:F2} mm, limit {stretchLimit * 1000:F2} mm");
    }

    [Fact]
    public void LowPressure_RollsShorter()
    {
        double hard = RollDistance(2.2);
        double soft = RollDistance(0.8);

        _out.WriteLine($"dráha 10 s pri 15 m/s: 2.2 bar {hard:F2} m, 0.8 bar {soft:F2} m");
        Assert.True(hard - soft >= 1.0, $"pri 0.8 bar je dráha kratšia len o {hard - soft:F2} m");
    }

    private static double RollDistance(double pressure)
    {
        var car = Make(new PlaneGround(), pressure);
        Neutral(car);
        car.SetForwardSpeed(15, 0);
        var start = car.Position;
        Run(car, 10);
        return (car.Position - start).Length;
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.05)]
    [InlineData(0.10)]
    [InlineData(0.15)]
    public void SlidingOntoAsphalt_NoLoadJump(double depth)
    {
        var ground = SlideGround(depth);
        double border = FindBorder(ground);
        var car = Make(ground);
        car.LinearVelocity = new Vec3(3, 0, -5);
        Neutral(car);

        double maxJump = 0, prevRight = 0;
        bool prevNear = false, open = true;
        int windowSamples = 0;
        // Po každom kroku sveta 10 krokov po 1 ms; DeformGround raz za 10 krokov.
        for (int world = 0; world < 150; world++)
        {
            for (int k = 0; k < 10; k++)
            {
                car.Step(TestCar.Dt);
                if (open && Math.Abs(HeadingDegrees(car)) >= 20)
                    open = false;

                // Hub pravého kolesa je približne na Position.X + 0.70.
                bool near = open && Math.Abs(car.Position.X + 0.70 - border) < 0.3;
                double right = Math.Max(car.GetWheel(1).NormalForce, car.GetWheel(3).NormalForce);
                if (near)
                {
                    windowSamples++;
                    if (prevNear)
                        maxJump = Math.Max(maxJump, Math.Abs(right - prevRight));
                }

                prevNear = near;
                prevRight = right;
            }

            car.DeformGround(0.01);
        }

        _out.WriteLine($"koleso kĺzajúce na hranicu, koľaj {depth * 100:F0} cm: okno {windowSamples} krokov, " +
                       $"najväčší skok normálovej sily {maxJump:F1} N, hranica x = {border:F3} m, koniec v x = {car.Position.X:F2} m");
        if (depth <= 0.05)
            Assert.True(windowSamples > 0, $"koleso sa do okna pri hranici nedostalo (koniec v x = {car.Position.X:F2} m)");
        if (windowSamples > 0)
            Assert.True(maxJump <= 1000, $"normálová sila pravého kolesa skočí o {maxJump:F0} N pri hranici");
    }

    // Hlina pre x < 1.5 m, asfalt pre x ≥ 1.5 m (hranica podľa vrcholov); koľaje pri x = ±0.70 od z = 4 po −20 pri hĺbke > 0.
    private static DeformableGround SlideGround(double depth)
    {
        const int size = 121;
        const double origin = -60;
        var heights = new float[size * size];
        var surfaces = new byte[size * size];
        var moist = new float[size * size];
        for (int row = 0; row < size; row++)
            for (int column = 0; column < size; column++)
            {
                int k = row * size + column;
                double x = origin + column;
                surfaces[k] = x < 1.5 ? (byte)2 : (byte)0;
                moist[k] = 0.5f;
            }

        var ground = new DeformableGround(origin, origin, 1.0, size, size, heights, surfaces, moist, Config());
        if (depth > 0)
            for (int k = 0; k <= 480; k++)
            {
                double z = 4 - k * 0.05;
                ground.Carve(-0.70, z, 0.2, -depth, 0);
                ground.Carve(0.70, z, 0.2, -depth, 0);
            }

        return ground;
    }

    // Hranica hlina/asfalt podľa IsSoft: stred medzi posledným mäkkým a prvým tvrdým bodom na osi x.
    private static double FindBorder(DeformableGround ground)
    {
        double lastSoft = -5;
        for (int i = -5 * 16; i <= 5 * 16; i++)
        {
            double x = i / 16.0;
            if (ground.IsSoft(x, 0))
                lastSoft = x;
            else
                return (lastSoft + x) / 2;
        }

        Assert.Fail("na osi x nie je hranica hlina/asfalt");
        return 0;
    }

    [Fact]
    public void Imprint_DoesNotDigBelowSoftLayer()
    {
        var removed = ImprintRemoved(pitDepth: SoftDepth() + 0.08);
        _out.WriteLine($"jama {SoftDepth() + 0.08:F3} m (vrstva {SoftDepth():F3} m): vyhrabaná zem {removed:E3} m³");
        Assert.True(removed < 1e-9, $"pod mäkkou vrstvou sa vyhrabalo {removed:E3} m³");
    }

    [Fact]
    public void Imprint_DigsInShallowPit()
    {
        var removed = ImprintRemoved(pitDepth: 0.10);
        _out.WriteLine($"jama 0.10 m: vyhrabaná zem {removed:E3} m³");
        Assert.True(removed > 0, "v plytkej jame sa nevyhrabalo nič");
    }

    private static double SoftDepth() => Config().StateFor(2, 0.5, TestCar.Load().TyreWidth).Depth;

    // Volá WheelSoil.Imprint priamo: náboj na 2 cm pod dnom jamy, 200 volaní, dt 0.01, prešmyk 8 m/s.
    private static double ImprintRemoved(double pitDepth)
    {
        var ground = Flat(0.5);
        ground.Carve(0, 0, 0.6, -pitDepth, 0);

        var config = TestCar.Load();
        var soil = Config().StateFor(2, 0.5, config.TyreWidth);
        // Podpora je dĺžka (náboj nad dnom pneumatiky, ako Vehicle.Soft), nie sila; pri stojacom kolese je to polomer.
        var shape = new WheelShape(config.TyreRadius, config.TyreWidth, config.TyreRadius, config.TyreVerticalStiffness);

        double removed = 0, pushed = 0;
        for (int call = 0; call < 200; call++)
        {
            double bottom = ground.Sample(0, 0).Height;
            var hub = new Vec3(0, bottom - 0.02 + config.TyreRadius, 0);
            WheelSoil.Imprint(ground, soil, shape, hub, new Vec3(0, 0, -1), 0, 0, 0, 8, 0.01, 0, ref removed, ref pushed);
        }

        return removed;
    }

    private static List<(int Cx, int Cz)> DrainDirty(DeformableGround ground)
    {
        var list = new List<(int Cx, int Cz)>();
        while (ground.TryTakeDirtyChunk(out int cx, out int cz))
            list.Add((cx, cz));
        return list;
    }
}
