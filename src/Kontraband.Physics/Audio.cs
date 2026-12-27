namespace Kontraband.Physics;

// Syntéza zvuku motora a pneumatík bez Godotu. Výstup je vždy v −1..1 a konečný.
public sealed class EngineSynth
{
    private const double RpmPerHz = 120;
    private const double SilentRpm = 50;
    private const double FadeSeconds = 0.1;
    private const double MaxFrequencyFraction = 0.45;
    private const uint Seed = 0x6D2B79F5;

    private static readonly int[] Harmonics = { 1, 2, 3, 4, 5, 6, 8, 10, 12, 16, 20, 24 };
    private static readonly double[] Weights = { 0.05, 0.25, 0.05, 1.0, 0.05, 0.20, 0.55, 0.12, 0.35, 0.22, 0.14, 0.10 };

    // Výfukový impulz: exponenciálna špička po každom zapálení, odčítanou strednou hodnotou nulová.
    private const double PulseTau = 0.0015;
    private const double ExhaustMix = 6;
    private const double HarmonicRpmScale = 2500;
    private const double HarmonicMinScale = 0.35;

    private static readonly (double Frequency, double Bandwidth, double Weight)[] ExhaustBands =
    {
        (125, 45, 1.0),
        (240, 70, 0.8),
        (430, 120, 0.5),
    };

    // Tlmič výfuku: hranica dolného priepustu (Hz) a o koľko Hz ju zvýši plná záťaž. Nekonečno znamená bez tlmiča.
    private const double MufflerLoadShift = 700;

    private readonly double _sampleRate;
    private readonly double _maxFrequency;
    private readonly double _fadeStep;
    private readonly Resonator[] _exhaust;
    private XorshiftNoise _noise = new(Seed);
    private double _phase;
    private double _filterState;
    private double _mufflerState;
    private double _pulseLast;
    private double _pulseBefore;
    private double _gate;
    private double _lastRpm;
    private double _lastLoad;
    private bool _started;

    // Hranica tlmiča (Hz) pri nulovej záťaži. Nekonečno, 0 alebo NaN znamená, že tlmič nie je a filter sa nevolá.
    public double MufflerCutoff { get; set; } = double.PositiveInfinity;

