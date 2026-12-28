using Xunit.Abstractions;

namespace Kontraband.Physics.Tests;

public sealed class ObstacleTests
{
    private const double Degree = Math.PI / 180;

    private readonly ITestOutputHelper _out;

    public ObstacleTests(ITestOutputHelper output)
    {
        _out = output;
    }

    private static void AssertNear(double expected, double actual, double tolerance) =>
        Assert.True(Math.Abs(actual - expected) <= tolerance, $"očakávané {expected}, namerané {actual}");

    private static double Sq(double v) => v * v;

    // Kocka so stranou 2·half, stred (x, y, z), bez natočenia.
    private static Obstacle Block(double x, double y, double z, double half) =>
        new(ObstacleShape.Box, new Vec3(x, y, z), new Vec3(half, half, half), Quat.Identity, 0.6);

    private static Obstacle Rotated(ObstacleShape shape, Vec3 centre, Vec3 half, Vec3 axis, double degrees) =>
        new(shape, centre, half, Quat.FromAxisAngle(axis, degrees * Degree), 0.6);

    // Polrozmery tvarov z kontrolných hodnôt a z pythonovej skúšky.
    private static Vec3 HalfFor(ObstacleShape shape) => shape switch
    {
        ObstacleShape.Log => new Vec3(0.8, 0.075, 0.075),
        ObstacleShape.Ellipsoid => new Vec3(0.3, 0.15, 0.3),
        ObstacleShape.Box => new Vec3(0.3, 0.1, 0.2),
        _ => new Vec3(0.12, 0.1, 0.12),
    };

    // Stred v (0, 0, 0), natočenie 33° okolo Y a náklon okolo osi (1, 0, 0.6), ako v pythonovej skúške.
    private static Obstacle Tilted(ObstacleShape shape, double tiltDegrees) => new(
        shape,
        Vec3.Zero,
        HalfFor(shape),
        Quat.FromAxisAngle(new Vec3(0, 1, 0), 33 * Degree) * Quat.FromAxisAngle(new Vec3(1, 0, 0.6), tiltDegrees * Degree),
        0.6);

    // Polovica výšky nad stredom, ktorú dosiahne tvar (opora v smere Y).
    private static double TopHalfHeight(Obstacle o)
    {
        Vec3 d = o.Orientation.Conjugate().Rotate(Vec3.Up);
        Vec3 h = o.HalfSize;
        return o.Shape switch
        {
            ObstacleShape.Ellipsoid => Math.Sqrt(Sq(d.X * h.X) + Sq(d.Y * h.Y) + Sq(d.Z * h.Z)),
            ObstacleShape.Box => Math.Abs(d.X) * h.X + Math.Abs(d.Y) * h.Y + Math.Abs(d.Z) * h.Z,
            ObstacleShape.Log => h.X * Math.Abs(d.X) + h.Y * Math.Sqrt(d.Y * d.Y + d.Z * d.Z),
            _ => h.Y * Math.Abs(d.Y) + h.X * Math.Sqrt(d.X * d.X + d.Z * d.Z),
        };
    }

    // Bod v miestnych súradniciach je vnútri tvaru (polrozmery ako v Obstacle).
    private static bool IsInside(Obstacle o, Vec3 l)
    {
        Vec3 h = o.HalfSize;
        return o.Shape switch
        {
            ObstacleShape.Ellipsoid => Sq(l.X / h.X) + Sq(l.Y / h.Y) + Sq(l.Z / h.Z) <= 1,
            ObstacleShape.Box => Math.Abs(l.X) <= h.X && Math.Abs(l.Y) <= h.Y && Math.Abs(l.Z) <= h.Z,
            ObstacleShape.Log => Math.Abs(l.X) <= h.X && l.Y * l.Y + l.Z * l.Z <= h.Y * h.Y,
            _ => Math.Abs(l.Y) <= h.Y && l.X * l.X + l.Z * l.Z <= h.X * h.X,
        };
    }

    // Nezávislá kontrola: zvislica prejde tvarom, ak nejaký bod s krokom 1 mm leží vnútri.
    private static bool VerticalLineHits(Obstacle o, double x, double z)
    {
        double reach = Math.Sqrt(o.HalfSize.Dot(o.HalfSize)) + 0.005;
        Quat inverse = o.Orientation.Conjugate();
        for (double t = -reach; t <= reach; t += 0.001)
        {
            Vec3 local = inverse.Rotate(new Vec3(x - o.Centre.X, t, z - o.Centre.Z));
            if (IsInside(o, local))
            {
                return true;
            }
        }

        return false;
    }

    private static Obstacle Inflated(Obstacle o, double grow) => o with { HalfSize = o.HalfSize + new Vec3(grow, grow, grow) };

    private static void AssertRejected(Obstacle bad, string fieldName)
    {
        Obstacle good = Block(0, 0, 0, 0.5);
        var ex = Assert.Throws<ArgumentException>(() => new ObstacleField(new[] { good, bad }));
        Assert.Contains("indexom 1", ex.Message);
        Assert.Contains(fieldName, ex.Message);
    }

    // Súčet výsledkov, aby JIT nevypustil volania; bez alokácií.
    private static double Sweep(ObstacleField field, Span<int> found, int count)
    {
        double sink = 0;
        for (int i = 0; i < count; i++)
        {
            double x = -0.4 + 0.8 * (i * 37 % 1000) / 1000.0;
            double z = -0.4 + 0.8 * (i * 91 % 1000) / 1000.0;
            int n = field.Collect(x, z, 0.02, found);
            for (int k = 0; k < n; k++)
            {
                if (field.TopAt(found[k], x, z, 0, out double top, out _))
                {
                    sink += top;
                }
            }

            sink += field.TopAt(x, z, 0);
        }

        return sink;
    }

    [Theory]
    [InlineData(ObstacleShape.Log, 1.0, 0.075, -2.0, 0.8, 0.075, 0.075, 0.0, 1.0, 0.0, 0.0, 1.0, -2.0, 0.150000000)]
    [InlineData(ObstacleShape.Log, 1.0, 0.075, -2.0, 0.8, 0.075, 0.075, 0.0, 1.0, 0.0, 0.0, 1.79, -2.0, 0.037500000)]
    [InlineData(ObstacleShape.Log, 1.0, 0.075, -2.0, 0.8, 0.075, 0.075, 0.0, 1.0, 0.0, 0.0, 1.4, -1.94, 0.060000000)]
    [InlineData(ObstacleShape.Log, 1.0, 0.075, -2.0, 0.8, 0.075, 0.075, 0.0, 1.0, 0.0, 0.0, 1.4, -1.92, 0.000000000)]
    [InlineData(ObstacleShape.Log, 1.0, 0.2, -2.0, 0.8, 0.1, 0.1, 0.0, 0.0, 1.0, 20.0, 1.0, -2.0, 0.306417777)]
    [InlineData(ObstacleShape.Log, 1.0, 0.2, -2.0, 0.8, 0.1, 0.1, 0.0, 0.0, 1.0, 20.0, 1.7, -2.0, 0.561196941)]
    [InlineData(ObstacleShape.Log, 1.0, 0.2, -2.0, 0.8, 0.1, 0.1, 0.0, 0.0, 1.0, 20.0, 0.3, -2.05, 0.037381335)]
    [InlineData(ObstacleShape.Ellipsoid, 0.0, 0.0, 0.0, 0.3, 0.15, 0.3, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 0.150000000)]
    [InlineData(ObstacleShape.Ellipsoid, 0.0, 0.0, 0.0, 0.3, 0.15, 0.3, 0.0, 1.0, 0.0, 0.0, 0.2, 0.1, 0.100000000)]
    [InlineData(ObstacleShape.Ellipsoid, 0.0, 0.0, 0.0, 0.3, 0.15, 0.3, 0.0, 1.0, 0.0, 0.0, 0.28, 0.0, 0.040388736)]
    [InlineData(ObstacleShape.Ellipsoid, 0.0, 0.0, 0.0, 0.3, 0.15, 0.3, 0.0, 1.0, 0.0, 0.0, 0.29, 0.1, 0.000000000)]
    [InlineData(ObstacleShape.Box, 0.0, 0.1, 0.0, 0.3, 0.1, 0.2, 1.0, 0.0, 0.0, 20.0, 0.0, 0.0, 0.206417777)]
    [InlineData(ObstacleShape.Box, 0.0, 0.1, 0.0, 0.3, 0.1, 0.2, 1.0, 0.0, 0.0, 20.0, 0.29, 0.0, 0.051604444)]
    [InlineData(ObstacleShape.Box, 0.0, 0.1, 0.0, 0.3, 0.1, 0.2, 1.0, 0.0, 0.0, 20.0, 0.1, 0.2, 0.112243581)]
    [InlineData(ObstacleShape.Box, 0.0, 0.1, 0.0, 0.3, 0.1, 0.2, 1.0, 0.0, 0.0, 20.0, 0.1, 0.21, 0.045820203)]
    [InlineData(ObstacleShape.Stump, 0.0, 0.1, 0.0, 0.12, 0.1, 0.12, 1.0, 0.0, 0.0, 10.0, 0.0, 0.0, 0.201542661)]
    [InlineData(ObstacleShape.Stump, 0.0, 0.1, 0.0, 0.12, 0.1, 0.12, 1.0, 0.0, 0.0, 10.0, 0.1, 0.0, 0.151156996)]
    [InlineData(ObstacleShape.Stump, 0.0, 0.1, 0.0, 0.12, 0.1, 0.12, 1.0, 0.0, 0.0, 10.0, 0.0, 0.12, 0.095305699)]
    [InlineData(ObstacleShape.Stump, 0.0, 0.1, 0.0, 0.12, 0.1, 0.12, 1.0, 0.0, 0.0, 10.0, 0.0, -0.12, 0.058382028)]
    public void ReferenceValues_MatchIndependentComputation(
        ObstacleShape shape, double cx, double cy, double cz,
        double hx, double hy, double hz,
        double ax, double ay, double az, double degrees,
        double x, double z, double expected)
    {
        var field = new ObstacleField(new[]
        {
            Rotated(shape, new Vec3(cx, cy, cz), new Vec3(hx, hy, hz), new Vec3(ax, ay, az), degrees),
        });

        AssertNear(expected, field.TopAt(x, z, 0), 1e-9);
    }

