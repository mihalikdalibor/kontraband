namespace Kontraband.Physics;

// Rozmery kolesa pre styk so zemou: polomer, šírka, výška stredu nad najnižším bodom (support) a zvislá tuhosť pneumatiky.
internal readonly record struct WheelShape(double Radius, double Width, double Support, double Stiffness);

// Výsledok styku kolesa s mäkkou zemou.
internal struct SoilContact
{
    public bool Touching;
    public Vec3 Normal;
    public double Fz;
    public double PenEff;
    public double ShearX;
    public double ShearY;
    public double SoilShare;
    public double Length;
    public double Sinkage;
    public double MeanPressure;
    public double ShearK;

    // Priemerné trenie povrchu pod kolesom (násobok trenia pneumatiky) a podiel zvislej sily, ktorý nesú prekážky (0 až 1).
    public double FrictionScale;
    public double RigidShare;
}

// Prekážky pri kolese: pole a indexy, ktoré Vehicle našlo raz na koleso a krok (Start je poloha v poli Indices).
internal readonly record struct NearObstacles(ObstacleField? Field, int[]? Indices, int Start, int Count);

// Styk kolesa s mäkkou zemou: guma je rad stĺpikov s tlakom κ·√e, pod nimi je zem s únosnosťou podľa Bekkera.
internal static partial class WheelSoil
{
    // Vzoriek pozdĺž dráhy kolesa na každú stranu od stredu a ich rozostup (m).
    private const int SamplesPerSide = 5;
    private const double SampleSpacing = 0.055;

    // Pri prekážke je 8 stĺpikov na stranu (rozostup 3,4 cm) namiesto 5 (5,5 cm), s rovnakým dosahom FootprintHalfLength: dosah musí ostať,
    // lebo kmeň vyšší než 19 cm sa gumy dotkne až 0,27 m od stredu. Viac stĺpikov by krok predražilo nad 0,5 ms na krok sveta.
    private const int FineSamplesPerSide = 8;
    private const double FineSpacing = FootprintHalfLength / FineSamplesPerSide;

    // Polovica dĺžky odtlačku pozdĺž dráhy kolesa (m): najvzdialenejšie stĺpiky od stredu.
    internal const double FootprintHalfLength = SamplesPerSide * SampleSpacing;

    // Počet pásov po šírke kolesa.
    private const int StripCount = 3;

    // Najväčšie stlačenie stĺpika, s ktorým sa ešte počíta (m).
    private const double MaxCompression = 0.4;

    // Rýchlosť (m/s), od ktorej výbeh kolesa celkom sleduje dno stopy.
    private const double TrailSpeed = 0.5;

    // Počet polení pri hľadaní hranice povrchov v stĺpiku: presnosť 1/64 rozmeru stĺpika.
    private const int CrossingHalvings = 6;

    // Šírka pásma okolo zlomu (podiel šmyku gumy), v ktorom sa podiel zeme na šmyku mení plynulo z 1 na 0.
    private const double SoilBand = 0.1;

    private const int SeriesIterations = 12;
    private const double SeriesTolerance = 1e-5;

    // Pevný stĺpik na prekážke (m): tlak rastie ako stlačenie / √(stlačenie + RigidOnset), takže tesne po dotyku nepreskočí
    // (čistá odmocnina má v nule nekonečnú tuhosť) a od niekoľkých centimetrov je rovnaký ako odmocnina.
    private const double RigidOnset = 0.005;

    // Sila na prekážke sa nakloní od zvislice najviac na tangens 60°; od tangensu 45° sa sklon plynulo zmenšuje (tanh),
    // takže pri prechode cez hranicu sila neskočí.
    private const double TiltKneeTan = 1.0;
    private const double TiltLimitTan = 1.7320508075688772;

    // Smer kolesa vo vodorovnej rovine; auto na nose alebo na streche dostane smer −Z.
    public static Vec3 Horizontal(Vec3 direction)
    {
        double length = Math.Sqrt(direction.X * direction.X + direction.Z * direction.Z);
        return length > 1e-6 ? new Vec3(direction.X / length, 0, direction.Z / length) : new Vec3(0, 0, -1);
    }

