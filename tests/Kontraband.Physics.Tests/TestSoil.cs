namespace Kontraband.Physics.Tests;

// Pomocník pre mäkkú zem bez auta: používa iba SoilConfig a DeformableGround (iterácia 1).
internal static class TestSoil
{
    // Počiatok jemnej mriežky pri veľkosti 121 buniek po 1 m: stred mapy je v (0, 0).
    public const double Origin = -60;

    public static SoilConfig Config(params (string Key, double Value)[] overrides)
    {
        var p = ParamSet.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "surfaces.json")));
        foreach (var (key, value) in overrides)
            p[key] = value;
        return SoilConfig.From(p);
    }

    // Rovná zem (alebo so sklonom −slope·z) s jedným povrchom a rovnakou vlhkosťou.
    public static DeformableGround Flat(double moisture, double slope = 0, byte surface = 2, int size = 121, SoilConfig? config = null) =>
        Build(moisture, slope, size, config, (_, _) => surface);

    // Asfalt pre x < 0 a hlina pre x ≥ 0 (hranica medzi stĺpcami size/2 − 1 a size/2).
    public static DeformableGround Split(double moisture, int size = 121) =>
        Build(moisture, 0, size, null, (column, _) => column < size / 2 ? (byte)0 : (byte)2);

    // Najhlbšia koľaj v pásme ±0.1 m okolo x pri danom z, ako kladná hĺbka.
    public static double RutDepth(DeformableGround ground, double x, double z)
    {
        double deepest = 0;
        for (int k = -10; k <= 10; k++)
            deepest = Math.Min(deepest, ground.DeltaAt(x + k * 0.01, z));
        return -deepest;
    }

    public static void AssertNear(double expected, double actual, double tolerance) =>
        Assert.True(Math.Abs(actual - expected) <= tolerance, $"očakávané {expected}, namerané {actual}");

    private static DeformableGround Build(double moisture, double slope, int size, SoilConfig? config, Func<int, int, byte> surfaceAt)
    {
        double origin = -(size - 1) / 2.0;
        int n = size * size;
        var heights = new float[n];
        var surfaces = new byte[n];
        var moist = new float[n];
        for (int row = 0; row < size; row++)
            for (int column = 0; column < size; column++)
            {
                int k = row * size + column;
                heights[k] = (float)(-slope * (origin + row));
                surfaces[k] = surfaceAt(column, row);
                moist[k] = (float)moisture;
            }

        return new DeformableGround(origin, origin, 1.0, size, size, heights, surfaces, moist, config ?? Config());
    }
}
