using Xunit.Abstractions;

namespace Kontraband.Physics.Tests;

public sealed class SuspensionTests
{
    private const double Dt = TestCar.Dt;
    private const double G = 9.81;
    private readonly ITestOutputHelper _out;

    public SuspensionTests(ITestOutputHelper output)
    {
        _out = output;
    }

    [Fact]
    public void Bump_50kmh_PeakAcceleration()
    {
        double peak = BumpPeakG(50);

        _out.WriteLine($"hrboľ 10 cm / 1 m pri 50 km/h: špička {peak:F2} g");
        Assert.InRange(peak, 0.0, 3.2);
    }

    [Fact]
    public void Bump_30kmh_PeakAcceleration()
    {
        double peak = BumpPeakG(30);

        _out.WriteLine($"hrboľ 10 cm / 1 m pri 30 km/h: špička {peak:F2} g");
        Assert.InRange(peak, 0.0, 2.5);
    }

    [Fact]
    public void Drop_Settles()
    {
        var v = TestCar.Create();
        double y0 = v.Position.Y;
        v.Position = new Vec3(v.Position.X, y0 + 0.10, v.Position.Z);

        double lastOutside = 0;
        TestCar.Run(v, 4.0, (veh, t) =>
        {
            if (Math.Abs(veh.Position.Y - y0) > 0.005)
                lastOutside = t;
            return false;
        });

        _out.WriteLine($"pád z 10 cm: ustálenie do 5 mm za {lastOutside:F2} s");
        Assert.InRange(lastOutside, 0.0, 1.4);
    }

    [Fact]
    public void Stop_ReleaseReturnsLessThanItTook()
    {
        // Gumový doraz pri uvoľnení stráca energiu: s aktuálnymi číslami tvrdý dopad z 1 m vyskočí aspoň o 2 cm nižšie než bez tejto stráty.
        double withoutLoss = LandingRebound(("susp.stopReboundRatio", 1.0));
        double withLoss = LandingRebound();

        _out.WriteLine($"odraz ťažiska po páde z 1 m: bez straty pri návrate {withoutLoss:F3} m, aktuálne {withLoss:F3} m");
        Assert.True(withoutLoss - withLoss >= 0.02, $"rozdiel odrazu {withoutLoss - withLoss:F3} m je menší než 0.02 m");
    }

    [Fact]
    public void Braking_Dive_InBand()
    {
        double dive = BrakingDive(reverse: false, zeroed: false);

        _out.WriteLine($"brzdenie 0,55 zo 60 km/h: predklon {-dive:F2}°");
        Assert.InRange(-dive, 2.2, 2.8);
    }

    [Fact]
    public void Braking_Reverse_MirrorsDive()
    {
        // Samotný predklon nie je symetrický ani pred zmenou (HEAD: vpred 3.58°, pri cúvaní 2.70°), preto sa porovnáva úľava od geometrie.
        // Kladná úľava znamená menší predklon (vpred) alebo menší zdvih nosa (pri cúvaní); ak by sa znamienko sily pri cúvaní neotočilo, bola by záporná.
        double reliefForward = BrakingDive(reverse: false, zeroed: false) - BrakingDive(reverse: false, zeroed: true);
        double reliefReverse = BrakingDive(reverse: true, zeroed: true) - BrakingDive(reverse: true, zeroed: false);

        _out.WriteLine($"úľava od geometrie: vpred {reliefForward:F2}°, pri cúvaní {reliefReverse:F2}°");
        Assert.True(reliefForward > 0.5, $"vpred geometria nezmenšila predklon: úľava {reliefForward:F2}°");
        Assert.True(reliefReverse > 0.5, $"pri cúvaní geometria nezmenšila zdvih nosa: úľava {reliefReverse:F2}°");
        Assert.InRange(Math.Abs(reliefForward - reliefReverse), 0.0, 0.1);
    }

    [Fact]
    public void RampAndAntiDiveZero_MatchPrevious()
    {
        // Referencia: hodnoty z HEAD pred zmenou fyziky (bez nábehu dorazu a bez protiklopnej sily), tolerancia 1e-9.
        var bump = BumpRun(zeroed: true);
        var braking = BrakingRun(zeroed: true, out double dive);

        CompareWithReference("hrboľ", bump, BumpReference);
        CompareWithReference("brzdenie", Append(braking, dive), BrakingReference);
    }