    // Guma a zem sú za sebou: e + x = delta (e ugnutie gumy, x stlačenie zeme), κ·√e = Y(compaction + x)·rate.
    // Vráti stlačenie zeme sunk a tlak pressure.
    public static void Series(in SoilState soil, double kappa, double delta, double compaction, double depth, double kneading, double rateFactor, out double sunk, out double pressure)
    {
        double yield0 = soil.Yield(compaction, depth, kneading) * rateFactor;
        double tyrePressure = kappa * Math.Sqrt(delta);
        if (tyrePressure <= yield0)
        {
            sunk = 0;
            pressure = tyrePressure;
            return;
        }

        double low = 0;
        double high = delta;
        sunk = delta * 0.5;
        pressure = 0;
        for (int iteration = 0; iteration < SeriesIterations; iteration++)
        {
            double yield = soil.Yield(compaction + sunk, depth + sunk, kneading) * rateFactor;
            double tyre = kappa * Math.Sqrt(delta - sunk);
            if (tyre > yield)
            {
                low = sunk;
            }
            else
            {
                high = sunk;
            }

            // Nový odhad z e = (y / κ)², ak padne do intervalu, inak polovica.
            double guess = delta - (yield / kappa) * (yield / kappa);
            sunk = guess > low && guess < high ? guess : 0.5 * (low + high);
            pressure = yield;
            if (high - low < SeriesTolerance)
            {
                break;
            }
        }
    }

    // Spevnenie zeme pri rýchlom stláčaní (rate v m/s).
    public static double RateFactor(in SoilState soil, double rate) =>
        1 + soil.RateGain * Math.Log(1 + Math.Max(0, rate) / soil.RateRef);

    // Sily pod kolesom. Pevná časť stĺpika sa nestláča a šmýka sa podľa trenia pneumatiky o povrch.
    // Bez zeme (hasSoil false, soil je prázdny) je celý styk pevný: používa sa na pevnom povrchu pri prekážke.
    public static SoilContact Solve(DeformableGround ground, in SoilState soil, in WheelShape wheel, Vec3 hub, Vec3 forward, Vec3 axle, Vec3 hubVelocity, double tyreFriction, in NearObstacles near = default, bool hasSoil = true)
    {
        var contact = new SoilContact { Normal = Vec3.Up, ShearK = soil.ShearK };
        var along = Horizontal(forward);
        double speed = hubVelocity.Dot(along);
        // Pri prekážke sa stĺpiky zahustia: úzky kmeň či kameň by hrubá mriežka nesla jedným radom stĺpikov
        // a sila by pri nábehu a zjazde skákala po celých stĺpikoch.
        bool fine = near.Count > 0;
        int perSide = fine ? FineSamplesPerSide : SamplesPerSide;
        double spacing = fine ? FineSpacing : SampleSpacing;
        var patch = new Patch(
            ground,
            soil,
            wheel,
            hub,
            along,
            new Vec3(-along.Z, 0, along.X),
            axle.Y,
            Kappa(wheel),
            speed,
            hubVelocity.Y,
            Math.Clamp(Math.Abs(speed) / TrailSpeed, 0, 1),
            speed >= 0 ? 1 : -1,
            spacing * wheel.Width / StripCount,
            wheel.Width / StripCount / 2,
            tyreFriction,
            near,
            hasSoil,
            perSide,
            spacing);

        var sums = new Sums();
        for (int strip = -StripCount / 2; strip <= StripCount / 2; strip++)
        {
            SolveStrip(in patch, strip, ref contact, ref sums);
        }

        if (sums.Up < 1)
        {
            // Koleso sa zeme nedotýka, takže sa ani nezaborilo.
            contact.Sinkage = 0;
            return contact;
        }

        var force = new Vec3(0, sums.Up, 0) + along * sums.Along + patch.Side * sums.Side;
        if (sums.RigidUp > 0)
        {
            contact.RigidShare = sums.RigidUp / sums.Up;
            force = LimitTilt(force, contact.RigidShare);
        }

        contact.Touching = true;
        contact.Fz = force.Length;
        contact.Normal = force / contact.Fz;
        contact.PenEff = contact.Fz / wheel.Stiffness;
        contact.ShearX = sums.Shear;
        contact.ShearY = sums.Shear;
        contact.SoilShare = sums.Shear > 0 ? sums.SoilShear / sums.Shear : 0;
        contact.Length = Math.Max(1, sums.CentreColumns) * patch.Spacing;
        contact.MeanPressure = sums.Up / Math.Max(sums.Area, 1e-6);
        contact.FrictionScale = tyreFriction > 0 ? sums.Shear / (tyreFriction * sums.Up) : 1;
        return contact;
    }