    [Fact]
    public void RotationConvention_IsRightHanded()
    {
        // Kváder dlhý 1 m v smere miestnej X, natočený o +30° okolo Y: miestna X ide do (cos 30°, 0, −sin 30°).
        var box = Rotated(ObstacleShape.Box, new Vec3(0, 0.1, 0), new Vec3(0.5, 0.1, 0.1), new Vec3(0, 1, 0), 30);
        var field = new ObstacleField(new[] { box });
        double c = Math.Cos(Math.PI / 6);
        double s = Math.Sin(Math.PI / 6);

        AssertNear(0.2, field.TopAt(0.45 * c, -0.45 * s, 0), 1e-9);
        AssertNear(0.0, field.TopAt(0.45 * c, 0.45 * s, 0), 1e-9);
    }

    [Fact]
    public void InsideTest_MatchesVerticalLineOfRandomPoints()
    {
        var random = new Random(3);
        foreach (ObstacleShape shape in Enum.GetValues<ObstacleShape>())
        {
            foreach (double tilt in new[] { 0.0, 3.0, 20.0 })
            {
                Obstacle obstacle = Tilted(shape, tilt);
                var field = new ObstacleField(new[] { obstacle });
                Vec3 h = HalfFor(shape);
                double span = 1.1 * Math.Max(h.X, h.Z) + 0.05;
                for (int i = 0; i < 2000; i++)
                {
                    double x = (random.NextDouble() * 2 - 1) * span;
                    double z = (random.NextDouble() * 2 - 1) * span;

                    // Hodnota e > 0 (a vrch nad zemou −10) znamená, že bod je vnútri obrysu.
                    bool inside = field.TopAt(0, x, z, -10, out _, out _);

                    // Krok 1 mm nevidí tesný dotyk (tetiva kratšia ako krok). Ak tvar zväčšený o 2 mm zvislicu
                    // netrafí, je bod mimo; ak ju trafí aj presný tvar, je vnútri. Ostatné body sú pri obrysu a preskočia sa.
                    bool grown = VerticalLineHits(Inflated(obstacle, 0.002), x, z);
                    if (!grown)
                    {
                        Assert.False(inside, $"{shape}, náklon {tilt}°, bod ({x}, {z}): vnútri, zvislica netrafí tvar");
                    }
                    else if (VerticalLineHits(obstacle, x, z))
                    {
                        Assert.True(inside, $"{shape}, náklon {tilt}°, bod ({x}, {z}): zvislica trafí tvar, e nie je kladné");
                    }
                }
            }
        }
    }

    [Fact]
    public void OneMillimetreShift_ChangesTopByLessThanEightPercentOfHeight()
    {
        var random = new Random(5);
        foreach (ObstacleShape shape in Enum.GetValues<ObstacleShape>())
        {
            foreach (double tilt in new[] { 0.0, 3.0, 20.0 })
            {
                Obstacle obstacle = Tilted(shape, tilt);
                double halfHeight = TopHalfHeight(obstacle);
                obstacle = obstacle with { Centre = new Vec3(0, halfHeight, 0) };
                var field = new ObstacleField(new[] { obstacle });
                double height = 2 * halfHeight;
                Vec3 h = HalfFor(shape);
                double span = 1.1 * Math.Max(h.X, h.Z) + 0.05;
                for (int i = 0; i < 2000; i++)
                {
                    double x = (random.NextDouble() * 2 - 1) * span;
                    double z = (random.NextDouble() * 2 - 1) * span;
                    double angle = random.NextDouble() * 2 * Math.PI;
                    double before = field.TopAt(x, z, 0);
                    double after = field.TopAt(x + 0.001 * Math.Cos(angle), z + 0.001 * Math.Sin(angle), 0);
                    Assert.True(Math.Abs(after - before) <= 0.08 * height, $"{shape}, náklon {tilt}°, bod ({x}, {z}): skok {after - before}");
                }
            }
        }
    }

    [Fact]
    public void Collect_FindsNeighbourCellsAndCellBoundary()
    {
        // Mriežka začína v x = 0 a bunky sú po 2 m: hranica je x = 2 a x = 4.
        var field = new ObstacleField(new[]
        {
            Block(0.5, 0, 0, 0.5),
            Block(2.0, 0, 0, 0.5),
            Block(4.5, 0, 0, 0.25),
        });
        Span<int> found = stackalloc int[8];

        // Bod presne na hranici buniek.
        int count = field.Collect(2.0, 0, 0, found);
        Assert.Equal(new[] { 1 }, found[..count].ToArray());

        // Prekážka 1 sa nájde cez bunku 1 aj 0 (bez duplicity); prekážka 0 je mimo dosahu.
        count = field.Collect(1.9, 0, 0.5, found);
        Assert.Equal(new[] { 1 }, found[..count].ToArray());

        // Prekážka 2 leží iba v bunke 2; bod je v bunke 1 a nájde ju až dosah.
        count = field.Collect(3.9, 0, 0.5, found);
        Assert.Equal(new[] { 2 }, found[..count].ToArray());
    }

    [Fact]
    public void Collect_HandlesNegativeCoordinates()
    {
        var field = new ObstacleField(new[] { Block(-3.2, 0, -5.1, 0.3) });
        Span<int> found = stackalloc int[8];

        int count = field.Collect(-3.0, -5.0, 0, found);
        Assert.Equal(new[] { 0 }, found[..count].ToArray());

        count = field.Collect(0, 0, 0, found);
        Assert.Equal(0, count);
    }

    [Fact]
    public void Collect_ReturnsAtMostEightSmallestIndices()
    {
        var obstacles = new Obstacle[10];
        for (int i = 0; i < obstacles.Length; i++)
        {
            obstacles[i] = Block(0, 0, 0, 0.5);
        }

        var field = new ObstacleField(obstacles);
        Span<int> found = stackalloc int[8];
        int count = field.Collect(0, 0, 0, found);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, found[..count].ToArray());

