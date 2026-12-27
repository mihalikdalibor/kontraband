using static Kontraband.Physics.Tests.TestSoil;

namespace Kontraband.Physics.Tests;

public sealed class SoilTests
{
    private const double ClayWidth = 0.175;
    private const double FineCell = 0.0625;
    private const int Texels = 67;

    private static SoilState Clay(double moisture) => Config().StateFor(2, moisture, ClayWidth);

    [Fact]
    public void Yield_GrowsWithCompaction_FallsWithMoisture()
    {
        double previous = double.PositiveInfinity;
        foreach (double moisture in new[] { 0.2, 0.5, 0.8 })
        {
            var state = Clay(moisture);
            double low = state.Yield(0.01, 0.05, 0);
            double mid = state.Yield(0.05, 0.05, 0);
            double high = state.Yield(0.1, 0.05, 0);

            Assert.True(low < mid && mid < high, $"vlhkosť {moisture}: pevnosť nerastie so stlačením ({low:F0}, {mid:F0}, {high:F0} Pa)");
            Assert.True(mid < previous, $"vlhkosť {moisture}: pevnosť neklesá s vlhkosťou");
            previous = mid;
        }
    }

    [Fact]
    public void Yield_MatchesClayAt38Percent()
    {
        // Íl s vlhkosťou 38 %: (13.19 / 0.175 + 692) · 0.05^0.5 ≈ 172 kPa.
        double yield = Clay(0.47).Yield(0.05, 0.05, 0);
        Assert.InRange(yield, 130e3, 200e3);
    }

    [Fact]
    public void Softness_DividesStrength()
    {
        double normal = Clay(0.47).Yield(0.05, 0.05, 0);
        double soft = Config(("soil.softness", 2)).StateFor(2, 0.47, ClayWidth).Yield(0.05, 0.05, 0);

        Assert.InRange(soft / normal, 0.499, 0.501);
    }

    [Fact]
    public void MoistureOffset_ShiftsAndClamps()
    {
        // Posun pridáva MoistureAt: 0.4 + 0.3 = 0.7, orezané na 0 až 1.
        AssertNear(0.7, Flat(0.4, config: Config(("soil.moistureOffset", 0.3))).MoistureAt(0, 0), 1e-6);
        AssertNear(1.0, Flat(0.9, config: Config(("soil.moistureOffset", 0.3))).MoistureAt(0, 0), 1e-6);
        AssertNear(0.0, Flat(0.5, config: Config(("soil.moistureOffset", -1))).MoistureAt(0, 0), 1e-6);

        // StateFor už posun nepridáva, iba orezáva vlhkosť na 0 až 1.
        var plain = Config();
        AssertNear(
            plain.StateFor(2, 1.0, ClayWidth).Yield(0.05, 0.05, 0),
            plain.StateFor(2, 1.5, ClayWidth).Yield(0.05, 0.05, 0),
            1e-6);
        AssertNear(
            plain.StateFor(2, 0.0, ClayWidth).Yield(0.05, 0.05, 0),
            plain.StateFor(2, -0.5, ClayWidth).Yield(0.05, 0.05, 0),
            1e-6);
    }