    // Sila na prekážke môže mať takmer vodorovný smer (koleso pri stene) a vtedy by sa smer kolesa v rovine styku
    // (InGroundPlane) skokom preklopil. Vodorovná zložka sa preto plynulo orezáva tak, aby sklon sily neprekročil 60° od zvislice,
    // zvislá zložka ostáva, takže orezanie nepridá nosnú silu. Podiel prekážok na sile (weight) orezanie prelína s pôvodnou silou,
    // aby sa pri prvom dotyku s prekážkou nič nezmenilo skokom.
    internal static Vec3 LimitTilt(Vec3 force, double weight)
    {
        double horizontal = Math.Sqrt(force.X * force.X + force.Z * force.Z);
        double tan = horizontal / force.Y;
        if (!(tan > TiltKneeTan))
        {
            return force;
        }

        double span = TiltLimitTan - TiltKneeTan;
        double limited = TiltKneeTan + span * Math.Tanh((tan - TiltKneeTan) / span);
        double target = tan + (limited - tan) * weight;
        double scale = target / tan;
        return new Vec3(force.X * scale, force.Y, force.Z * scale);
    }

    // Tlak stĺpika na jednotku plochy styku je κ·√e, súčet na rovine dáva presne lineárnu tuhosť pneumatiky.
    private static double Kappa(in WheelShape wheel) =>
        wheel.Stiffness / (wheel.Width * Math.Sqrt(2 * wheel.Radius) * Math.PI / 2);

    // Jeden pás kolesa po šírke: stĺpiky od nábehu k výbehu, aby výbeh poznal výšku dna pod nábojom.
    private static void SolveStrip(in Patch p, int strip, ref SoilContact contact, ref Sums sums)
    {
        double offset = strip * p.Wheel.Width / StripCount;
        double centreY = p.Hub.Y - p.Wheel.Support + offset * p.LateralTilt;
        double bottom = double.NaN;
        for (int q = 0; q <= 2 * p.PerSide; q++)
        {
            double s = (p.PerSide - q) * p.Spacing * p.Direction;
            double root = Math.Sqrt(p.Wheel.Radius * p.Wheel.Radius - s * s);
            double columnY = centreY + p.Wheel.Radius - root;
            var column = ReadColumn(in p, p.Hub.X + p.Along.X * s + p.Side.X * offset, p.Hub.Z + p.Along.Z * s + p.Side.Z * offset);
            double delta = column.Height - columnY;
            // Za vrchom prekážky by koleso podľa dna stopy prepadlo, preto sa pevný stĺpik prekážky neorezáva.
            if (q > p.PerSide && !double.IsNaN(bottom) && !column.Rigid)
            {
                double bottomDelta = Math.Min(column.Height, bottom) - columnY;
                delta += (bottomDelta - delta) * p.Trail;
            }

            double sunk = 0;
            if (delta > 0)
            {
                sunk = AddColumn(in p, in column, s / root, delta, ref sums);
                if (strip == 0)
                {
                    sums.CentreColumns++;
                }
            }

            if (q == p.PerSide)
            {
                bottom = delta > 0 ? column.Height - sunk : Math.Min(column.Height, columnY);
                if (strip == 0)
                {
                    contact.Sinkage = column.Rigid ? 0 : Math.Max(0, column.Base.Height - Math.Min(bottom, column.Base.Height));
                }
            }
        }
    }

    // Zem pod stĺpikom, ktorý zastupuje plochu SampleSpacing pozdĺž kolesa a Width / StripCount naprieč. Keď plochou prechádza hranica
    // z mäkkej zeme na pevnú, zistí sa podiel mäkkej časti, aby sa sily pri prechode menili plynulo a nie po celých stĺpikoch či pásoch.
    // Rozhoduje smer, v ktorom sa povrch na koncoch plochy líši (najprv pozdĺž kolesa); líši sa v oboch, berie sa priemer podielov.
    private static Column ReadColumn(in Patch p, double x, double z)
    {
        var column = ReadGroundColumn(in p, x, z);
        return p.Near.Count > 0 ? WithObstacle(in p, in column, x, z) : column;
    }