        Span<int> small = stackalloc int[3];
        count = field.Collect(0, 0, 0, small);
        Assert.Equal(new[] { 0, 1, 2 }, small[..count].ToArray());
    }

    [Fact]
    public void Collect_ReturnsObstacleSpanningManyCellsOnce()
    {
        var beam = new Obstacle(ObstacleShape.Box, new Vec3(5, 0, 0), new Vec3(10, 0.5, 0.5), Quat.Identity, 0.6);
        var field = new ObstacleField(new[] { beam });
        Span<int> found = stackalloc int[8];

        int count = field.Collect(5, 0, 0, found);
        Assert.Equal(new[] { 0 }, found[..count].ToArray());

        count = field.Collect(-4.5, 0, 0.5, found);
        Assert.Equal(new[] { 0 }, found[..count].ToArray());
    }

    [Fact]
    public void Collect_RejectsNegativeReach()
    {
        var field = new ObstacleField(new[] { Block(0, 0, 0, 0.5) });
        int[] found = new int[8];
        Assert.Throws<ArgumentOutOfRangeException>(() => field.Collect(0, 0, -1, found));
    }

    [Fact]
    public void OverlappingObstacles_HigherTopWins_AndGroundAboveWins()
    {
        var low = new Obstacle(ObstacleShape.Box, new Vec3(0, 0.1, 0), new Vec3(0.5, 0.1, 0.1), Quat.Identity, 0.6);
        var high = new Obstacle(ObstacleShape.Box, new Vec3(0, 0.3, 0), new Vec3(0.5, 0.1, 0.1), Quat.Identity, 0.6);
        var field = new ObstacleField(new[] { low, high });

        AssertNear(0.4, field.TopAt(0, 0, 0), 1e-9);

        // Zem nad vrchom prekážok: vrátí sa zem.
        AssertNear(0.5, field.TopAt(0, 0, 0.5), 1e-9);
    }

    [Fact]
    public void EmptyField_ReturnsGroundAndFindsNothing()
    {
        var field = new ObstacleField(Array.Empty<Obstacle>());
        Span<int> found = stackalloc int[8];

        AssertNear(0.25, field.TopAt(1, 2, 0.25), 0);
        Assert.Equal(0, field.Collect(1, 2, 0.5, found));
    }

    [Fact]
    public void Orientation_IsNormalized()
    {
        Quat q = Quat.FromAxisAngle(new Vec3(0, 0, 1), 20 * Degree);
        var unit = new ObstacleField(new[] { new Obstacle(ObstacleShape.Box, Vec3.Zero, new Vec3(0.3, 0.1, 0.2), q, 0.6) });
        var scaled = new ObstacleField(new[]
        {
            new Obstacle(ObstacleShape.Box, Vec3.Zero, new Vec3(0.3, 0.1, 0.2), new Quat(2 * q.W, 2 * q.X, 2 * q.Y, 2 * q.Z), 0.6),
        });

        foreach ((double x, double z) in new[] { (0.05, 0.02), (0.29, 0.0), (0.1, 0.2), (0.0, 0.0) })
        {
            AssertNear(unit.TopAt(x, z, 0), scaled.TopAt(x, z, 0), 1e-12);
        }
    }

    [Fact]
    public void InvalidHalfSize_IsRejectedWithIndexAndName()
    {
        AssertRejected(new Obstacle(ObstacleShape.Box, Vec3.Zero, new Vec3(double.NaN, 0.1, 0.1), Quat.Identity, 0.6), "polrozmery");
        AssertRejected(new Obstacle(ObstacleShape.Box, Vec3.Zero, new Vec3(0.3, 0, 0.1), Quat.Identity, 0.6), "polrozmery");
    }

    [Fact]
    public void InvalidCentre_IsRejected()
    {
        AssertRejected(new Obstacle(ObstacleShape.Box, new Vec3(double.PositiveInfinity, 0, 0), new Vec3(0.3, 0.1, 0.1), Quat.Identity, 0.6), "poloha");
    }

    [Fact]
    public void InvalidOrientation_IsRejected()
    {
        AssertRejected(new Obstacle(ObstacleShape.Box, Vec3.Zero, new Vec3(0.3, 0.1, 0.1), new Quat(0, 0, 0, 0), 0.6), "natočenie");
    }

    [Fact]
    public void NegativeFriction_IsRejected()
    {
        AssertRejected(new Obstacle(ObstacleShape.Box, Vec3.Zero, new Vec3(0.3, 0.1, 0.1), Quat.Identity, -0.1), "trenie");
    }

    [Fact]
    public void CylinderWithDifferentRadii_IsRejected()
    {
        AssertRejected(new Obstacle(ObstacleShape.Log, Vec3.Zero, new Vec3(0.8, 0.075, 0.1), Quat.Identity, 0.6), "polomer");
        AssertRejected(new Obstacle(ObstacleShape.Stump, Vec3.Zero, new Vec3(0.12, 0.1, 0.2), Quat.Identity, 0.6), "polomer");
    }

    [Fact]
    public void GridTooLarge_IsRejected()
    {
        var far = new[] { Block(-3000, 0, -3000, 0.5), Block(3000, 0, 3000, 0.5) };
        Assert.Throws<ArgumentException>(() => new ObstacleField(far));
    }

    [Fact]
    public void CollectAndTopAt_AllocateNothing()
    {
        var field = new ObstacleField(new[]
        {
            Tilted(ObstacleShape.Log, 3),
            Tilted(ObstacleShape.Ellipsoid, 20),
            Tilted(ObstacleShape.Box, 3),
            Tilted(ObstacleShape.Stump, 20),
        });
        Span<int> found = stackalloc int[8];

        // Rozbeh: JIT a prvé volania sa nerátajú.
        double sink = Sweep(field, found, 1000);

        long before = GC.GetAllocatedBytesForCurrentThread();
        sink += Sweep(field, found, 100_000);
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.True(double.IsFinite(sink));
        Assert.Equal(0L, after - before);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Iterácia 2b: koleso na prekážke (Vehicle.Obstacles).
    // ---------------------------------------------------------------------------------------------------------------

    private const double SpeedFiveKmh = 5 / 3.6;

    // Povrch 0 = asfalt (pevný), 2 = hlina (mäkká).
    private static DeformableGround Terrain(Func<int, int, byte> surfaceAt, float wetness = 0.5f)
    {
        const int size = 121;
        const double origin = -60;
        var heights = new float[size * size];
        var surfaces = new byte[size * size];
        var moisture = new float[size * size];
        for (int row = 0; row < size; row++)
        {
            for (int column = 0; column < size; column++)
            {
                int k = row * size + column;
                surfaces[k] = surfaceAt(column, row);
                moisture[k] = wetness;
            }
        }

        return new DeformableGround(origin, origin, 1.0, size, size, heights, surfaces, moisture, TestSoil.Config());
    }

    private static DeformableGround Uniform(byte surface) => Terrain((_, _) => surface);

    private static DeformableGround Mixed() => Terrain((_, row) => row >= 42 && row <= 52 ? (byte)0 : (byte)2);

    private static Vec3 Hub(Vehicle v, int i) => v.Position + v.Orientation.Rotate(v.GetWheelPose(i).LocalPosition);

    // Kmeň naprieč dráhou (os X), priemer diameter, stred v z, natočený okolo zvislice o yawDegrees.
    private static Obstacle LogAcross(double diameter, double z, double yawDegrees = 0) => new(
        ObstacleShape.Log,
        new Vec3(0, diameter / 2, z),
        new Vec3(2, diameter / 2, diameter / 2),
        Quat.FromAxisAngle(Vec3.Up, yawDegrees * Degree),
        0.45);

    private static double[] State(Vehicle v)
    {
        var parts = new List<double>
        {
            v.Position.X, v.Position.Y, v.Position.Z,
            v.Orientation.W, v.Orientation.X, v.Orientation.Y, v.Orientation.Z,
            v.LinearVelocity.X, v.LinearVelocity.Y, v.LinearVelocity.Z,
            v.AngularVelocity.X, v.AngularVelocity.Y, v.AngularVelocity.Z,
        };
        for (int i = 0; i < 4; i++)
        {
            var w = v.GetWheel(i);
            parts.Add(w.NormalForce);
            parts.Add(w.Sinkage);
        }

        return parts.ToArray();
    }

    // Stav auta a zeme pod dráhou; rovnaké poradie ako pri zachytení hodnôt z kódu pred prekážkami.
    private static double[] Snapshot(Vehicle v, DeformableGround g)
    {
        var parts = new List<double>(State(v));
        double sum = 0;
        for (double x = -2; x <= 2; x += 0.1)
        {
            for (double z = -40; z <= 2; z += 0.1)
                sum += g.DeltaAt(x, z) * (1 + 0.001 * Math.Abs(x) + 0.0001 * Math.Abs(z));
        }

        parts.Add(sum);
        parts.Add(g.ChunkCount);
        return parts.ToArray();
    }

    private static void AssertBitwise(double[] expected, double[] actual, string where)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int k = 0; k < expected.Length; k++)
        {
            Assert.True(
                BitConverter.DoubleToInt64Bits(expected[k]) == BitConverter.DoubleToInt64Bits(actual[k]),
                $"{where}: hodnota {k} sa líši: {expected[k]:R} a {actual[k]:R}");
        }
    }

    // Zachytené hodnoty z kódu pred prekážkami: tolerancia 1e-9 (relatívne pri veľkých číslach), lebo iný procesor
    // môže dať posledné bity inak. Porovnanie dvoch áut v jednom behu zostáva bit po bite (AssertBitwise).
    private static void AssertCaptured(double[] expected, double[] actual, string where)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int k = 0; k < expected.Length; k++)
        {
            double limit = 1e-9 * Math.Max(1, Math.Abs(expected[k]));
            Assert.True(
                Math.Abs(expected[k] - actual[k]) <= limit,
                $"{where}: hodnota {k} sa líši: {expected[k]:R} a {actual[k]:R} (povolené {limit:E1})");
        }
    }

    // Zachytené z kódu pred touto iteráciou (stav po poslednom kroku scenára).
    private static readonly double[] BaselineMixed =
    {
        -2.5392964794323185, 0.5113661058301583, -26.155536705650025,
        0.9897918790590051, -0.001489772000383738, 0.14217779862335736,
        0.009761675411857643, -1.5600940081148285, -0.006495249772620937,
        -5.641131728119652, 0.013645135518654164, -0.17975929895246642,
        0.07295172562076933, 3678.0015492894404, 0.02106689577587885,
        2942.2924847799504, 0.017194836369833835, 2360.7654479857915,
        0.019047339194424445, 1518.5473846108523, 0.021830780927172454,
        -10.903951803426637, 11,
    };

    private static readonly double[] BaselineHard =
    {
        0.6039523358303408, 0.5272857724600245, -21.42306880743305,
        0.9999795617231588, -0.0032872146518745063, 0.005419339768000639,
        -0.000837324471638447, -0.27192552558206773, -0.0002807253859767331,
        -2.832884619590683, 0.013809297718120207, 0.15557945168164045,
        0.03607562353530918, 3190.603013652283, 0,
        3197.6225717325333, 0, 2010.1794579603545,
        0, 2035.0902026801048, 0,
        0, 0,
    };

    private static void DriveMixed(Vehicle v, ref double throttle, double t)
    {
        TestSoilDrive.Hold(v, 6, ref throttle);
        v.Inputs.Steer = 0.25 * Math.Sin(2 * t);
    }

    [Fact]
    public void WithoutObstacles_MatchesValuesCapturedBeforeTheChange()
    {
        var mixed = Mixed();
        var car = TestSoilDrive.Make(mixed);
        double thr = 0;
        for (int s = 1; s <= 8; s++)
            TestSoilDrive.Run(car, 0.75, (c, t) => DriveMixed(c, ref thr, s * 0.75 + t));
        AssertCaptured(BaselineMixed, Snapshot(car, mixed), "hlina a asfalt");

        var hard = Uniform(0);
        var other = TestSoilDrive.Make(hard);
        for (int s = 1; s <= 5; s++)
        {
            TestSoilDrive.Run(other, 1.0, (c, t) =>
            {
                TestSoilDrive.Gas(c, s < 4 ? 1 : 0);
                c.Inputs.Brake = s == 4 ? 0.5 : 0;
                c.Inputs.Steer = 0.3 * Math.Sin(3 * (s + t));
            });
        }

        AssertCaptured(BaselineHard, Snapshot(other, hard), "asfalt");
    }

    [Fact]
    public void FarObstacles_LeaveTheCarBitIdenticalEveryTick()
    {
        var groundA = Mixed();
        var groundB = Mixed();
        var a = TestSoilDrive.Make(groundA);
        var b = TestSoilDrive.Make(groundB);
        b.Obstacles = new ObstacleField(new[]
        {
            Block(30, 0.2, -20, 0.4),
            Block(-25, 0.2, 10, 0.4),
            Rotated(ObstacleShape.Log, new Vec3(20, 0.075, -30), new Vec3(1.5, 0.075, 0.075), Vec3.Up, 30),
        });

        double thrA = 0, thrB = 0;
        for (int tick = 0; tick < 700; tick++)
        {
            DriveMixed(a, ref thrA, tick * 0.01);
            DriveMixed(b, ref thrB, tick * 0.01);
            for (int k = 0; k < 10; k++)
            {
                a.Step(TestCar.Dt);
                b.Step(TestCar.Dt);
            }

            a.DeformGround(0.01);
            b.DeformGround(0.01);
            AssertBitwise(State(a), State(b), $"krok sveta {tick}");
        }

        AssertBitwise(Snapshot(a, groundA), Snapshot(b, groundB), "po jazde");
        Assert.True(a.Position.Z < -30, "auto neprešlo celú skúšobnú dráhu");
    }

    [Fact]
    public void ObstaclesSetter_RequiresDeformableGround_AndAcceptsNull()
    {
        var flat = TestCar.Create();
        var field = new ObstacleField(new[] { Block(5, 0.1, 5, 0.1) });
        Assert.Throws<InvalidOperationException>(() => flat.Obstacles = field);
        flat.Obstacles = null;
        Assert.Null(flat.Obstacles);

        var soft = TestSoilDrive.Make(Uniform(2));
        soft.Obstacles = field;
        Assert.Same(field, soft.Obstacles);
        soft.Obstacles = null;
        Assert.Null(soft.Obstacles);
    }

    private sealed record LogRun(double EndZ, double RearEndZ, double[] StepFz, double[] AngleDeg, double[] Lift, double MaxSpeed);

    // Auto pri 5 km/h v prvom prevode cez kmeň: rýchlosť sa po každom kroku sveta nastaví na 5 km/h, aby sa meralo
    // správanie kolesa a nie rozbeh auta; plyn 0,15.
    private static LogRun DriveOverLog(byte surface, double diameter, double yawDegrees, double seconds, bool pinned)
    {
        var ground = Uniform(surface);
        var v = TestSoilDrive.Make(ground);
        v.Obstacles = new ObstacleField(new[] { LogAcross(diameter, -6, yawDegrees) });
        var hub0 = new double[4];
        for (int i = 0; i < 4; i++)
            hub0[i] = Hub(v, i).Y;
        v.SetForwardSpeed(SpeedFiveKmh, 1);

        var prevFz = new double[4];
        var prevAxis = new Vec3[4];
        var stepFz = new double[4];
        var angle = new double[4];
        var lift = new double[4];
        double maxSpeed = 0;
        int steps = (int)Math.Round(seconds / TestCar.Dt);
        for (int k = 0; k < steps; k++)
        {
            if (k % 10 == 0)
            {
                v.Inputs.TargetGear = 1;
                if (pinned)
                {
                    var forward = v.Orientation.Rotate(new Vec3(0, 0, -1));
                    forward = new Vec3(forward.X, 0, forward.Z).Normalized();
                    var velocity = v.LinearVelocity;
                    v.LinearVelocity = new Vec3(forward.X * SpeedFiveKmh, velocity.Y, forward.Z * SpeedFiveKmh);
                    v.Inputs.Throttle = 0.15;
                }
                else
                {
                    v.Inputs.Throttle = Math.Clamp(0.12 + 1.5 * (SpeedFiveKmh - v.ForwardSpeed), 0, 1);
                }
            }

            v.Step(TestCar.Dt);
            if (k % 10 == 9)
                v.DeformGround(0.01);
            maxSpeed = Math.Max(maxSpeed, v.ForwardSpeed);
            for (int i = 0; i < 4; i++)
            {
                double fz = v.GetWheel(i).NormalForce;
                var axis = v.TyreAxis(i);
                if (k > 10)
                {
                    stepFz[i] = Math.Max(stepFz[i], Math.Abs(fz - prevFz[i]));
                    if (fz > 1 && prevFz[i] > 1)
                        angle[i] = Math.Max(angle[i], Math.Acos(Math.Clamp(axis.Dot(prevAxis[i]), -1, 1)) / Degree);
                }

                prevFz[i] = fz;
                prevAxis[i] = axis;
                lift[i] = Math.Max(lift[i], Hub(v, i).Y - hub0[i]);
            }
        }

        Assert.True(TestSoilDrive.Finite(v), "po jazde cez kmeň sú v aute nekonečné čísla");
        return new LogRun(Hub(v, 0).Z, Hub(v, 2).Z, stepFz, angle, lift, maxSpeed);
    }

    private static string Row(double[] values, double scale = 1, string format = "F0") =>
        string.Join(" / ", values.Select(x => (x * scale).ToString(format, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)2)]
    public void Log15_At5KmhFirstGear_BothAxlesPassSmoothly(byte surface)
    {
        var run = DriveOverLog(surface, 0.15, 0, 9, pinned: true);
        _out.WriteLine($"povrch {surface}, kmeň 15 cm, 5 km/h: zmena sily {Row(run.StepFz)} N (limit 650), zmena smeru {Row(run.AngleDeg, 1, "F1")} ° (limit 5), zdvih náboja {Row(run.Lift, 100, "F1")} cm (aspoň 9)");
        Assert.True(run.EndZ < -7 && run.RearEndZ < -6.6, $"auto neprešlo kmeň: predná náprava z {run.EndZ:F2}, zadná {run.RearEndZ:F2}");
        for (int i = 0; i < 4; i++)
        {
            Assert.True(run.StepFz[i] <= 650, $"koleso {i}: zmena zvislej sily {run.StepFz[i]:F0} N za 1 ms");
            Assert.True(run.AngleDeg[i] <= 5, $"koleso {i}: smer pozdĺžnej sily sa otočil o {run.AngleDeg[i]:F1}°");
            Assert.True(run.Lift[i] >= 0.09, $"koleso {i}: zdvih náboja {run.Lift[i] * 100:F1} cm");
        }
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)2)]
    public void Log15_DrivenWithThrottle_BothAxlesPass(byte surface)
    {
        var run = DriveOverLog(surface, 0.15, 0, 14, pinned: false);
        _out.WriteLine($"povrch {surface}, kmeň 15 cm, plyn podľa rýchlosti: koniec predná náprava z {run.EndZ:F2}, zadná {run.RearEndZ:F2}, najväčšia rýchlosť {run.MaxSpeed:F2} m/s");
        Assert.True(run.EndZ < -7 && run.RearEndZ < -6.6, $"auto neprešlo kmeň: predná náprava z {run.EndZ:F2}, zadná {run.RearEndZ:F2}");
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)2)]
    public void Log15_CrossedAt30Degrees_PassesSmoothly(byte surface)
    {
        var run = DriveOverLog(surface, 0.15, 30, 9, pinned: true);
        _out.WriteLine($"povrch {surface}, kmeň 15 cm pod 30°: zmena sily {Row(run.StepFz)} N, zmena smeru {Row(run.AngleDeg, 1, "F1")} °, zdvih {Row(run.Lift, 100, "F1")} cm");
        Assert.True(run.EndZ < -7 && run.RearEndZ < -6.6, $"auto neprešlo šikmý kmeň: predná náprava z {run.EndZ:F2}, zadná {run.RearEndZ:F2}");
        for (int i = 0; i < 4; i++)
            Assert.True(run.StepFz[i] <= 650, $"koleso {i}: zmena zvislej sily {run.StepFz[i]:F0} N za 1 ms");
    }

    // Kmeň 35 cm je vyšší než náboj (29 cm): auto z miesta s plným plynom ho nepreleziem a neposunie sa o viac než 0,5 m.
    [Theory]
    [InlineData((byte)0, 0.25)]
    [InlineData((byte)0, 0.5)]
    [InlineData((byte)2, 0.25)]
    [InlineData((byte)2, 0.5)]
    public void Log35_FromStandstillFullThrottle_StopsTheCar(byte surface, double gap)
    {
        var v = TestSoilDrive.Make(Uniform(surface));
        double radius = 0.175;
        double logZ = Hub(v, 0).Z - gap - radius;
        v.Obstacles = new ObstacleField(new[] { LogAcross(0.35, logZ) });
        var start = v.Position;
        double maxLift = 0, hub0 = Hub(v, 0).Y, closest = double.MaxValue;
        for (int t = 0; t < 500; t++)
        {
            v.Inputs.TargetGear = 1;
            v.Inputs.Throttle = 1;
            for (int k = 0; k < 10; k++)
                v.Step(TestCar.Dt);
            v.DeformGround(0.01);
            maxLift = Math.Max(maxLift, Hub(v, 0).Y - hub0);
            closest = Math.Min(closest, Hub(v, 0).Z - logZ);
        }

        double displacement = (v.Position - start).Length;
        _out.WriteLine($"povrch {surface}, odstup {gap:F2} m, kmeň 35 cm, plný plyn 5 s: posun {displacement:F3} m (limit 0,5), najväčší zdvih náboja {maxLift * 100:F1} cm, náboj najbližšie k osi kmeňa {closest:F2} m");
        Assert.True(TestSoilDrive.Finite(v));
        Assert.True(displacement < 0.5, $"auto sa posunulo o {displacement:F3} m");
        Assert.True(closest > 0.1, $"predné koleso sa dostalo nad kmeň (náboj {closest:F2} m od jeho osi)");
    }

    // Kameň 0,30 / 0,15 / 0,30 m so stredom v úrovni zeme pod predným ľavým kolesom: auto sa naň spustí z výšky 20 cm.
    private static (Vehicle Car, double RestHubY, DeformableGround Ground) CarOnStone(byte surface, int wheel)
    {
        double restHubY = Hub(TestSoilDrive.Make(Uniform(surface), handbrake: true), wheel).Y;
        var ground = Uniform(surface);
        var v = new Vehicle(TestCar.Load(), ground);
        v.PlaceOnGround(0, 0, 0);
        var hub = Hub(v, wheel);
        v.Obstacles = new ObstacleField(new[]
        {
            new Obstacle(ObstacleShape.Ellipsoid, new Vec3(hub.X, 0, hub.Z), new Vec3(0.3, 0.15, 0.3), Quat.Identity, 0.6),
        });
        v.TyrePressure = 2.2;
        v.Inputs.Handbrake = 1;
        v.Position += new Vec3(0, 0.2, 0);
        return (v, restHubY, ground);
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)2)]
    public void Stone_UnderFrontWheel_LiftsHubAndCarStandsStill(byte surface)
    {
        var (v, restHubY, _) = CarOnStone(surface, 0);
        TestSoilDrive.Run(v, 3);
        double lift = Hub(v, 0).Y - restHubY;
        var from = v.Position;
        double maxSpeedY = 0;
        TestSoilDrive.Run(v, 10, (c, _) => maxSpeedY = Math.Max(maxSpeedY, Math.Abs(c.LinearVelocity.Y)));
        double creep = (v.Position - from).Length;
        _out.WriteLine($"povrch {surface}, kameň pod predným ľavým kolesom: zdvih náboja {lift * 100:F1} cm (13 až 15), posun za 10 s {creep * 1000:F2} mm (limit 5), zvislá rýchlosť najviac {maxSpeedY * 1000:F2} mm/s, zadné kolesá {v.GetWheel(2).NormalForce:F0} / {v.GetWheel(3).NormalForce:F0} N");
        Assert.True(lift >= 0.13 && lift <= 0.15, $"zdvih náboja {lift * 100:F1} cm");
        Assert.True(creep <= 0.005, $"auto sa posunulo o {creep * 1000:F2} mm");
        Assert.True(v.GetWheel(2).NormalForce > 0 && v.GetWheel(3).NormalForce > 0, "zadné kolesá nestoja na zemi");
        Assert.True(maxSpeedY < 0.01, $"auto za státia poskakuje, zvislá rýchlosť {maxSpeedY:F4} m/s");
    }

    [Fact]
    public void Stone_MirroredUnderTheOtherWheel_GivesMirroredMotion()
    {
        double SpeedTarget = SpeedFiveKmh;
        var left = Uniform(2);
        var right = Uniform(2);
        var a = TestSoilDrive.Make(left);
        var b = TestSoilDrive.Make(right);
        double x = Hub(a, 0).X;
        Assert.True(x < -0.5, "predné ľavé koleso nie je vľavo");
        a.Obstacles = new ObstacleField(new[] { new Obstacle(ObstacleShape.Ellipsoid, new Vec3(x, 0, -4), new Vec3(0.3, 0.15, 0.3), Quat.Identity, 0.6) });
        b.Obstacles = new ObstacleField(new[] { new Obstacle(ObstacleShape.Ellipsoid, new Vec3(-x, 0, -4), new Vec3(0.3, 0.15, 0.3), Quat.Identity, 0.6) });
        double thrA = 0, thrB = 0;
        double worst = 0, yaw = 0;
        for (int tick = 0; tick < 700; tick++)
        {
            TestSoilDrive.Hold(a, SpeedTarget, ref thrA);
            TestSoilDrive.Hold(b, SpeedTarget, ref thrB);
            for (int k = 0; k < 10; k++)
            {
                a.Step(TestCar.Dt);
                b.Step(TestCar.Dt);
            }

            a.DeformGround(0.01);
            b.DeformGround(0.01);
            var sa = State(a);
            var sb = State(b);
            // Zrkadlenie podľa roviny x = 0: x, orientácia (y, z) a uhlová rýchlosť (y, z) menia znamienko, prehodia sa kolesá.
            double[] expected =
            {
                -sb[0], sb[1], sb[2], sb[3], sb[4], -sb[5], -sb[6],
                -sb[7], sb[8], sb[9], sb[10], -sb[11], -sb[12],
                sb[15], sb[16], sb[13], sb[14], sb[19], sb[20], sb[17], sb[18],
            };
            for (int k = 0; k < expected.Length; k++)
            {
                double diff = Math.Abs(expected[k] - sa[k]);
                worst = Math.Max(worst, diff);
                Assert.True(diff <= 1e-6, $"krok sveta {tick}, hodnota {k}: {sa[k]:R} a zrkadlová {expected[k]:R}");
            }

            yaw = Math.Max(yaw, Math.Abs(sa[5]));
        }

        _out.WriteLine($"zrkadlenie ľavé / pravé koleso na kameni: najväčší rozdiel {worst:E2}, najväčšie natočenie (zložka y) {yaw:F4}");
        Assert.True(a.Position.Z < -6, "auto neprešlo kameň");
        Assert.True(yaw > 1e-4, "kameň auto nijako neovplyvnil, zrkadlový test by nič nemeral");
    }

    [Fact]
    public void LogBetweenTheAxles_DoesNotTouchAnyWheel()
    {
        var a = TestSoilDrive.Make(Uniform(0));
        var b = TestSoilDrive.Make(Uniform(0));
        double z = (Hub(a, 0).Z + Hub(a, 2).Z) / 2;
        b.Obstacles = new ObstacleField(new[] { LogAcross(0.15, z) });
        for (int t = 0; t < 200; t++)
        {
            TestSoilDrive.Run(a, 0.01);
            TestSoilDrive.Run(b, 0.01);
            AssertBitwise(State(a), State(b), $"krok sveta {t}");
        }
    }

    [Fact]
    public void Winch_PullsTheCarOverA15cmLog()
    {
        var ground = Uniform(0);
        var car = TestSoilDrive.Make(ground);
        double logZ = Hub(car, 0).Z - 0.3 - 0.075;
        car.Obstacles = new ObstacleField(new[] { LogAcross(0.15, logZ) });
        TestSoilDrive.Neutral(car);
        var hook = car.Winch.HookPosition(true);
        var anchor = new Vec3(hook.X, ground.Sample(hook.X, hook.Z - 4.8).Height + 0.5, hook.Z - 4.8);
        Assert.True(car.Winch.Attach(anchor, 1e5), "navijak sa nedal pripojiť");
        double maxTension = 0;
        double passedAt = double.NaN;
        TestSoilDrive.Run(car, 50, (c, t) =>
        {
            TestSoilDrive.Neutral(c);
            maxTension = Math.Max(maxTension, c.Winch.Tension);
            if (double.IsNaN(passedAt) && Hub(c, 2).Z < logZ - 0.3)
                passedAt = t;
        });
        _out.WriteLine($"navijak ťahá auto cez kmeň 15 cm: zadná náprava za kmeňom po {passedAt:F1} s, najväčší ťah {maxTension:F0} N, predná náprava z {Hub(car, 0).Z:F2}, zadná {Hub(car, 2).Z:F2}");
        Assert.False(double.IsNaN(passedAt), $"navijak nepreniesol auto cez kmeň, zadná náprava z {Hub(car, 2).Z:F2}, kmeň {logZ:F2}");
        Assert.True(TestSoilDrive.Finite(car));
    }

    // Pri vstupe do dosahu prekážky (0,35 m od náboja) sa na pevnej zemi mení výpočet z jedného bodu na stĺpiky:
    // sila ani smer sa nesmú zmeniť skokom a stav šmyku gumy ostane.
    [Fact]
    public void HardGround_SwitchToColumnModel_DoesNotJump()
    {
        var v = TestSoilDrive.Make(Uniform(0));
        var field = new ObstacleField(new[] { LogAcross(0.15, -6) });
        v.Obstacles = field;
        v.SetForwardSpeed(SpeedFiveKmh, 1);
        Span<int> found = stackalloc int[8];
        double prevFz = 0, prevFx = 0;
        Vec3 prevAxis = Vec3.Zero;
        double switchStep = -1, switchFx = -1, switchAngle = -1, windowStep = 0, windowAngle = 0;
        bool switched = false;
        for (int k = 0; k < 5000; k++)
        {
            if (k % 10 == 0)
            {
                var forward = v.Orientation.Rotate(new Vec3(0, 0, -1));
                forward = new Vec3(forward.X, 0, forward.Z).Normalized();
                var velocity = v.LinearVelocity;
                v.LinearVelocity = new Vec3(forward.X * SpeedFiveKmh, velocity.Y, forward.Z * SpeedFiveKmh);
                v.Inputs.TargetGear = 1;
                v.Inputs.Throttle = 0.15;
            }

            v.Step(TestCar.Dt);
            var hub = Hub(v, 0);
            double fz = v.GetWheel(0).NormalForce;
            double fx = v.GetWheel(0).LongitudinalForce;
            var axis = v.TyreAxis(0);
            double toLog = hub.Z - (-6);
            double angle = Math.Acos(Math.Clamp(axis.Dot(prevAxis), -1, 1)) / Degree;
            if (k > 10 && toLog > 0.40)
            {
                // Kým koleso kmeň ešte nechytá: stĺpiky siahajú 0,275 m od náboja a kmeň má 3 cm nábeh, takže prvý dotyk je od 0,38 m od osi kmeňa.
                windowStep = Math.Max(windowStep, Math.Abs(fz - prevFz));
                windowAngle = Math.Max(windowAngle, angle);
            }

            if (!switched && field.Collect(hub.X, hub.Z, 0.35, found) > 0)
            {
                switched = true;
                switchStep = Math.Abs(fz - prevFz);
                switchFx = Math.Abs(fx - prevFx);
                switchAngle = angle;
                _out.WriteLine($"prepnutie na stĺpiky: náboj {toLog:F3} m od osi kmeňa, zvislá sila {prevFz:F1} -> {fz:F1} N, pozdĺžna {prevFx:F1} -> {fx:F1} N, smer {angle:F3}°");
            }

            prevFz = fz;
            prevFx = fx;
            prevAxis = axis;
            if (hub.Z - (-6) < 0.3)
                break;
        }

        _out.WriteLine($"pred dotykom s kmeňom: najväčšia zmena zvislej sily {windowStep:F1} N, smeru {windowAngle:F2}°");
        Assert.True(switched, "koleso sa nikdy nedostalo do dosahu kmeňa");
        Assert.True(switchStep <= 650, $"pri prepnutí sa zvislá sila zmenila o {switchStep:F0} N");
        Assert.True(switchFx <= 10, $"pri prepnutí sa pozdĺžna sila zmenila o {switchFx:F1} N (stav šmyku gumy sa stratil)");
        Assert.True(switchAngle <= 5, $"pri prepnutí sa smer otočil o {switchAngle:F1}°");
        Assert.True(windowStep <= 650 && windowAngle <= 5, "pred dotykom sa sila alebo smer menia skokom");
    }

    // Nákladne zjednodušená kontrola energie: auto vo vlastnom výbehu (neutrál) cez kmeň 15 cm 3 m/s nezíska energiu.
    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)2)]
    public void CoastingOverLog_DoesNotGainEnergy(byte surface)
    {
        var config = TestCar.Load();
        var v = TestSoilDrive.Make(Uniform(surface));
        v.Obstacles = new ObstacleField(new[] { LogAcross(0.15, Hub(v, 0).Z - 2) });
        v.SetForwardSpeed(3, 0);
        double y0 = v.Position.Y;
        double mass = config.Mass;
        double energy0 = 0.5 * mass * v.LinearVelocity.Dot(v.LinearVelocity);
        double maxEnergy = energy0;
        double logZ = Hub(v, 0).Z - 2;
        double closest = double.MaxValue;
        for (int t = 0; t < 400; t++)
        {
            TestSoilDrive.Neutral(v);
            TestSoilDrive.Run(v, 0.01);
            closest = Math.Min(closest, Hub(v, 0).Z - logZ);
            double energy = 0.5 * mass * v.LinearVelocity.Dot(v.LinearVelocity) + mass * 9.81 * (v.Position.Y - y0);
            maxEnergy = Math.Max(maxEnergy, energy);
        }

        _out.WriteLine($"povrch {surface}, výbeh cez kmeň 15 cm z 3 m/s: začiatok {energy0:F0} J, najviac {maxEnergy:F0} J ({(maxEnergy / energy0 - 1) * 100:F2} %), rýchlosť na konci {v.ForwardSpeed:F2} m/s, náboj najbližšie k osi kmeňa {closest:F2} m");
        Assert.True(closest < 0.4, "auto sa ku kmeňu nedostalo, skúška nič nemeria");
        Assert.True(maxEnergy <= energy0 * 1.02, $"mechanická energia vzrástla z {energy0:F0} na {maxEnergy:F0} J");
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)2)]
    public void StepOnObstacle_AllocatesNothing(byte surface)
    {
        var v = TestSoilDrive.Make(Uniform(surface));
        double z = Hub(v, 0).Z - 0.45;
        v.Obstacles = new ObstacleField(new[] { LogAcross(0.15, z), Block(0.7, 0.1, z - 0.3, 0.1) });
        v.Inputs.TargetGear = 1;
        v.Inputs.Throttle = 0.2;
        for (int k = 0; k < 2000; k++)
            v.Step(TestCar.Dt);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 3000; k++)
            v.Step(TestCar.Dt);
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(v.GetWheel(0).NormalForce > 0);
        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void Wheel_OnObstacle_LeavesNoImprintUnderTheTop()
    {
        var ground = Uniform(2);
        var v = TestSoilDrive.Make(ground);
        v.Obstacles = new ObstacleField(new[] { LogAcross(0.15, -6) });
        v.SetForwardSpeed(SpeedFiveKmh, 1);
        TestSoilDrive.Run(v, 9, (c, _) =>
        {
            var forward = c.Orientation.Rotate(new Vec3(0, 0, -1));
            forward = new Vec3(forward.X, 0, forward.Z).Normalized();
            var velocity = c.LinearVelocity;
            c.LinearVelocity = new Vec3(forward.X * SpeedFiveKmh, velocity.Y, forward.Z * SpeedFiveKmh);
            c.Inputs.TargetGear = 1;
            c.Inputs.Throttle = 0.15;
        });
        double x = Hub(v, 0).X;
        double under = ground.DeltaAt(x, -6);
        double before = ground.DeltaAt(x, -3);
        double after = ground.DeltaAt(x, -9);
        _out.WriteLine($"zmena zeme v stope kolesa: pod kmeňom {under * 1000:F2} mm, pred ním {before * 1000:F2} mm, za ním {after * 1000:F2} mm");
        Assert.True(Math.Abs(under) < 1e-6, $"pod kmeňom sa zem zmenila o {under * 1000:F3} mm");
        Assert.True(before < -0.001, "pred kmeňom koleso nezanechalo stopu, skúška nič nemeria");
    }

    [Fact]
    public void LimitTilt_IsContinuousAndNeverBeyond60Degrees()
    {
        var upright = new Vec3(0, 1000, 0);
        Assert.Equal(upright, WheelSoil.LimitTilt(upright, 1));

        double previous = 0, worstStep = 0;
        for (double tan = 0; tan <= 40; tan += 0.001)
        {
            var force = new Vec3(tan * 1000 * 0.6, 1000, tan * 1000 * 0.8);
            var limited = WheelSoil.LimitTilt(force, 1);
            double limitedTan = Math.Sqrt(limited.X * limited.X + limited.Z * limited.Z) / limited.Y;
            Assert.True(limitedTan <= Math.Tan(60 * Degree) + 1e-9, $"sklon {limitedTan} nad 60°");
            Assert.Equal(1000, limited.Y);
            if (tan <= 1)
                Assert.Equal(force, limited);
            else
                worstStep = Math.Max(worstStep, Math.Abs(limitedTan - previous));
            previous = limitedTan;
            Assert.Equal(force, WheelSoil.LimitTilt(force, 0));
        }

        _out.WriteLine($"orezanie sklonu: najväčší skok tangensu medzi krokmi po 0,001: {worstStep:E2}");
        Assert.True(worstStep <= 0.0011, $"orezanie sklonu skáče o {worstStep}");
    }

    // Kolesové jadro priamo: koleso s náboja v hub a nosom v −Z na zemi `ground`, prekážky podľa `field`.
    private static SoilContact SolveWheel(DeformableGround ground, ObstacleField field, Vec3 hub, bool hasSoil = true)
    {
        var config = TestCar.Load();
        // Podpora kolesa (vzdialenosť náboja od spodku gumy) je pri zvislom kolese jeho polomer.
        var shape = new WheelShape(config.TyreRadius, config.TyreWidth, config.TyreRadius, config.TyreVerticalStiffness);
        var indices = new int[8];
        int count = field.Collect(hub.X, hub.Z, 0.35, indices);
        var near = new NearObstacles(field, indices, 0, count);
        var soil = hasSoil ? TestSoil.Config().StateFor(2, 0.5, config.TyreWidth) : default;
        return WheelSoil.Solve(ground, soil, shape, hub, new Vec3(0, 0, -1), new Vec3(1, 0, 0), Vec3.Zero, config.TyreFriction, near, hasSoil);
    }

    // Kmeň 25 cm sa gumy dotkne až na jej prednom oblúku (0,37 m od náboja k osi kmeňa), kde je povrch kolesa strmý: sila stĺpikov by
    // mala sklon od zvislice vyše 70°. Sklon sa preto orezáva na 60° a pri pohybe kolesa sa plynulo mení.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WheelTouchingLogOnItsFrontArc_ForceTiltStaysWithin60Degrees(bool hasSoil)
    {
        var config = TestCar.Load();
        var ground = Uniform(hasSoil ? (byte)2 : (byte)0);
        double worst = 0, previous = -1, worstStep = 0;
        for (double d = 0.46; d >= 0.25; d -= 0.001)
        {
            var field = new ObstacleField(new[] { LogAcross(0.25, -d) });
            var contact = SolveWheel(ground, field, new Vec3(0, config.TyreRadius, 0), hasSoil);
            if (!contact.Touching)
                continue;
            double tilt = Math.Acos(Math.Clamp(contact.Normal.Y, -1, 1)) / Degree;
            worst = Math.Max(worst, tilt);
            if (previous >= 0)
                worstStep = Math.Max(worstStep, Math.Abs(tilt - previous));
            previous = tilt;
        }

        _out.WriteLine($"guma na prednom oblúku (soil {hasSoil}): najväčší sklon sily {worst:F2}° (limit 60), najväčšia zmena medzi krokmi po 1 mm {worstStep:F2}°");
        Assert.True(worst > 55, "skúška nedosiahla veľký sklon, nič nemeria");
        Assert.True(worst <= 60.001, $"sklon sily {worst:F2}° je nad 60°");
        Assert.True(worstStep <= 3, $"sklon sily skáča o {worstStep:F2}° na 1 mm");
    }

    // Koleso na boku kameňa: sila má pozdĺž nápravy zložku smerom od stredu kameňa (zrkadlovo vľavo aj vpravo).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WheelOnStoneFlank_IsPushedSidewaysAwayFromTheCentre(bool hasSoil)
    {
        var config = TestCar.Load();
        var ground = Uniform(hasSoil ? (byte)2 : (byte)0);
        var stone = new ObstacleField(new[] { new Obstacle(ObstacleShape.Ellipsoid, Vec3.Zero, new Vec3(0.3, 0.15, 0.3), Quat.Identity, 0.6) });
        var right = SolveWheel(ground, stone, new Vec3(0.2, config.TyreRadius + 0.09, 0), hasSoil);
        var left = SolveWheel(ground, stone, new Vec3(-0.2, config.TyreRadius + 0.09, 0), hasSoil);
        _out.WriteLine($"koleso na boku kameňa (soil {hasSoil}): vodorovná zložka normály vpravo {right.Normal.X:F3}, vľavo {left.Normal.X:F3}");
        Assert.True(right.Normal.X > 0.05, $"vpravo od stredu kameňa nie je sila vychýlená doprava ({right.Normal.X:F3})");
        Assert.True(left.Normal.X < -0.05, $"vľavo od stredu kameňa nie je sila vychýlená doľava ({left.Normal.X:F3})");
        AssertNear(right.Normal.X, -left.Normal.X, 1e-9);
    }

    [Fact]
    public void Imprint_SkipsCellsUnderObstacleTops()
    {
        var config = TestCar.Load();
        var soil = TestSoil.Config().StateFor(2, 0.5, config.TyreWidth);
        var shape = new WheelShape(config.TyreRadius, config.TyreWidth, config.TyreRadius, config.TyreVerticalStiffness);
        var field = new ObstacleField(new[] { LogAcross(0.15, 0) });

        double Removed(ObstacleField? obstacles, out double under)
        {
            var ground = Uniform(2);
            double removed = 0, pushed = 0;
            for (int call = 0; call < 100; call++)
            {
                var hub = new Vec3(0, ground.Sample(0, 0).Height - 0.02 + config.TyreRadius, 0);
                WheelSoil.Imprint(ground, soil, shape, hub, new Vec3(0, 0, -1), 0, 0, 0, 8, 0.01, 0, ref removed, ref pushed, obstacles);
            }

            under = ground.DeltaAt(0, 0);
            return removed;
        }

        double without = Removed(null, out double underWithout);
        double with = Removed(field, out double underWith);
        _out.WriteLine($"odtlačok kolesa 2 cm pod zemou na kmeni: bez prekážky vyhrabané {without:E2} m³ (zmena pod kolesom {underWithout * 1000:F2} mm), s kmeňom {with:E2} m³ ({underWith * 1000:F3} mm)");
        Assert.True(without > 0 && underWithout < -0.001, "bez prekážky koleso nič nevyhrabalo, skúška nič nemeria");
        Assert.True(Math.Abs(underWith) < 1e-9, $"pod vrchom kmeňa sa zem zmenila o {underWith * 1000:F3} mm");
    }

    [Fact]
    public void HardGroundWithObstacle_IsNeverDeformed()
    {
        var ground = Uniform(0);
        var v = TestSoilDrive.Make(ground);
        v.Obstacles = new ObstacleField(new[] { LogAcross(0.15, -6) });
        v.SetForwardSpeed(SpeedFiveKmh, 1);
        TestSoilDrive.Run(v, 9, (c, _) =>
        {
            var forward = c.Orientation.Rotate(new Vec3(0, 0, -1));
            forward = new Vec3(forward.X, 0, forward.Z).Normalized();
            var velocity = c.LinearVelocity;
            c.LinearVelocity = new Vec3(forward.X * SpeedFiveKmh, velocity.Y, forward.Z * SpeedFiveKmh);
            c.Inputs.TargetGear = 1;
            c.Inputs.Throttle = 0.15;
        });
        double worst = 0;
        for (double z = -12; z <= 1; z += 0.05)
            worst = Math.Max(worst, Math.Abs(ground.DeltaAt(Hub(v, 0).X, z)));
        _out.WriteLine($"asfalt s kmeňom po prejazde: najväčšia zmena zeme v stope {worst * 1000:F3} mm, kusov zeme na prekreslenie {ground.ChunkCount}");
        Assert.True(Hub(v, 0).Z < -7, "auto neprešlo kmeň");
        Assert.Equal(0.0, worst);
        Assert.False(ground.TryTakeDirtyChunk(out _, out _), "pevný povrch sa pri prekážke prekreslil");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Revízia 2b: sila pevného stĺpika má smer normály povrchu, zem pod prekážkou sa nehýbe.
    // ---------------------------------------------------------------------------------------------------------------

    private static Obstacle StumpOf(double x, double z, double height, double radius) =>
        new(ObstacleShape.Stump, new Vec3(x, height / 2, z), new Vec3(radius, height / 2, radius), Quat.Identity, 0.45);

    private static Obstacle BoxOf(double x, double z, double height) =>
        new(ObstacleShape.Box, new Vec3(x, height / 2, z), new Vec3(0.25, height / 2, 0.25), Quat.Identity, 0.6);

    // Auto bez trenia sa šmýka bokom (−X) rýchlosťou speed do prekážky 0,5 m od predného ľavého kolesa; zisk energie ťažiska
    // (pohyb + výška) oproti začiatku v percentách, najväčší zdvih náboja v cm a rýchlosť na konci.
    private static (double GainPercent, double LiftCm, double EndVx, double StartEnergy) SlideSideways(byte surface, double friction, bool box, double height, double speed)
    {
        var config = TestCar.Load(("tyre.friction", friction));
        var car = new Vehicle(config, Uniform(surface));
        car.PlaceOnGround(0, 0, 0);
        for (int k = 0; k < 1000; k++)
            car.Step(TestCar.Dt);
        var hub = Hub(car, 0);
        car.Obstacles = new ObstacleField(new[] { box ? BoxOf(hub.X - 0.5, hub.Z, height) : StumpOf(hub.X - 0.5, hub.Z, height, 0.25) });
        car.SetForwardSpeed(0, 0);
        car.LinearVelocity = new Vec3(-speed, 0, 0);
        double y0 = car.Position.Y;
        double start = 0.5 * config.Mass * speed * speed;
        double best = 0, lift = 0;
        for (int k = 0; k < 3000; k++)
        {
            car.Inputs.TargetGear = 0;
            car.Step(TestCar.Dt);
            if (k % 10 == 9)
                car.DeformGround(0.01);
            double energy = 0.5 * config.Mass * car.LinearVelocity.Dot(car.LinearVelocity) + config.Mass * 9.81 * (car.Position.Y - y0);
            best = Math.Max(best, energy);
            lift = Math.Max(lift, Hub(car, 0).Y - hub.Y);
        }

        return ((best / start - 1) * 100, lift * 100, car.LinearVelocity.X, start);
    }

    public static IEnumerable<object[]> SidewaysCases()
    {
        foreach (byte surface in new byte[] { 0, 2 })
        {
            foreach (var (box, height) in new[] { (false, 0.10), (false, 0.15), (false, 0.25), (true, 0.15) })
            {
                foreach (double speed in new[] { 0.5, 1.0, 2.0 })
                    yield return new object[] { surface, box, height, speed };
            }
        }
    }

    // Strana pňa je strmá: sila musí mať smer jeho normály aj bokom, inak stĺpik pri šmyku do boku energiu vyrába a koleso vylezie.
    [Theory]
    [MemberData(nameof(SidewaysCases))]
    public void SlidingSidewaysIntoObstacle_WithoutFriction_DoesNotGainEnergy(byte surface, bool box, double height, double speed)
    {
        var (gain, lift, endVx, start) = SlideSideways(surface, 0, box, height, speed);
        _out.WriteLine($"povrch {surface}, {(box ? "kváder" : "peň")} {height * 100:F0} cm, bokom {speed} m/s bez trenia: zisk energie {gain:F2} % z {start:F0} J (limit 2), zdvih náboja {lift:F1} cm, rýchlosť na konci {endVx:F2} m/s");
        Assert.True(gain <= 2, $"energia vzrástla o {gain:F1} %");
        if (speed >= 1)
            Assert.True(Math.Abs(endVx + speed) > 0.2, "auto prekážku nezasiahlo, skúška nič nemeria");
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)2)]
    public void SlidingSidewaysIntoStump_WithClayFriction_DoesNotClimb(byte surface)
    {
        var (gain, lift, endVx, _) = SlideSideways(surface, 0.34, false, 0.15, 1.5);
        _out.WriteLine($"povrch {surface}, peň 15 cm, bokom 1,5 m/s, trenie 0,34: zdvih náboja {lift:F1} cm (limit 3), zisk energie {gain:F2} %, rýchlosť na konci {endVx:F2} m/s");
        Assert.True(lift <= 3, $"koleso vyliezlo na peň o {lift:F1} cm");
        Assert.True(gain <= 2, $"energia vzrástla o {gain:F1} %");
    }

    // Auto s pootočenou nápravou kope na mieste (ručná brzda, plný plyn); vráti zmenu zeme v mriežke bodov nad prekážkou.
    private static double[] DigNextTo(Func<Vec3, Obstacle> place, double seconds, out double dug)
    {
        var ground = Terrain((_, _) => 2, 0.7f);
        var car = TestSoilDrive.Make(ground);
        var hub = Hub(car, 0);
        var obstacle = place(hub);
        car.Obstacles = new ObstacleField(new[] { obstacle });
        TestSoilDrive.Run(car, 0.01);

        double[] Grid()
        {
            var values = new List<double>();
            for (double x = -0.06; x <= 0.061; x += 0.03)
            {
                for (double z = -0.06; z <= 0.061; z += 0.03)
                    values.Add(ground.DeltaAt(obstacle.Centre.X + x, obstacle.Centre.Z + z));
            }

            return values.ToArray();
        }

        var before = Grid();
        TestSoilDrive.Run(car, seconds, (c, _) =>
        {
            c.Inputs.Handbrake = 1;
            TestSoilDrive.Gas(c, 1);
        });
        var after = Grid();
        dug = -ground.DeltaAt(hub.X, hub.Z);
        return after.Zip(before, (a, b) => a - b).ToArray();
    }

    [Fact]
    public void DiggingBesideStump_DoesNotMoveGroundUnderIt()
    {
        var change = DigNextTo(hub => StumpOf(hub.X - 0.24, hub.Z, 0.2, 0.12), 15, out double dug);
        double worst = change.Max(Math.Abs);
        _out.WriteLine($"kopanie vedľa pňa 15 s: koleso vyhrabalo {dug * 100:F1} cm, zem pod pňom sa zmenila najviac o {worst * 1000:F3} mm (limit 0,1)");
        Assert.True(dug > 0.05, "koleso nekopalo, skúška nič nemeria");
        Assert.True(worst <= 1e-4, $"zem pod pňom sa zmenila o {worst * 1000:F3} mm");
    }

    // Hodená zem dopadá až 0,55 m za koleso, kam prekážka z okolia náboja (0,35 m) nedosiahne.
    [Fact]
    public void DiggingNextToStumpBehindTheWheel_DoesNotThrowSoilOnIt()
    {
        // Peň s polomerom 0,25 m: bilineárne čítanie zeme v bode nad ním nezasiahnu bunky mimo pňa.
        var change = DigNextTo(hub => StumpOf(hub.X, hub.Z + 0.7, 0.2, 0.25), 8, out double dug);
        double worst = change.Max(Math.Abs);
        _out.WriteLine($"kopanie, peň 0,7 m za kolesom, 8 s: koleso vyhrabalo {dug * 100:F1} cm, zem pod pňom sa zmenila najviac o {worst * 1000:F3} mm (limit 0,1)");
        Assert.True(dug > 0.05, "koleso nekopalo, skúška nič nemeria");
        Assert.True(worst <= 1e-4, $"zem pod pňom sa zmenila o {worst * 1000:F3} mm");
    }

    // Relax priamo: strmá stena pod vrchom prekážky sa nezosype, bez prekážky áno.
    [Fact]
    public void Relax_LeavesCellsUnderObstacleTopsAlone()
    {
        var soil = TestSoil.Config().StateFor(2, 0.5, TestCar.Load().TyreWidth);
        var field = new ObstacleField(new[] { StumpOf(0, 0, 0.4, 0.12) });

        // Najväčšia zmena zeme na kružnici s polomerom 0,09 m okolo stredu steny (pri strmej stene tam pri zosype vzniká zmena).
        double Run(ObstacleField? obstacles)
        {
            var ground = Uniform(2);
            // Strmá stena: bunky v kruhu s polomerom 0,1 m okolo stredu sú o 20 cm vyššie než okolie (sklon nad MaxSlope).
            var (i0, j0) = ground.CellOf(-0.3, -0.3);
            for (int j = j0; j <= j0 + 10; j++)
            {
                for (int i = i0; i <= i0 + 10; i++)
                {
                    var (px, pz) = ground.PositionOf(i, j);
                    if (px * px + pz * pz < 0.1 * 0.1)
                        ground.Edit(i, j).Dh = 0.2f;
                }
            }

            var before = new double[16];
            for (int k = 0; k < 16; k++)
                before[k] = ground.DeltaAt(0.09 * Math.Cos(k * Math.PI / 8), 0.09 * Math.Sin(k * Math.PI / 8));
            for (int pass = 0; pass < 4; pass++)
                WheelSoil.Relax(ground, soil, new Vec3(0, 0, 0), 0.3, obstacles);
            double worst = 0;
            for (int k = 0; k < 16; k++)
                worst = Math.Max(worst, Math.Abs(ground.DeltaAt(0.09 * Math.Cos(k * Math.PI / 8), 0.09 * Math.Sin(k * Math.PI / 8)) - before[k]));
            return worst;
        }

        double free = Run(null);
        double covered = Run(field);
        _out.WriteLine($"zosypanie steny 20 cm: zmena na kružnici 9 cm bez prekážky {free * 1000:F2} mm, s pňom {covered * 1000:F3} mm (limit 0,1)");
        Assert.True(free > 0.001, "bez prekážky sa stena nezosypala, skúška nič nemeria");
        Assert.True(covered <= 1e-4, $"zem pod pňom sa zmenila o {covered * 1000:F3} mm");
    }

    [Fact]
    public void StopDamping_WhenItIsTheReasonForRejection_NamesStopDamping()
    {
        // Tlmič ani pneumatika samy nápravu nerozkmitajú; až doraz vynásobený pomerom návratu.
        var stop = Assert.Throws<ArgumentException>(() => TestCar.Load(("susp.stopReboundRatio", 1000.0)));
        _out.WriteLine(stop.Message);
        Assert.Contains("susp.stopDamping", stop.Message);
        Assert.Contains("susp.stopReboundRatio", stop.Message);
        Assert.DoesNotContain("susp.reboundFront", stop.Message);
        Assert.DoesNotContain("susp.bumpFront", stop.Message);

        // Keď je príčinou tlmič, správa ostáva pri tlmiči.
        var damper = Assert.Throws<ArgumentException>(() => TestCar.Load(("susp.bumpFront", 1_000_000.0)));
        _out.WriteLine(damper.Message);
        Assert.Contains("susp.bumpFront", damper.Message);
        Assert.DoesNotContain("susp.stopDamping", damper.Message);
    }
}