    public EngineSynth(int sampleRate)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        _sampleRate = sampleRate;
        _maxFrequency = MaxFrequencyFraction * sampleRate;
        _fadeStep = 1 / (FadeSeconds * sampleRate);
        _exhaust = new Resonator[ExhaustBands.Length];
        for (int j = 0; j < ExhaustBands.Length; j++)
        {
            _exhaust[j] = new Resonator(ExhaustBands[j].Frequency, ExhaustBands[j].Bandwidth, sampleRate);
        }
    }

    // Otáčky a záťaž sa v bloku menia lineárne od posledných hodnôt predošlého bloku.
    public void Fill(Span<float> samples, double rpm, double load, bool running)
    {
        if (samples.Length == 0)
        {
            return;
        }

        rpm = AudioMath.NonNegative(rpm);
        load = AudioMath.Unit(load);
        double target = (running || rpm >= SilentRpm) ? 1 : 0;
        if (!_started)
        {
            _started = true;
            _lastRpm = rpm;
            _lastLoad = load;
            _gate = target;
        }

        // Neplatná hranica (NaN, záporná) sa berie ako bez tlmiča.
        double muffler = MufflerCutoff;
        bool muffled = muffler > 0 && muffler < double.PositiveInfinity;
        int count = samples.Length;
        for (int i = 0; i < count; i++)
        {
            double t = (i + 1.0) / count;
            double r = _lastRpm + (rpm - _lastRpm) * t;
            double l = _lastLoad + (load - _lastLoad) * t;
            double f0 = r / RpmPerHz;
            double phase = _phase;

            double harmonic = 0;
            for (int k = 0; k < Harmonics.Length; k++)
            {
                if (f0 * Harmonics[k] <= _maxFrequency)
                {
                    harmonic += Weights[k] * Math.Sin(Harmonics[k] * phase);
                }
            }

            harmonic *= Math.Clamp(r / HarmonicRpmScale, HarmonicMinScale, 1);

            // Obálka šumu ide frekvenciou 4·f0 = rpm/30 Hz, čiže dvakrát za otáčku.
            double envelope = Math.Max(0.0, Math.Sin(4 * phase));
            double noise = _noise.Next() * envelope * (0.1 + 0.5 * l);

            // Pri 27–40 Hz by reproduktor tón nezvládol, preto výfuk nesie zvuk pri nízkych otáčkach.
            // Perióda zapaľovania je 30/rpm s; pri tichom motore impulz nie je.
            double pulse = 0;
            if (r >= SilentRpm)
            {
                double period = 30 / r;
                double since = ((4 * phase / AudioMath.TwoPi) % 1) * period;
                double mean = PulseTau / period * (1 - Math.Exp(-period / PulseTau));
                pulse = Math.Exp(-since / PulseTau) - mean;
            }

            // Rezonátory dostávajú rozdiel dvoch vzoriek, takže majú nulu pri 0 Hz.
            double difference = pulse - _pulseBefore;
            _pulseBefore = _pulseLast;
            _pulseLast = pulse;
            double exhaust = 0;
            for (int j = 0; j < _exhaust.Length; j++)
            {
                exhaust += ExhaustBands[j].Weight * _exhaust[j].Step(difference);
            }

            // Filter berie tón, šum aj výfuk, takže pri nízkej záťaži motor znie tmavšie.
            _filterState = AudioMath.OnePole(_filterState, harmonic + noise + ExhaustMix * exhaust, 500 + 0.35 * r + 2500 * l, _sampleRate);

            double x = _filterState * (0.35 + 0.65 * l);
            _gate += Math.Clamp(target - _gate, -_fadeStep, _fadeStep);
            double output = Math.Tanh(1.2 * x) * 0.8 * _gate;

            // Tlmič je až za výstupom, lebo tanh pridáva vyššie harmonické, ktoré by inak ostali. Pri plnej záťaži
            // sa hranica zdvihne, motor je hlasnejší.
            if (muffled)
            {
                _mufflerState = AudioMath.OnePole(_mufflerState, output, muffler + MufflerLoadShift * l, _sampleRate);
                output = _mufflerState;
            }

            samples[i] = (float)output;

            // Fáza sa obaľuje do 0..2π, aby presnosť double zostala na celej dĺžke behu.
            _phase = (phase + AudioMath.TwoPi * f0 / _sampleRate) % AudioMath.TwoPi;
        }

        _lastRpm = rpm;
        _lastLoad = load;
    }
}

public sealed class TyreSynth
{
    private const double SpeedAtFullRolling = 35;
    private const double SquealA = 820;
    private const double SquealB = 1130;
    private const double SquealDetune = 0.04;
    private const double SlowNoiseCutoff = 2;
    private const double SoftCutoff = 900;
    private const uint Seed = 0x9E3779B9;

    private readonly double _sampleRate;
    private readonly double _slowGain;
    private XorshiftNoise _noise = new(Seed);
    private double _rollingState;
    private double _softState;
    private double _slowState;
    private double _phaseA;
    private double _phaseB;
    private double _lastSpeed;
    private double _lastSkid;
    private double _lastHardness;
    private bool _started;

    public TyreSynth(int sampleRate)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        _sampleRate = sampleRate;

