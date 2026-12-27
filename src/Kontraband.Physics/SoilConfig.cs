namespace Kontraband.Physics;

// Povrchy a parametre zeme z game/data/surfaces.json. Jednotky kPa, kN a mm sa menia na SI iba tu.
public sealed class SoilConfig
{
    // Povrchy: 0 asfalt, 1 tráva, 2 hlina, 3 klzké.
    public const int SurfaceCount = 4;

    // Referenčná rýchlosť stláčania (m/s); pri nej je spevnenie nulové.
    internal const double RateRef = 0.01;

    // Hustota zeme (kg/m³) pre váhu zeme pod karosériou.
    internal const double SoilDensity = 1800;

    private const byte Asphalt = 0;
    internal const byte Grass = 1;
    internal const byte Dirt = 2;
    private const byte Slick = 3;

    private readonly double[] _friction = new double[SurfaceCount];
    private readonly double[] _frictionWet = new double[SurfaceCount];
    private readonly double _grassTurf;
    private readonly double _grassTurfCohesion;
    private readonly double _softness;
    private readonly double _digScale;
    private readonly double _exponent;
    private readonly double _moistureCurve;
    private readonly Pair _kc;
    private readonly Pair _kphi;
    private readonly Pair _cohesion;
    private readonly Pair _phi;
    private readonly double _shearModulus;
    private readonly Pair _remould;
    private readonly double _rateGain;
    private readonly Pair _depth;
    private readonly double _bottomStiffness;
    private readonly double _kneadPass;
    private readonly double _kneadSlip;
    private readonly Pair _dig;
    private readonly Pair _berm;
    private readonly double _maxBerm;
    private readonly Pair _slope;

    private SoilConfig(ParamSet p)
    {
        _friction[Asphalt] = NotNegative(p, "asphalt.friction");
        _friction[Grass] = NotNegative(p, "grass.friction");
        _friction[Dirt] = NotNegative(p, "dirt.friction");
        _friction[Slick] = NotNegative(p, "slick.friction");
        // Asfalt a klzké nemajú mokrú verziu, takže sa tam počíta suché trenie.
        _frictionWet[Asphalt] = _friction[Asphalt];
        _frictionWet[Slick] = _friction[Slick];
        _frictionWet[Grass] = NotNegative(p, "grass.frictionWet");
        _frictionWet[Dirt] = NotNegative(p, "dirt.frictionWet");

        _grassTurf = NotNegative(p, "grass.turfStrength") * 1000;
        _grassTurfCohesion = NotNegative(p, "grass.turfCohesion") * 1000;
        MoistureOffset = p["soil.moistureOffset"];
        _softness = Positive(p, "soil.softness");
        _digScale = NotNegative(p, "soil.digScale");
        _exponent = Positive(p, "soil.exponent");
        _moistureCurve = NotNegative(p, "soil.moistureCurve");

        _kc = LogPair(p, "soil.kcDry", "soil.kcWet", 1000);
        _kphi = LogPair(p, "soil.kphiDry", "soil.kphiWet", 1000);
        _cohesion = LogPair(p, "soil.cohesionDry", "soil.cohesionWet", 1000);
        _phi = LinearPair(p, "soil.frictionAngleDry", "soil.frictionAngleWet", (q, key) => InRange(q, key, 0, 60));
        _shearModulus = Positive(p, "soil.shearModulus");
        _remould = LinearPair(p, "soil.remouldDry", "soil.remouldWet", (q, key) => InRange(q, key, 0, 1));
        _rateGain = NotNegative(p, "soil.rateGain");
        _depth = LinearPair(p, "soil.depthDry", "soil.depthWet", Positive);
        _bottomStiffness = NotNegative(p, "soil.bottomStiffness") * 1000;
        _kneadPass = NotNegative(p, "soil.kneadPass");
        _kneadSlip = NotNegative(p, "soil.kneadSlip");
        _dig = LogPair(p, "soil.digDry", "soil.digWet", 0.001);
        _berm = LinearPair(p, "soil.bermDry", "soil.bermWet", (q, key) => InRange(q, key, 0, 1));
        _maxBerm = NotNegative(p, "soil.maxBerm");
        _slope = LinearPair(p, "soil.slopeDry", "soil.slopeWet", Positive);
    }

