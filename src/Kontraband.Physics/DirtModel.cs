namespace Kontraband.Physics;

// Špina na aute: každé koleso má zónu (0 čisté, 1 zaliate blatom) a karoséria má vlastnú hodnotu.
// Zóna rastie, keď koleso šmýka na mäkkej zemi, a pri jazde vo vlhkom blate. Karoséria dostáva
// špinu zo striekancov: od rýchlosti auta a od kolies, ktoré šmýkajú (aj keď auto stojí a kolesá sa točia). Bez Godotu.
public sealed class DirtModel
{
    // Poradie kolies ako v jadre: ľavé predné, pravé predné, ľavé zadné, pravé zadné.
    public const int Zones = 4;

    private const double SlipGain = 0.10;
    private const double SlipCap = 6;
    private const double SpeedGain = 0.05;
    private const double SpeedCap = 15;
    private const double SinkageFull = 0.02;
    private const double WetFrom = 0.35;
    private const double WetTo = 0.75;
    private const double ApproachRate = 0.12;
    private const double BodyShare = 1.0;
    // Prešmyk (m/s), pri ktorom koleso striekne blato naplno.
    private const double SplashSlip = 4;

    private readonly double[] _zones = new double[Zones];
    private double _gainRate = 1;
    private double _splashSpeed = 8;

    // Koľko blata pribudne za sekundu pri prísune 1; nula vypne tvorbu špiny.
    public double GainRate
    {
        get => _gainRate;
        set
        {
            if (!double.IsFinite(value) || value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Prísun musí byť konečné číslo 0 alebo väčšie.");
            _gainRate = value;
        }
    }

    // Rýchlosť (m/s), pri ktorej striekance zaliatia karosériu naplno.
    public double SplashSpeed
    {
        get => _splashSpeed;
        set
        {
            if (!double.IsFinite(value) || value <= 0)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Rýchlosť striekancov musí byť konečné číslo väčšie ako 0.");
            _splashSpeed = value;
        }
    }

    // Špina karosérie 0 až 1.
    public double Body { get; private set; }

    public double Zone(int i)
    {
        if ((uint)i >= Zones)
            throw new ArgumentOutOfRangeException(nameof(i), i, "Index kolesa musí byť 0 až 3.");
        return _zones[i];
    }

    public void Clean()
    {
        Array.Clear(_zones);
        Body = 0;
    }

    // Jeden krok: dt v sekundách, speed v m/s (berie sa absolútna hodnota, pri cúvaní blato neodpadáva),
    // po jednom údaji na koleso. NaN sa berie ako 0; dt, ktoré nie je kladné a konečné, nič nerobí.
    public void Step(double dt, double speed, ReadOnlySpan<double> soilSlip, ReadOnlySpan<double> sinkage, ReadOnlySpan<double> moisture)
    {
        if (soilSlip.Length != Zones || sinkage.Length != Zones || moisture.Length != Zones)
            throw new ArgumentException("Každý údaj musí mať štyri hodnoty, jednu na koleso.");
        if (!double.IsFinite(dt) || dt <= 0)
            return;

        double speedMagnitude = Math.Abs(Sane(speed));
        double speedTerm = Math.Min(speedMagnitude, SpeedCap);
        double speedSplash = speedMagnitude / SplashSpeed;
        double bodyInput = 0;

        for (int i = 0; i < Zones; i++)
        {
            double slip = Math.Min(Math.Abs(Sane(soilSlip[i])), SlipCap);
            double wet = Smoothstep(WetFrom, WetTo, Sane(moisture[i]));
            double soft = Math.Clamp(Sane(sinkage[i]) / SinkageFull, 0, 1);
            double input = GainRate * (SlipGain * slip + SpeedGain * speedTerm * wet) * soft;
            double splash = Math.Clamp(Math.Max(speedSplash, slip / SplashSlip), 0, 1);
            bodyInput += input * splash;

            double fraction = Math.Clamp(input * dt * ApproachRate, 0, 1);
            _zones[i] += fraction * (1 - _zones[i]);
        }

        double bodyFraction = Math.Clamp(dt * BodyShare * (bodyInput / Zones) * ApproachRate, 0, 1);
        Body += bodyFraction * (1 - Body);
    }

    private static double Sane(double x) => double.IsNaN(x) ? 0 : x;

    private static double Smoothstep(double from, double to, double x)
    {
        double t = Math.Clamp((x - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