    [Fact]
    public void Slope20_Handbrake_Holds()
    {
        var v = new Vehicle(TestCar.Load(), new PlaneGround(slope: 0.2));
        v.PlaceOnGround(0, 0, 0);
        v.Inputs.Handbrake = 1;
        TestCar.Run(v, 3.0);

        var start = v.Position;
        double maxDisplacement = 0;
        TestCar.Run(v, 60.0, (veh, _) =>
        {
            maxDisplacement = Math.Max(maxDisplacement, (veh.Position - start).Length);
            return false;
        });

        _out.WriteLine($"svah 20 %, ručná brzda, 60 s: najväčší posun {maxDisplacement * 1000:F2} mm");
        Assert.InRange(maxDisplacement, 0.0, 0.010);
    }

    [Fact]
    public void AbsBraking_ForceStepBounded()
    {
        var v = TestCar.Create(overrides: ("abs.enabled", 1.0));
        v.SetForwardSpeed(100 / 3.6, 0);
        var previous = new double[4];
        double largestStep = 0;

        TestCar.Run(v, 30.0, (veh, t) =>
        {
            // Nožná brzda sa pridáva za 0,2 s, aby sa zmena pri nábehu nepripisovala ABS.
            veh.Inputs.Brake = Math.Min(1.0, t / 0.2);
            bool absActive = veh.ForwardSpeed > 3 && t > 0.2;
            for (int i = 0; i < 4; i++)
            {
                double force = veh.SpringForce(i);
                if (absActive)
                    largestStep = Math.Max(largestStep, Math.Abs(force - previous[i]));
                previous[i] = force;
            }
            return Math.Abs(veh.ForwardSpeed) < 0.1;
        });

        _out.WriteLine($"ABS: najväčšia zmena sily pruženia za 1 ms {largestStep:F1} N");
        Assert.InRange(largestStep, 0.0, 400.0);
    }

    // Špička zrýchlenia karosérie v g cez kosínusový hrboľ; meranie od 0,05 s, ako v pláne.
    private double BumpPeakG(double kmh)
    {
        var v = TestCar.Create(new Bump(0.10, 1.0));
        v.SetForwardSpeed(kmh / 3.6, 2);
        double throttle = 0;
        double previousVy = 0;
        double peak = 0;
        TestCar.Run(v, 20 / (kmh / 3.6), (veh, t) =>
        {
            TestSoilDrive.Hold(veh, kmh / 3.6, ref throttle, 2);
            double vy = veh.LinearVelocity.Y;
            double g = Math.Abs(vy - previousVy) / Dt / G;
            previousVy = vy;
            if (t > 0.05)
                peak = Math.Max(peak, g);
            return false;
        });
        return peak;
    }

    // Najvyššia poloha ťažiska po dopade z 1 m nad statickú výšku 0.53 m (ako HardLanding_DoesNotBounceHigh).
    private static double LandingRebound(params (string Key, double Value)[] overrides)
    {
        const double staticCgHeight = 0.53;
        var v = new Vehicle(TestCar.Load(overrides), new PlaneGround());
        v.PlaceOnGround(0, 0, 0);
        v.Position = new Vec3(v.Position.X, v.Position.Y + 1, v.Position.Z);

        bool loaded = false;
        double highest = double.NegativeInfinity;
        TestCar.Run(v, 3.0, (veh, _) =>
        {
            if (!loaded && Enumerable.Range(0, 4).All(k => veh.GetWheel(k).NormalForce > 0))
                loaded = true;
            if (loaded)
                highest = Math.Max(highest, veh.Position.Y);
            return false;
        });
        return highest - staticCgHeight;
    }

    // Predklon pri brzdení zo 60 km/h voči statickej polohe (záporný = nos dole); pri cúvaní zdvih nosa (kladný).
    // zeroed: protiklopná geometria a doraz bez nábehu vypnuté, ako v HEAD.
    private static double BrakingDive(bool reverse, bool zeroed)
    {
        var v = TestCar.Create(overrides: ZeroOverrides(zeroed));
        double staticPitch = PitchOf(v);
        v.SetForwardSpeed(reverse ? -60 / 3.6 : 60 / 3.6, reverse ? -1 : 3);
        TestCar.Run(v, 0.5);

        double dive = 0;
        TestCar.Run(v, 1.2, (veh, _) =>
        {
            veh.Inputs.TargetGear = 0;
            veh.Inputs.Brake = 0.55;
            double change = PitchOf(veh) - staticPitch;
            dive = reverse ? Math.Max(dive, change) : Math.Min(dive, change);
            return false;
        });
        return dive;
    }