    // Posun vlhkosti celej mapy; pridáva ho DeformableGround.MoistureAt, takže sa dá meniť za jazdy.
    public double MoistureOffset { get; }

    public static SoilConfig From(ParamSet p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new SoilConfig(p);
    }

    public static bool IsSoft(byte surface) => surface == Grass || surface == Dirt;

    public double Friction(byte surface) => _friction[CheckSurface(surface)];

    // Stav zeme pre pevnosti pod jedným kolesom. Vlhkosť je už s posunom (MoistureAt), tu sa iba orezáva.
    internal SoilState StateFor(byte surface, double moisture, double width)
    {
        if (!IsSoft(surface))
        {
            throw new ArgumentException("Pevný povrch nemá stav zeme.", nameof(surface));
        }

        if (!double.IsFinite(moisture))
        {
            throw new ArgumentException("Vlhkosť musí byť konečné číslo.", nameof(moisture));
        }

        if (!(width > 0 && double.IsFinite(width)))
        {
            throw new ArgumentException("Šírka pneumatiky musí byť väčšia ako 0.", nameof(width));
        }

        int index = CheckSurface(surface);
        double m = Math.Clamp(moisture, 0, 1);
        double q = Math.Pow(m, _moistureCurve);
        bool grass = surface == Grass;
        return new SoilState
        {
            K = (_kc.Logarithmic(q) / width + _kphi.Logarithmic(q)) / _softness,
            N = _exponent,
            C = _cohesion.Logarithmic(q) / _softness,
            TanPhi = Math.Tan(_phi.Linear(m) * Math.PI / 180),
            ShearK = _shearModulus,
            Remould = _remould.Linear(m),
            Depth = _depth.Linear(m),
            Bottom = _bottomStiffness,
            Rubber = new Pair(_friction[index], _frictionWet[index]).Linear(m),
            Turf = grass ? _grassTurf : 0,
            TurfC = grass ? _grassTurfCohesion : 0,
            Dig = _dig.Logarithmic(q) * _digScale,
            Berm = _berm.Linear(m),
            MaxSlope = _slope.Linear(m),
            KneadPass = _kneadPass,
            KneadSlip = _kneadSlip,
            RateGain = _rateGain,
            RateRef = RateRef,
            MaxBerm = _maxBerm,
        };
    }

    private static int CheckSurface(byte surface)
    {
        if (surface >= SurfaceCount)
        {
            throw new ArgumentOutOfRangeException(nameof(surface), surface, "Povrch nie je v zozname povrchov.");
        }

        return surface;
    }

    // Suchá a mokrá hodnota sa menia podľa vlhkosti: logaritmicky (moduly, súdržnosť, zaborenie) alebo lineárne.
    private readonly record struct Pair(double Dry, double Wet)
    {
        public double Logarithmic(double q) => Dry * Math.Pow(Wet / Dry, q);

        public double Linear(double m) => Dry + (Wet - Dry) * m;
    }

    // Logaritmicky miešaná dvojica: suchá hodnota musí byť väčšia ako 0, inak by vyšlo NaN.
    private static Pair LogPair(ParamSet p, string dryKey, string wetKey, double scale) =>
        new(Positive(p, dryKey) * scale, NotNegative(p, wetKey) * scale);

    private static Pair LinearPair(ParamSet p, string dryKey, string wetKey, Func<ParamSet, string, double> check) =>
        new(check(p, dryKey), check(p, wetKey));

    private static double Positive(ParamSet p, string key)
    {
        double value = p[key];
        if (!(value > 0))
        {
            throw Invalid(key, "musí byť väčšie ako 0");
        }

        return value;
    }

    private static double NotNegative(ParamSet p, string key)
    {
        double value = p[key];
        if (!(value >= 0))
        {
            throw Invalid(key, "nesmie byť záporné");
        }

        return value;
    }

    private static double InRange(ParamSet p, string key, double min, double max)
    {
        double value = p[key];
        if (!(value >= min && value <= max))
        {
            throw Invalid(key, $"musí byť v intervale <{min}; {max}>");
        }

        return value;
    }

    private static ArgumentException Invalid(string key, string reason) =>
        new($"Neplatná hodnota \"{key}\": {reason}.");
}
