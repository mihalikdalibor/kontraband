namespace Kontraband.Physics;

// Pevnosť a tvar zeme v jednom mieste pri danom povrchu a vlhkosti. Počíta ich SoilConfig.StateFor.
internal readonly struct SoilState
{
    // Prvý milimeter zaborenia: pri nulovom stlačení nesmie únosnosť spadnúť na nulu.
    private const double FirstMillimetre = 0.001;

    // SI jednotky; K a C sú už delené mäkkosťou (soil.softness), TanPhi je tangens uhla vnútorného trenia.
    public double K { get; init; }
    public double N { get; init; }
    public double C { get; init; }
    public double TanPhi { get; init; }
    public double ShearK { get; init; }
    public double Remould { get; init; }
    public double Depth { get; init; }
    public double Bottom { get; init; }
    public double Rubber { get; init; }
    public double Turf { get; init; }
    public double TurfC { get; init; }
    public double Dig { get; init; }
    public double Berm { get; init; }
    public double MaxSlope { get; init; }
    public double KneadPass { get; init; }
    public double KneadSlip { get; init; }
    public double RateGain { get; init; }
    public double RateRef { get; init; }
    public double MaxBerm { get; init; }

    // Únosnosť pri stlačení, hĺbke pod pôvodným povrchom a rozbahnení (0 až 1).
    public double Yield(double compaction, double depth, double kneading)
    {
        double s = 1 - (1 - Remould) * kneading;
        double y = K * s * Math.Pow(Math.Max(compaction, 0) + FirstMillimetre, N) + Turf * (1 - kneading);
        if (depth > Depth)
        {
            y += Bottom * (depth - Depth);
        }

        return y;
    }
}