    private static double PitchOf(Vehicle v)
    {
        var forward = v.Orientation.Rotate(new Vec3(0, 0, -1));
        return Math.Asin(Math.Clamp(forward.Y, -1, 1)) * 180 / Math.PI;
    }

    // Stav karosérie a kolies na konci behu: pozícia, rýchlosť, predklon, pre každé koleso sila, pozdĺžna sila a zdvih.
    private static double[] Snapshot(Vehicle v)
    {
        var p = v.Position;
        var vel = v.LinearVelocity;
        var values = new List<double> { p.X, p.Y, p.Z, vel.X, vel.Y, vel.Z, PitchOf(v) };
        for (int i = 0; i < 4; i++)
        {
            var w = v.GetWheel(i);
            values.Add(w.NormalForce);
            values.Add(w.LongitudinalForce);
            values.Add(w.SuspensionTravel);
        }
        return values.ToArray();
    }

    private static double[] Append(double[] values, double extra) => [.. values, extra];

    private static double[] BumpRun(bool zeroed)
    {
        var v = TestCar.Create(new Bump(0.10, 1.0), 0, ZeroOverrides(zeroed));
        v.SetForwardSpeed(50 / 3.6, 2);
        double throttle = 0;
        TestCar.Run(v, 1.5, (veh, _) =>
        {
            TestSoilDrive.Hold(veh, 50 / 3.6, ref throttle, 2);
            return false;
        });
        return Snapshot(v);
    }

    private static double[] BrakingRun(bool zeroed, out double dive)
    {
        var v = TestCar.Create(overrides: ZeroOverrides(zeroed));
        double staticPitch = PitchOf(v);
        v.SetForwardSpeed(60 / 3.6, 3);
        TestCar.Run(v, 0.5);

        double lowest = 0;
        TestCar.Run(v, 1.2, (veh, _) =>
        {
            veh.Inputs.TargetGear = 0;
            veh.Inputs.Brake = 0.55;
            lowest = Math.Min(lowest, PitchOf(veh) - staticPitch);
            return false;
        });
        dive = lowest;
        return Snapshot(v);
    }

    private static (string Key, double Value)[] ZeroOverrides(bool zeroed) =>
        zeroed
            ? [("susp.stopDampingRamp", 0.0), ("susp.antiDiveFront", 0.0), ("susp.antiLiftRear", 0.0), ("susp.stopReboundRatio", 1.0)]
            : [];

    private static void CompareWithReference(string name, double[] actual, double[] expected)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.True(Math.Abs(actual[i] - expected[i]) <= 1e-9, $"{name}: hodnota {i} je {actual[i]:R}, očakávaná {expected[i]:R}");
        }
    }

    // Kosínusový hrboľ výšky h a dĺžky len; začína 8 m pred štartom auta, auto ide smerom −Z.
    private sealed class Bump(double height, double length) : IGround
    {
        public GroundSample Sample(double x, double z)
        {
            double s = -z - 8;
            if (s < 0 || s > length)
                return new GroundSample(0, new Vec3(0, 1, 0), 1.0);

            double y = height * 0.5 * (1 - Math.Cos(2 * Math.PI * s / length));
            double slope = height * 0.5 * Math.Sin(2 * Math.PI * s / length) * 2 * Math.PI / length;
            var normal = new Vec3(0, 1, slope);
            return new GroundSample(y, normal * (1 / normal.Length), 1.0);
        }
    }

    private static readonly double[] BumpReference =
    [
        -1.8956688959370524E-18, 0.5347160549211089, -20.85886267709282,
        -6.324213009683755E-18, 0.015956335620439608, -13.815306007719496,
        -0.34850611344977095,
        3062.081267944166, -233.2313285151149, 0.0013130343190850063,
        3062.081267944166, -233.2313285151149, 0.0013130343190850071,
        1878.4410261297971, -19.94226360646328, -0.012525708663353587,
        1878.4410261297971, -19.942263606463275, -0.012525708663353589,
    ];

    private static readonly double[] BrakingReference =
    [
        -9.876214024046806E-19, 0.5254973647594516, -22.41750213032368,
        3.678800966065173E-18, -0.006571363959238075, -7.159979330743156,
        -2.7936890812868636,
        4068.1728241837204, -3265.731815898474, 0.047173820429507456,
        4068.1728241837204, -3265.731815898472, 0.047173820429507456,
        1154.234007496431, -796.1838591512881, -0.06313360081607425,
        1154.2340074964313, -796.1838591512852, -0.06313360081607425,
        -3.582112996204994,
    ];
}