        // Jednopólový filter zoslabí biely šum; zosilnenie ho vráti na jednotkovú RMS.
        double alpha = 1 - Math.Exp(-AudioMath.TwoPi * SlowNoiseCutoff / sampleRate);
        _slowGain = Math.Sqrt(3 * (2 - alpha) / alpha);
    }

    // Rýchlosť, preklz a tvrdosť povrchu sa v bloku menia lineárne od posledných hodnôt predošlého bloku.
    public void Fill(Span<float> samples, double speed, double skid, double hardness)
    {
        if (samples.Length == 0)
        {
            return;
        }

        speed = AudioMath.NonNegative(speed);
        skid = AudioMath.Unit(skid);
        hardness = AudioMath.Unit(hardness);
        if (!_started)
        {
            _started = true;
            _lastSpeed = speed;
            _lastSkid = skid;
            _lastHardness = hardness;
        }

        int count = samples.Length;
        for (int i = 0; i < count; i++)
        {
            double t = (i + 1.0) / count;
            double v = _lastSpeed + (speed - _lastSpeed) * t;
            double s = _lastSkid + (skid - _lastSkid) * t;
            double h = _lastHardness + (hardness - _lastHardness) * t;

            double white = _noise.Next();
            _rollingState = AudioMath.OnePole(_rollingState, white, 300 + 25 * v, _sampleRate);
            _slowState = AudioMath.OnePole(_slowState, _noise.Next(), SlowNoiseCutoff, _sampleRate);
            double detune = 1 + SquealDetune * Math.Clamp(_slowState * _slowGain, -1, 1);

            double rollingLevel = Math.Min(1.0, v / SpeedAtFullRolling);
            double rolling = 0.35 * rollingLevel * rollingLevel * _rollingState;
            // Filter a zosilnenie 2 urobia z tohto šumu škrabanie na tráve a hline, nie syčanie.
            _softState = AudioMath.OnePole(_softState, 0.4 * s * (1 - h) * white, SoftCutoff, _sampleRate);
            double soft = 2 * _softState;
            double squeal = 0.5 * s * h * (Math.Sin(_phaseA) + Math.Sin(_phaseB));
            samples[i] = (float)Math.Tanh(rolling + soft + squeal);

            _phaseA = (_phaseA + AudioMath.TwoPi * SquealA * detune / _sampleRate) % AudioMath.TwoPi;
            _phaseB = (_phaseB + AudioMath.TwoPi * SquealB * detune / _sampleRate) % AudioMath.TwoPi;
        }

        _lastSpeed = speed;
        _lastSkid = skid;
        _lastHardness = hardness;
    }
}

internal static class AudioMath
{
    public const double TwoPi = 2 * Math.PI;

    // NaN, záporné a nekonečné hodnoty sa berú ako 0.
    public static double NonNegative(double x) => double.IsFinite(x) && x > 0 ? x : 0;

    // NaN sa berie ako 0, ostatné hodnoty sa orežú do 0..1.
    public static double Unit(double x) => double.IsNaN(x) ? 0 : Math.Clamp(x, 0, 1);

    public static double OnePole(double state, double input, double cutoff, double sampleRate) =>
        state + (1 - Math.Exp(-TwoPi * cutoff / sampleRate)) * (input - state);
}

// Pásmová priepusť s nulou pri 0 Hz: stred frequency a šírka pásma bandwidth v Hz, póly v r = exp(−π·bw/fs).
internal struct Resonator
{
    private readonly double _feedback;
    private readonly double _damping;
    private readonly double _gain;
    private double _y1;
    private double _y2;

    public Resonator(double frequency, double bandwidth, double sampleRate)
    {
        double r = Math.Exp(-Math.PI * bandwidth / sampleRate);
        _feedback = 2 * r * Math.Cos(AudioMath.TwoPi * frequency / sampleRate);
        _damping = r * r;
        _gain = (1 - r * r) / 2;
    }

    // Vstup je už rozdiel dvoch vzoriek.
    public double Step(double input)
    {
        double y = _feedback * _y1 - _damping * _y2 + _gain * input;
        _y2 = _y1;
        _y1 = y;
        return y;
    }
}

// Xorshift32: rovnaké semienko dáva vždy rovnaký šum. Nulový stav by zastavil generátor.
internal struct XorshiftNoise
{
    private uint _state;

    public XorshiftNoise(uint seed)
    {
        _state = seed == 0 ? 1 : seed;
    }

    // Rovnomerné číslo v intervale −1 až 1.
    public double Next()
    {
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return _state * (2.0 / 4294967296.0) - 1.0;
    }
}