    // Vrch prekážky nad zemou stĺpika urobí zo stĺpika pevný: bez mäkkej časti, s trením prekážky a jej sklonom.
    // Z viacerých prekážok vyhrá najvyšší vrch.
    private static Column WithObstacle(in Patch p, in Column column, double x, double z)
    {
        double top = column.Height;
        double friction = 0;
        var near = p.Near;
        for (int k = 0; k < near.Count; k++)
        {
            if (near.Field!.TopAt(near.Indices![near.Start + k], x, z, column.Height, out double candidate, out double candidateFriction) && candidate > top)
            {
                top = candidate;
                friction = candidateFriction;
            }
        }

        if (!(top > column.Height))
        {
            return column;
        }

        // Sklon vrchu naprieč pásom: rozdiel výšok na okrajoch pásu (zem alebo prekážka) delený šírkou pásu.
        double ex = p.Side.X * p.HalfStrip;
        double ez = p.Side.Z * p.HalfStrip;
        double slope = (SurfaceTop(in p, x + ex, z + ez) - SurfaceTop(in p, x - ex, z - ez)) / (2 * p.HalfStrip);

        // Sklon vrchu pozdĺž kolesa: rozdiel výšok na koncoch plochy stĺpika delený jej dĺžkou.
        double ax = p.Along.X * (p.Spacing / 2);
        double az = p.Along.Z * (p.Spacing / 2);
        double along = (SurfaceTop(in p, x + ax, z + az) - SurfaceTop(in p, x - ax, z - az)) / p.Spacing;

        // Stlačenie gumy sa meria kolmo na povrch prekážky, nie zvisle: na strmom nábehu (kmeň má tesne pri obryse takmer
        // zvislú stenu) by zvislý prienik rástol niekoľkonásobne rýchlejšie než skutočný a sila by pri dotyku skákala.
        double cosine = 1 / Math.Sqrt(1 + slope * slope + along * along);
        return column with
        {
            Height = top,
            SoftFraction = 0,
            HardFriction = friction,
            Rigid = true,
            ObstacleSlope = slope,
            ObstacleCosine = cosine,
        };
    }

    // Výška zeme (so zmenou od kolesa) alebo vrch prekážky v bode, podľa toho, čo je vyššie.
    private static double SurfaceTop(in Patch p, double x, double z)
    {
        double height = p.Ground.BaseHeight(x, z) + p.Ground.DeltaAt(x, z);
        double top = height;
        var near = p.Near;
        for (int k = 0; k < near.Count; k++)
        {
            if (near.Field!.TopAt(near.Indices![near.Start + k], x, z, height, out double candidate, out _) && candidate > top)
            {
                top = candidate;
            }
        }

        return top;
    }