    [Theory]
    [InlineData("soil.softness", 0.0)]
    [InlineData("soil.exponent", -1.0)]
    public void From_RejectsBadValue(string key, double value)
    {
        var ex = Assert.ThrowsAny<ArgumentException>(() => Config((key, value)));
        Assert.Contains(key, ex.Message);
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)3)]
    public void StateFor_HardSurfaceThrows(byte surface)
    {
        var config = Config();
        Assert.ThrowsAny<ArgumentException>(() => config.StateFor(surface, 0.5, ClayWidth));
    }

    [Fact]
    public void IsSoft_OnlyGrassAndDirt()
    {
        Assert.False(SoilConfig.IsSoft(0));
        Assert.True(SoilConfig.IsSoft(1));
        Assert.True(SoilConfig.IsSoft(2));
        Assert.False(SoilConfig.IsSoft(3));
    }

    [Fact]
    public void Constructor_RejectsBadMoisture()
    {
        var config = Config();
        var heights = new float[4];
        var surfaces = new byte[4];
        Assert.ThrowsAny<ArgumentException>(() =>
            new DeformableGround(0, 0, 1, 2, 2, heights, surfaces, new float[] { 0.5f, 0.5f, 0.5f, 1.5f }, config));
        Assert.ThrowsAny<ArgumentException>(() =>
            new DeformableGround(0, 0, 1, 2, 2, heights, surfaces, new float[3], config));
    }

    [Fact]
    public void Ground_UntouchedHasNoChunks()
    {
        var ground = Flat(0.5, slope: 0.2);

        AssertNear(-0.2 * 0.2, ground.Sample(0.3, 0.2).Height, 1e-6);
        Assert.Equal(0, ground.ChunkCount);
    }

    [Fact]
    public void Carve_ChangesOnlyNearby()
    {
        var ground = Flat(0.5);
        ground.Carve(0, 0, 0.5, -0.2, 0);

        AssertNear(-0.2, ground.DeltaAt(0, 0), 0.01);
        AssertNear(0, ground.DeltaAt(0.7, 0), 1e-9);
    }

    [Fact]
    public void Carve_SkipsHardSurface()
    {
        var ground = Flat(0.5, surface: 0);
        ground.Carve(0, 0, 0.5, -0.2, 0);

        Assert.Equal(0, ground.ChunkCount);
        AssertNear(0, ground.DeltaAt(0, 0), 1e-9);
    }

    [Fact]
    public void Carve_OverlappingPits_DoNotSum()
    {
        var ground = Flat(0.5);
        ground.Carve(0, 0, 0.5, -0.2, 0);
        ground.Carve(0, 0, 0.5, -0.2, 0);

        AssertNear(-0.2, ground.DeltaAt(0, 0), 0.01);
    }

    [Fact]
    public void Carve_PositiveDelta_MakesMound()
    {
        var ground = Flat(0.5);
        ground.Carve(0, 0, 0.5, 0.1, 0);

        AssertNear(0.1, ground.DeltaAt(0, 0), 0.01);
    }

    [Fact]
    public void Carve_KeepsOriginalNormal()
    {
        var ground = Flat(0.5, slope: 0.2);
        ground.Carve(0, 0, 0.5, -0.2, 0);

        var sample = ground.Sample(0, 0);
        var plane = new PlaneGround(slope: 0.2).Sample(0, 0);
        AssertNear(-0.2, sample.Height, 0.01);
        AssertNear(plane.Normal.X, sample.Normal.X, 1e-6);
        AssertNear(plane.Normal.Y, sample.Normal.Y, 1e-6);
        AssertNear(plane.Normal.Z, sample.Normal.Z, 1e-6);
    }

    [Fact]
    public void Carve_AcrossChunkBorder()
    {
        // Bod (0, 0) je hranica blokov: globálne bunky 959 a 960 patria blokom 14 a 15.
        var ground = Flat(0.5);
        ground.Carve(0, 0, 0.5, -0.2, 0);

        var dirty = DrainDirty(ground);
        Assert.Contains((14, 15), dirty);
        Assert.Contains((15, 15), dirty);

        double previous = ground.Sample(-0.5, 0).Height;
        for (int k = 1; k <= 100; k++)
        {
            double x = -0.5 + k * 0.01;
            double h = ground.Sample(x, 0).Height;
            Assert.True(Math.Abs(h - previous) < 0.02, $"skok výšky {Math.Abs(h - previous) * 100:F2} cm pri x = {x:F2}");
            previous = h;
        }
    }

    [Fact]
    public void DirtyChunks_EachOnce()
    {
        var ground = Flat(0.5);
        ground.Carve(0, 0, 0.5, -0.2, 0);
        ground.Carve(0.05, 0.02, 0.5, -0.1, 0);

        var first = DrainDirty(ground);
        Assert.Equal(first.Count, first.Distinct().Count());
        Assert.Contains((14, 14), first);
        Assert.Contains((14, 15), first);
        Assert.Contains((15, 14), first);
        Assert.Contains((15, 15), first);
        Assert.False(ground.TryTakeDirtyChunk(out _, out _));

        ground.Carve(0, 0, 0.5, -0.2, 0);
        Assert.Contains((15, 15), DrainDirty(ground));
    }

    [Fact]
    public void Reset_RestoresAndMarksDirty()
    {
        var ground = Flat(0.5);
        ground.Carve(0, 0, 0.5, -0.2, 0);
        DrainDirty(ground);

        ground.Reset();

        Assert.Equal(0, ground.ChunkCount);
        AssertNear(0, ground.DeltaAt(0, 0), 1e-9);
        AssertNear(0, ground.Sample(0, 0).Height, 1e-9);
        Assert.Contains((15, 15), DrainDirty(ground));
    }

    [Fact]
    public void CopyChunk_MatchesSample()
    {
        var ground = Flat(0.5);
        ground.Carve(0, 0, 0.5, -0.2, 0.4);
        var copy = CopyOf(ground, 15, 15);

        foreach (var (i, j) in new[] { (10, 20), (0, 0), (63, 1), (5, 62), (-1, -1), (63, 63) })
        {
            double x = Origin + (15 * 64 + i) * FineCell;
            double z = Origin + (15 * 64 + j) * FineCell;
            int o = Offset(i + 1, j + 1);

            AssertNear(ground.Sample(x, z).Height, copy[o], 1e-4);
            AssertNear(ground.DeltaAt(x, z), copy[o + 1], 1e-4);
            AssertNear(ground.KneadingAt(x, z), copy[o + 2], 1e-4);
            AssertNear(0.5, copy[o + 3], 1e-4);
        }

        // Susedný blok 14 na spoločnej hranici x (tri stĺpce texelov) má rovnaké hodnoty.
        var left = CopyOf(ground, 14, 15);
        for (int tz = 0; tz < Texels; tz++)
            for (int tx = 64; tx <= 66; tx++)
                for (int c = 0; c < 4; c++)
                    AssertNear(copy[Offset(tx - 64, tz) + c], left[Offset(tx, tz) + c], 1e-4);

        // Susedný blok (15, 14) na spoločnej hranici z.
        var below = CopyOf(ground, 15, 14);
        for (int tx = 0; tx < Texels; tx++)
            for (int tz = 64; tz <= 66; tz++)
                for (int c = 0; c < 4; c++)
                    AssertNear(copy[Offset(tx, tz - 64) + c], below[Offset(tx, tz) + c], 1e-4);
    }

    [Fact]
    public void OutsideGrid_IsSafe()
    {
        var ground = Flat(0.5);
        ground.Carve(1000, 1000, 0.5, -0.2, 0.3);
        ground.Carve(-60.2, 0, 0.5, -0.1, 0);
        ground.Carve(-1000, -1000, 0.5, -0.2, 0);

        Assert.True(double.IsFinite(ground.Sample(1000, 1000).Height));
        AssertNear(ground.Sample(60, 60).Height, ground.Sample(1000, 1000).Height, 1e-9);

        // Texely mimo mriežky berú najbližší platný bod: roh (−1, −1) má výšku bodu (0, 0).
        var corner = CopyOf(ground, 0, 0);
        for (int c = 0; c < 4; c++)
            Assert.True(double.IsFinite(corner[Offset(0, 0) + c]));
        AssertNear(corner[Offset(1, 1)], corner[Offset(0, 0)], 1e-4);
        AssertNear(corner[Offset(1, 1)], corner[Offset(0, 1)], 1e-4);
        AssertNear(corner[Offset(1, 1)], corner[Offset(1, 0)], 1e-4);
    }

    [Fact]
    public void Configure_KeepsShape()
    {
        var ground = Flat(0.5);
        ground.Carve(0, 0, 0.5, -0.2, 0);
        double before = ground.DeltaAt(0, 0);

        ground.Configure(Config(("soil.softness", 2), ("soil.moistureOffset", 0.3)));

        AssertNear(before, ground.DeltaAt(0, 0), 1e-9);
    }

    private static List<(int Cx, int Cz)> DrainDirty(DeformableGround ground)
    {
        var list = new List<(int Cx, int Cz)>();
        while (ground.TryTakeDirtyChunk(out int cx, out int cz))
            list.Add((cx, cz));
        return list;
    }

    private static float[] CopyOf(DeformableGround ground, int cx, int cz)
    {
        var target = new float[Texels * Texels * 4];
        ground.CopyChunk(cx, cz, target);
        return target;
    }

    private static int Offset(int tx, int tz) => (tz * Texels + tx) * 4;
}