    private static Column ReadGroundColumn(in Patch p, double x, double z)
    {
        var ground = p.Ground;
        double dx = p.Along.X * (p.Spacing / 2);
        double dz = p.Along.Z * (p.Spacing / 2);
        double sx = p.Side.X * p.HalfStrip;
        double sz = p.Side.Z * p.HalfStrip;
        // Bez zeme (pevný povrch pri prekážke) je každý stĺpik pevný, aj keď sa okraj odtlačku dotkne mäkkého povrchu.
        bool hasSoil = p.HasSoil;
        bool firstSoft = hasSoil && ground.IsSoft(x - dx, z - dz);
        bool lastSoft = hasSoil && ground.IsSoft(x + dx, z + dz);
        bool leftSoft = hasSoil && ground.IsSoft(x - sx, z - sz);
        bool rightSoft = hasSoil && ground.IsSoft(x + sx, z + sz);
        var baseSample = ground.BaseSample(x, z);
        ground.SampleCell(x, z, out double dh, out double compaction, out double kneading, out double slopeX, out double slopeZ);
        double height = baseSample.Height + dh;
        bool alongMixed = firstSoft != lastSoft;
        bool acrossMixed = leftSoft != rightSoft;
        if (!alongMixed && !acrossMixed)
        {
            return new Column(baseSample, height, firstSoft ? 1 : 0, baseSample.FrictionScale, dh, compaction, kneading, slopeX, slopeZ);
        }

        // Smer (polovica rozmeru plochy), z ktorého sa berú konce so zemou: pozdĺž kolesa, ak sa tam povrch líši, inak naprieč.
        double ux = alongMixed ? dx : sx;
        double uz = alongMixed ? dz : sz;
        bool firstEndSoft = alongMixed ? firstSoft : leftSoft;
        double fraction = SoftFraction(ground, x, z, ux, uz, firstEndSoft);
        if (alongMixed && acrossMixed)
        {
            fraction = 0.5 * (fraction + SoftFraction(ground, x, z, sx, sz, leftSoft));
        }

        double hardFriction = baseSample.FrictionScale;
        if (ground.IsSoft(x, z))
        {
            // Pevná časť má trenie svojho povrchu, nie povrchu v strede stĺpika.
            double hardSign = firstEndSoft ? 1 : -1;
            hardFriction = ground.BaseSample(x + ux * hardSign, z + uz * hardSign).FrictionScale;
        }
        else
        {
            // Stred leží na pevnom povrchu: pevnosť zeme sa berie z mäkkého konca.
            double softSign = firstEndSoft ? -1 : 1;
            ground.SampleCell(x + ux * softSign, z + uz * softSign, out dh, out compaction, out kneading, out slopeX, out slopeZ);
        }

        return new Column(baseSample, height, fraction, hardFriction, dh, compaction, kneading, slopeX, slopeZ);
    }

    // Podiel mäkkej časti úseku (x ± dx, z ± dz): hranicu povrchov nájde polením.
    private static double SoftFraction(DeformableGround ground, double x, double z, double dx, double dz, bool firstSoft)
    {
        double low = 0;
        double high = 1;
        for (int halving = 0; halving < CrossingHalvings; halving++)
        {
            double mid = 0.5 * (low + high);
            double along = 2 * mid - 1;
            if (ground.IsSoft(x + dx * along, z + dz * along) == firstSoft)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }

        double crossing = 0.5 * (low + high);
        return firstSoft ? crossing : 1 - crossing;
    }

    // Prispevok jedného stĺpika k silám a šmyku; vráti stlačenie zeme pod ním (0 na pevnom povrchu).
    // Stĺpik na hranici povrchov sa počíta zvlášť pre mäkkú a pevnú časť a zmieša podľa podielu mäkkej.
    private static double AddColumn(in Patch p, in Column column, double tan, double delta, ref Sums sums)
    {
        double fraction = column.SoftFraction;
        double compression = Math.Min(delta, MaxCompression);
        if (column.Rigid)
        {
            compression *= column.ObstacleCosine;
        }

        double sunk = 0;
        double softPressure = 0;
        double softStress = 0;
        double soilWeight = 0;
        if (fraction > 0)
        {
            double rate = p.Speed * tan - p.ClimbSpeed;
            Series(p.Soil, p.Kappa, compression, column.Compaction, -column.Dh, column.Kneading, RateFactor(p.Soil, rate), out sunk, out softPressure);
            softStress = SoftStress(p, column, softPressure, out soilWeight);
        }

        double hardPressure = 0;
        double hardStress = 0;
        if (fraction < 1)
        {
            hardPressure = column.Rigid ? p.Kappa * compression / Math.Sqrt(compression + RigidOnset) : p.Kappa * Math.Sqrt(compression);
            hardStress = p.TyreFriction * column.HardFriction * hardPressure;
        }

        double pressure = Mix(fraction, softPressure, hardPressure);
        double force = pressure * p.ColumnArea;
        sums.Up += force;
        sums.Along -= force * tan;
        var normal = column.Base.Normal;
        if (column.Rigid)
        {
            // Pevná prekážka má vlastný sklon vrchu, nie sklon zeme pod ňou. Sklon sa neorezáva: sila stĺpika má smer normály povrchu,
            // a keď sa orezá iba jej bočná zložka, na strmej strane pňa už nie je kolmá na povrch a bokom pridáva kolesu energiu.
            sums.RigidUp += force;
            sums.Side -= force * column.ObstacleSlope;
        }
        else if (fraction > 0 && fraction < 1)
        {
            // Sklon zmeny výšky (koľaj) patrí iba mäkkej časti, pevná časť má sklon pôvodného povrchu.
            double hardSlope = -normal.X / normal.Y * p.Side.X - normal.Z / normal.Y * p.Side.Z;
            double softSlope = hardSlope + column.SlopeX * p.Side.X + column.SlopeZ * p.Side.Z;
            sums.Side -= p.ColumnArea * (fraction * softPressure * Math.Clamp(softSlope, -1, 1) + (1 - fraction) * hardPressure * Math.Clamp(hardSlope, -1, 1));
        }
        else
        {
            // Úplne pevný stĺpik má iba sklon pôvodného povrchu; sklon koľaje (SlopeX, SlopeZ) patrí mäkkému susedovi.
            double slopeX = fraction >= 1 ? column.SlopeX : 0;
            double slopeZ = fraction >= 1 ? column.SlopeZ : 0;
            double sideSlope = (-normal.X / normal.Y + slopeX) * p.Side.X + (-normal.Z / normal.Y + slopeZ) * p.Side.Z;
            sums.Side -= force * Math.Clamp(sideSlope, -1, 1);
        }

        sums.Area += p.ColumnArea;

        sums.Shear += Mix(fraction, softStress, hardStress) * p.ColumnArea;
        sums.SoilShear += fraction * softStress * soilWeight * p.ColumnArea;

        return fraction * sunk;
    }

    // Šmyk stĺpika na mäkkej zemi je menší z odporu zeme a trenia gumy. soilWeight je podiel zeme na šmyku: 1, keď rozhoduje zem,
    // 0, keď guma, a v pásme okolo zlomu plynulo, aby sa podiel zeme nemenil skokom, keď stĺpik prejde zlom.
    private static double SoftStress(in Patch p, in Column column, double pressure, out double soilWeight)
    {
        double rubberStress = p.TyreFriction * p.Soil.Rubber * pressure;
        double cohesion = (p.Soil.C + p.Soil.TurfC * (1 - column.Kneading)) * (1 - (1 - p.Soil.Remould) * column.Kneading);
        double soilStress = cohesion + pressure * p.Soil.TanPhi;
        soilWeight = rubberStress > 0 ? Math.Clamp((1 + SoilBand - soilStress / rubberStress) / (2 * SoilBand), 0, 1) : 0;
        return Math.Min(soilStress, rubberStress);
    }

    // Úplne mäkký alebo úplne pevný stĺpik ostáva bez zmeny, zmiešaný sa váži podielom mäkkej časti.
    private static double Mix(double fraction, double soft, double hard) =>
        fraction >= 1 ? soft : fraction <= 0 ? hard : fraction * soft + (1 - fraction) * hard;

    // Všetko, čo sa počas jedného výpočtu styku nemení.
    private readonly record struct Patch(
        DeformableGround Ground,
        SoilState Soil,
        WheelShape Wheel,
        Vec3 Hub,
        Vec3 Along,
        Vec3 Side,
        double LateralTilt,
        double Kappa,
        double Speed,
        double ClimbSpeed,
        double Trail,
        double Direction,
        double ColumnArea,
        double HalfStrip,
        double TyreFriction,
        NearObstacles Near,
        bool HasSoil,
        int PerSide,
        double Spacing);

    // Zem a povrch v mieste jedného stĺpika: podiel mäkkej časti (0 až 1), trenie pevnej časti a vlastnosti mäkkej zeme.
    // Rigid je stĺpik na prekážke (Height je jej vrch), ObstacleSlope sklon jej vrchu naprieč pásom a ObstacleCosine
    // kosínus sklonu vrchu (1 na rovine), ktorým sa násobí zvislé stlačenie gumy.
    private readonly record struct Column(
        GroundSample Base,
        double Height,
        double SoftFraction,
        double HardFriction,
        double Dh,
        double Compaction,
        double Kneading,
        double SlopeX,
        double SlopeZ,
        bool Rigid = false,
        double ObstacleSlope = 0,
        double ObstacleCosine = 1);

    private struct Sums
    {
        public double Up;
        public double Along;
        public double Side;
        public double Shear;
        public double SoilShear;
        public double Area;
        public double RigidUp;
        public int CentreColumns;
    }
}
