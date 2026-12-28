using System;
using System.Collections.Generic;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Strom v lese: stred na zemi (x, z), polomer kmeňa a výška v metroch.
public readonly record struct TreeSpot(double X, double Z, double Radius, double Height);

// Blatový úsek na lesnej ceste: stred v z, dĺžka pozdĺž cesty, vlhkosť a hĺbka jamy v metroch.
public readonly record struct MudHole(double Z, double Length, double Moisture, double Depth);

// Mokraď mimo cesty: stred (x, z) a polomer v metroch. V strede je vlhkosť 0.82, k okraju klesá na vlhkosť lesnej pôdy.
public readonly record struct Wetland(double X, double Z, double Radius);

// Zmes povrchov na jednom mieste: váhy trávy, lístia, cesty a blata; zvyšok do 1 je pevný povrch (asfalt, betón).
public readonly record struct GroundMix(double Grass, double Litter, double Road, double Mud);

// Porast trávy na jednom mieste: podiel vysokého trsu (0 nízka tráva, 1 vysoké ohnuté steblá; určuje výšku trsu), podiel
// nízkeho koberca (hustota nízkej trávy), podiel trsov so suchými steblami, farba (0 zelená, 0.5 olivová, 1 suchá) a podiel
// trávnatej zeme pod trsom (0 lístie a hlina, 1 tráva). Hustotu trávy na mieste dáva GrassAt; porast sa s ňou násobí.
public readonly record struct Growth(double Tall, double Carpet, double Straw, double Hue, double Turf);

// Lesná oblasť na západ od skúšobnej dráhy: kopcovitý terén, kľukatá lesná cesta s blatom, mokrá lúka vo svahu a stromy.
public static class ForestArea
{
    private const double WestEdge = -200;
    private const double EastEdge = -93;
    private const double NorthSouthEdge = 196;

    internal const double RoadHalfWidth = 1.9;
    private const double MeadowEdgeU = -4;
    private const double MeadowZMin = -62;
    private const double MeadowZMax = 32;

    // Hustota trávy (0 až 1): lesná pôda, jej škvrny, pás pri ceste a hrebeň medzi koľajami.
    private const double ForestFloorGrass = 0.18;
    private const double ForestFloorPatchGrass = 0.9;
    private const double VergeGrass = 0.8;
    private const double RoadCentreGrass = 0.35;

    // Porast trávy: podiel (0 až 1) vysokého trsu, nízkeho koberca a suchých stebiel na lúke a v lese; šum škvŕn dáva podielu
    // dolnú hranicu (podiel × (hranica + (1 − hranica) × šum)). Vysoký trs určuje výšku trsu, koberec hustotu nízkej trávy.
    private const double MeadowTallShare = 0.85;
    private const double ForestTallShare = 0.7;
    private const double MeadowCarpetShare = 1.0;
    private const double ForestCarpetShare = 0.7;
    private const double MeadowStrawShare = 0.6;
    private const double ForestStrawShare = 0.2;
    private const double TallShareFloor = 0.15;
    private const double CarpetShareFloor = 0.4;
    // Škvrny hustejšej trávy v lese (šum 7 m) a ako veľmi sa v nich podiely druhov blížia lúke.
    private const double ForestPatchOpenness = 0.8;
    // Os koľaje (m od osi cesty, ako v CarveRuts) a vzdialenosť od nej, pri ktorej sa trs už nezavadzia: tráva do koľaje nezasahuje.
    private const double RutOffset = 0.70;
    private const double RutClearFrom = 0.30;
    private const double RutClearTo = 0.55;

    // Koľaj v blatovom úseku je najviac 1.4-násobne hlbšia než mimo neho.
    private const double RutDepthInHole = 1.4;
    // Stromy pri blatovom úseku: 3.3 m od osi, rozstup 3.5 m, pravá strana posunutá o polovicu rozstupu, 9 m pred a za úsekom.
    private const double FlankOffset = 3.3;
    private const double FlankSpacing = 3.5;
    private const double FlankStagger = 0.5;
    private const double FlankReach = 9;

    // Vlhkosť lesa: priehlbina (priemer výšky v kružnici 6 m mínus výška na mieste po 0.25 m, orezaná na −0.3 až 1) pridá 0.16.
    private const double HollowGain = 0.16;
    private const double HollowRing = 6;
    private const double HollowDepth = 0.25;
    // Mokrade: vlhkosť v strede a podiel polomeru, od ktorého vlhkosť klesá k okoliu.
    private const double WetlandMoisture = 0.82;
    private const double WetlandCore = 0.25;
    // Blato v mokradi: váha 0 pri 0.35, plná pri 0.75 súčtu váhy mokrade a šumu (vlnová dĺžka 2.7 m, amplitúda 0.30), najviac 0.95.
    // Šum sám dá najviac 0.30, čo je pod 0.35, takže mimo mokradí (váha 0) blato nevznikne.
    private const double WetlandMudStart = 0.35;
    private const double WetlandMudFull = 0.75;
    private const double WetlandMudNoise = 0.30;
    private const double WetlandMudWave = 2.7;
    private const double WetlandMudMax = 0.95;
    // Tráva v blate sa zoslabí o 85 % váhy blata.
    private const double WetlandMudGrassCut = 0.85;
    // Pás pri ceste: do 4.9 m od osi platí dnešná vlhkosť, od 4.9 do 8.9 m sa lesná pôda plynule mení na novú.
    private const double WetStripEnd = 4.9;
    private const double WetStripFull = 8.9;
    // Mokraď: hustota trávy rastie o polovicu váhy mokrade, vysoký trs o štvrtinu (vždy najviac 1).
    private const double WetlandGrassBoost = 0.5;
    private const double WetlandTallBoost = 0.25;

    public static IReadOnlyList<MudHole> MudHoles { get; } =
    [
        new MudHole(150, 10, 0.77, 0.08),
        new MudHole(45, 10, 0.80, 0.18),
        new MudHole(10, 12, 0.75, 0.12),
        new MudHole(-30, 14, 0.80, 0.12),
        new MudHole(-75, 14, 0.85, 0.20),
        new MudHole(-130, 12, 0.80, 0.15),
    ];

    // Mokrade mimo cesty: 9 miest a ich polomery vybraté skúškovými jazdami zo všetkých voľných smerov po 15°; auto vyšlo
    // z 58 z 62 jázd najviac 4 ťahmi navijaka po upustení kolies na 0.8 bar. Sú aspoň 15 m od osi cesty.
    public static IReadOnlyList<Wetland> Wetlands { get; } =
    [
        new Wetland(-137, 119, 7),
        new Wetland(-130, -87, 7),
        new Wetland(-151, 51, 8),
        new Wetland(-109, -152, 7),
        new Wetland(-170, 85, 8),
        new Wetland(-188, 85, 8),
        new Wetland(-151, 84, 8),
        new Wetland(-174, -76, 8),
        new Wetland(-147, -130, 8),
    ];

    // Musí byť za MudHoles, lebo sa z nich stavia.
    public static IReadOnlyList<TreeSpot> Trees { get; } = BuildTrees();

    // Oblasť je x od −200 do −93 a |z| ≤ 196.
    public static bool Contains(double x, double z) => x >= WestEdge && x <= EastEdge && Math.Abs(z) <= NorthSouthEdge;

    // Os lesnej cesty v x pre dané z.
    public static double RoadCentre(double z) =>
        -140 + 14 * Math.Sin(2 * Math.PI * z / 190) + 5 * Math.Sin(2 * Math.PI * z / 71 + 1);

    // Smer cesty smerom k −z (heading, 0 smeruje k −Z, kladný doprava); derivácia rozdielom ±0.5 m.
    public static double RoadHeading(double z) => -Math.Atan(RoadCentre(z + 0.5) - RoadCentre(z - 0.5));

    // Výška: tvar lesa plus výška skúšobnej dráhy (baseHeight), ktorá sa na východnom okraji a na koncoch oblasti vytráca.
    public static double HeightAt(double x, double z, double baseHeight)
    {
        double blend = Math.Max(Smoothstep(-99, -93, x), Smoothstep(190, 196, Math.Abs(z)));
        return ShapeHeight(x, z) + baseHeight * blend;
    }

    public static byte SurfaceAt(double x, double z) => IsMeadow(x - RoadCentre(z), z) ? TestTrack.Grass : TestTrack.Dirt;

    // Vlhkosť 0 až 1: cesta, lúka a lesná pôda, mokré blato v úsekoch a plynulý prechod k zemi za okrajom.
    // Lesná pôda od 4.9 m od osi cesty pridáva priehlbiny a mokrade (ForestSoilMoisture); pás do 4.9 m a lúka sa nemenia.
    public static double MoistureAt(double x, double z)
    {
        double u = x - RoadCentre(z);
        double moisture;
        if (Math.Abs(u) < RoadHalfWidth)
        {
            moisture = 0.45 + 0.06 * Noise(x, z, 9);
        }
        else if (IsMeadow(u, z))
        {
            moisture = 0.62 - 0.22 * Math.Clamp((MeadowEdgeU - u) / 40, 0, 1);
        }
        else
        {
            moisture = ForestSoilMoisture(x, z, Smoothstep(WetStripEnd, WetStripFull, Math.Abs(u)));
        }

        foreach (var hole in MudHoles)
        {
            moisture += (hole.Moisture - moisture) * HoleWeight(hole, x, z);
        }

        moisture = Math.Clamp(moisture, 0.05, 0.98);
        // Posledných 5 m pri x = −93 a pri |z| = 196 sa plynule mení na 0.15, ako je zem za okrajom.
        double edge = (1 - Smoothstep(-98, -93, x)) * (1 - Smoothstep(191, 196, Math.Abs(z)));
        return 0.15 + (moisture - 0.15) * edge;
    }

    // Lesná pôda: 0.32 + 0.06 · šum 13 m. Váha w (0 pri pásu cesty, 1 od 8.9 m od osi) prenesie priehlbinu a mokrade plynule;
    // pri w = 0 vráti presne dnešnú hodnotu.
    private static double ForestSoilMoisture(double x, double z, double w)
    {
        double old = 0.32 + 0.06 * Noise(x, z, 13);
        if (w <= 0)
        {
            return old;
        }

        double moisture = old + HollowGain * Hollow(x, z);
        foreach (var wetland in Wetlands)
        {
            moisture += (WetlandMoisture - moisture) * WetlandShare(wetland, x, z);
        }

        return old + (moisture - old) * w;
    }

    // Priehlbina: o koľko je miesto pod priemerom výšky v kružnici 6 m okolo neho, po 0.25 m, orezané na −0.3 až 1.
    private static double Hollow(double x, double z)
    {
        double ring = 0;
        for (int k = 0; k < 8; k++)
        {
            double angle = k * Math.PI / 4;
            ring += ShapeHeight(x + HollowRing * Math.Cos(angle), z + HollowRing * Math.Sin(angle));
        }

        return Math.Clamp((ring / 8 - ShapeHeight(x, z)) / HollowDepth, -0.3, 1);
    }

    // Podiel jednej mokrade 0 až 1: 1 v strede, od 35 % polomeru plynule klesá k nule na polomere.
    private static double WetlandShare(Wetland wetland, double x, double z)
    {
        double dx = x - wetland.X;
        double dz = z - wetland.Z;
        return 1 - Smoothstep(WetlandCore * wetland.Radius, wetland.Radius, Math.Sqrt(dx * dx + dz * dz));
    }

    // Váha mokrade 0 až 1 (najväčší podiel zo všetkých mokradí) pre trávu a vysoký trs. Mimo mokradí vráti 0 bez odmocniny.
    internal static double WetlandAt(double x, double z)
    {
        double weight = 0;
        foreach (var wetland in Wetlands)
        {
            double dx = x - wetland.X;
            double dz = z - wetland.Z;
            if (dx * dx + dz * dz >= wetland.Radius * wetland.Radius)
            {
                continue;
            }

            weight = Math.Max(weight, WetlandShare(wetland, x, z));
        }

        return weight;
    }

    // Blato v mokradi 0 až 0.95 (šum 2.7 m, pozri konštanty WetlandMud*). Volá sa z MixAt, ColourAt a GrassAt.
    private static double WetlandMud(double x, double z) =>
        WetlandMudMax * Smoothstep(WetlandMudStart, WetlandMudFull, WetlandAt(x, z) + WetlandMudNoise * Noise(x + 41, z - 23, WetlandMudWave));

    // Farba sRGB bez vlhkosti; tmavšiu a lesklejšiu mokrú zem dodá shader z mapy vlhkosti.
    // Cesta je svetlá udupaná hlina, okolo nej pás trávy, ďalej tmavá lesná pôda; blatové úseky sú tmavšie.
    public static Color ColourAt(double x, double z)
    {
        double u = x - RoadCentre(z);
        double r;
        double g;
        double b;
        if (IsMeadow(u, z))
        {
            double patches = 0.03 * Noise(x, z, 6);
            (r, g, b) = (0.34 + patches, 0.40 + patches, 0.20 + patches);
        }
        else
        {
            double leaves = 0.03 * Noise(x, z, 3);
            double moss = Math.Max(Noise(x, z, 11), 0) * 0.05;
            double floor = Smoothstep(1.6, 2.5, Math.Abs(u));
            // Pás trávy po stranách cesty, od 1.9 do 4 m od osi.
            double verge = Smoothstep(1.9, 2.5, Math.Abs(u)) * (1 - Smoothstep(3.0, 4.2, Math.Abs(u)));
            (r, g, b) = (
                Lerp(0.52, 0.23 + leaves, floor),
                Lerp(0.42, 0.19 + leaves + moss, floor),
                Lerp(0.30, 0.12 + leaves, floor));
            (r, g, b) = (Lerp(r, 0.31, 0.6 * verge), Lerp(g, 0.35, 0.6 * verge), Lerp(b, 0.17, 0.6 * verge));
        }

        double mud = 0;
        foreach (var hole in MudHoles)
        {
            mud = Math.Max(mud, HoleWeight(hole, x, z));
        }

        mud = Math.Max(mud, WetlandMud(x, z));
        return new Color(
            (float)Lerp(r, 0.27, 0.95 * mud),
            (float)Lerp(g, 0.19, 0.95 * mud),
            (float)Lerp(b, 0.12, 0.95 * mud));
    }

    // Zmes povrchov s rovnakými hranicami ako ColourAt: lúka je tráva, inak lístie, pri ceste cesta (|u| 1.6 až 2.5 m),
    // pás 1.9 až 4.2 m od osi je z 60 % tráva, blatové úseky sú blato (ostatné sa o jeho váhu zoslabia).
    // Hranice sa rozvlnia šumom o ±0.4 m, aby okraj cesty a lúky nebol čiara; posledných 5 m pri okraji oblasti prejde na trávu skúšobnej dráhy.
    public static GroundMix MixAt(double x, double z)
    {
        double u = x - RoadCentre(z);
        double au = Math.Abs(u + 0.4 * Noise(x, z, 2.5));
        double floor = Smoothstep(1.6, 2.5, au);
        double verge = 0.6 * Smoothstep(1.9, 2.5, au) * (1 - Smoothstep(3.0, 4.2, au));
        // Na cestu sa občas dostane list.
        double scatter = 0.25 * Math.Max(Noise(x + 7, z + 3, 2), 0);
        double road = (1 - floor) * (1 - verge);
        double litter = floor * (1 - verge) + road * scatter;
        road -= road * scatter;
        double grass = verge;

        double meadow = MeadowWeight(u, x, z);
        grass = Lerp(grass, 1, meadow);
        litter = Lerp(litter, 0, meadow);
        road = Lerp(road, 0, meadow);

        // Blato: váha jamy sa posúva s rovnakým šumom, takže okraj úseku nie je rovný ani na koncoch.
        double mud = 0;
        double shiftX = 0.4 * Noise(x - 13, z + 5, 2.5);
        double shiftZ = 0.4 * Noise(x + 19, z - 29, 3);
        foreach (var hole in MudHoles)
        {
            mud = Math.Max(mud, HoleWeight(hole, x + shiftX, z + shiftZ));
        }

        mud = Math.Max(mud, WetlandMud(x, z));

        double rest = 1 - mud;
        double edge = (1 - Smoothstep(-98, -93, x)) * (1 - Smoothstep(191, 196, Math.Abs(z)));
        return new GroundMix(
            Lerp(1, grass * rest, edge),
            litter * rest * edge,
            road * rest * edge,
            mud * edge);
    }

    // Váha lúky 0 až 1 s rozvlneným okrajom, rovnaká ako v MixAt; podrast podľa nej rozlišuje les a lúku.
    public static double MeadowAt(double x, double z) => MeadowWeight(x - RoadCentre(z), x, z);

    // Hustota trávy 0 až 1: lúka 1, pás pri ceste 0.8, lesná pôda riedka so škvrnami (šum 7 m), stred cesty medzi koľajami málo,
    // koľaje a ich okraje nič a blatové úseky bez trávy. Posledných 5 m pri okraji oblasti prejde na hustotu skúšobnej dráhy.
    public static double GrassAt(double x, double z)
    {
        double u = x - RoadCentre(z);
        double a = Math.Abs(u);
        // Pás pri ceste sa rozvlní rovnako ako v MixAt; koľaje sú v pevnej vzdialenosti od osi, preto sa nevlnia.
        double wobbled = Math.Abs(u + 0.4 * Noise(x, z, 2.5));
        double floor = Lerp(ForestFloorGrass, ForestFloorPatchGrass, ForestPatches(x, z));
        double verge = Smoothstep(1.2, 2.0, wobbled) * (1 - Smoothstep(3.0, 4.2, wobbled));
        double outer = Lerp(floor, VergeGrass, verge);
        double grass = RoadCentreGrass * (1 - Smoothstep(0.38, 0.46, a)) + outer * Smoothstep(0.96, 1.4, a);
        grass = Lerp(grass, 1, MeadowWeight(u, x, z));
        double mud = 0;
        foreach (var hole in MudHoles)
        {
            mud = Math.Max(mud, HoleWeight(hole, x, z));
        }

        grass *= 1 - mud;
        // V mokradi je tráva hustejšia o polovicu váhy mokrade, najviac 1.
        grass = Math.Min(1, grass * (1 + WetlandGrassBoost * WetlandAt(x, z)));
        grass *= 1 - WetlandMudGrassCut * WetlandMud(x, z);
        double edge = (1 - Smoothstep(-98, -93, x)) * (1 - Smoothstep(191, 196, Math.Abs(z)));
        return Lerp(TestTrack.GrassDensity, grass, edge);
    }

    // Porast trávy v lese: podiely druhov a farba idú v škvrnách 3 až 11 m, na lúke a pri ceste je viac nízkeho koberca a stebiel,
    // v lese viac riedkych vysokých trsov. Koberec a trsy sa nepribližujú ku koľajam. Posledných 5 m pri okraji oblasti prejde
    // na porast skúšobnej dráhy rovnako ako GrassAt.
    public static Growth GrowthAt(double x, double z)
    {
        double u = x - RoadCentre(z);
        double a = Math.Abs(u);
        double wobbled = Math.Abs(u + 0.4 * Noise(x, z, 2.5));
        double verge = Smoothstep(1.2, 2.0, wobbled) * (1 - Smoothstep(3.0, 4.2, wobbled));
        double meadow = MeadowWeight(u, x, z);
        double open = Math.Max(Math.Max(meadow, 0.6 * verge), ForestPatchOpenness * ForestPatches(x, z));
        double turf = Lerp(0.6 * verge, 1, meadow);
        double edge = (1 - Smoothstep(-98, -93, x)) * (1 - Smoothstep(191, 196, Math.Abs(z)));
        var growth = Compose(x, z, Lerp(1, open, edge), Lerp(1, turf, edge), Math.Abs(a - RutOffset));
        // V mokradi pribudne vysoký trs o štvrtinu váhy mokrade, najviac 1.
        return growth with { Tall = Math.Min(1, growth.Tall + WetlandTallBoost * WetlandAt(x, z)) };
    }

    // Porast trávy mimo lesa (skúšobná dráha): otvorená lúka bez koľají.
    public static Growth OpenGrowthAt(double x, double z) => Compose(x, z, 1, 1, double.MaxValue);

    // open (0 les, 1 otvorená tráva) mení podiely druhov, rutDistance je vzdialenosť od osi koľaje (m).
    private static Growth Compose(double x, double z, double open, double turf, double rutDistance)
    {
        double tallPatch = Smoothstep(-0.40, 0.45, Noise(x - 19, z + 5, 3.5));
        double carpetPatch = Smoothstep(-0.45, 0.35, Noise(x + 3, z + 17, 5));
        double strawPatch = Smoothstep(0.05, 0.55, Noise(x + 23, z - 31, 4));
        double tall = Lerp(ForestTallShare, MeadowTallShare, open) * Lerp(TallShareFloor, 1, tallPatch);
        double carpet = Lerp(ForestCarpetShare, MeadowCarpetShare, open) * Lerp(CarpetShareFloor, 1, carpetPatch);
        double straw = Lerp(ForestStrawShare, MeadowStrawShare, open) * strawPatch;
        double hue = Math.Clamp(0.5 + 0.55 * Noise(x - 11, z + 29, 11) + 0.35 * Noise(x + 37, z + 7, 6), 0, 1);
        double clear = Smoothstep(RutClearFrom, RutClearTo, rutDistance);
        return new Growth(tall * clear, carpet * clear, straw * clear, hue, turf);
    }

    // Dve koľaje v osi cesty (±0.70 m) a val pri vonkajšej hrane. Volá sa po stavbe zeme a po každom jej vynulovaní.
    public static void CarveRuts(DeformableGround ground)
    {
        ArgumentNullException.ThrowIfNull(ground);
        // Krok 6 cm pozdĺž cesty, od z = −180 do 180.
        for (int k = -3000; k <= 3000; k++)
        {
            double z = k * 0.06;
            double centre = RoadCentre(z);
            double slope = RoadSlope(z);
            double length = Math.Sqrt(1 + slope * slope);
            // Kolmica na smer cesty: (1, −slope) / length.
            double nx = 1 / length;
            double nz = -slope / length;
            // Koniec cesty pri |z| 170 až 180 m sa vytráca, aby koľaj ani val nemali schod.
            double endFade = 1 - Smoothstep(170, 180, Math.Abs(z));
            double depthScale = RutDepthScale(z) * endFade;
            for (int side = -1; side <= 1; side += 2)
            {
                double rutX = centre + side * 0.70 * nx;
                double rutZ = z + side * 0.70 * nz;
                double depth = (0.035 + 0.02 * Noise(rutX, rutZ, 7)) * depthScale;
                ground.Carve(rutX, rutZ, 0.17, -depth, 0.5);

                // Val leží tesne za vonkajšou hranou koľaje (0.70 + 0.17 + 0.12 m od osi).
                ground.Carve(centre + side * 0.99 * nx, z + side * 0.99 * nz, 0.12, 0.02 * endFade, 0);
            }
        }
    }

    // Škvrny hustejšej trávy na lesnej pôde: 0 mimo, 1 v strede škvrny.
    private static double ForestPatches(double x, double z) => Smoothstep(0.30, 0.70, Noise(x + 5, z - 9, 7) * 0.5 + 0.5);

    internal static bool IsMeadow(double u, double z) => u < MeadowEdgeU && z >= MeadowZMin && z <= MeadowZMax;

    // Váha lúky: okraj sa rozvlní šumom o ±0.4 m, aby nebol čiara.
    private static double MeadowWeight(double u, double x, double z)
    {
        double meadowU = u + 0.4 * Noise(x + 31, z - 17, 3);
        return (1 - Smoothstep(MeadowEdgeU - 0.5, MeadowEdgeU + 0.5, meadowU))
            * Smoothstep(MeadowZMin - 0.5, MeadowZMin + 0.5, z)
            * (1 - Smoothstep(MeadowZMax - 0.5, MeadowZMax + 0.5, z));
    }

    // Derivácia RoadCentre podľa z.
    private static double RoadSlope(double z) =>
        14 * 2 * Math.PI / 190 * Math.Cos(2 * Math.PI * z / 190)
        + 5 * 2 * Math.PI / 71 * Math.Cos(2 * Math.PI * z / 71 + 1);

    // Tvar lesa bez skúšobnej dráhy: kopec na východe, svah na západ od cesty a jamy.
    private static double ShapeHeight(double x, double z)
    {
        double u = x - RoadCentre(z);
        double edge = Smoothstep(196, 165, Math.Abs(z));
        double east = Smoothstep(-93, -116, x);
        double side = 0.17 + 0.06 * Math.Cos(2 * Math.PI * (z + 15) / 150);
        double west = Math.Max(-u - 3, 0);
        double slope = side * west * west / (west + 4);
        double onRoad = 1 - Smoothstep(1.8, 4.5, Math.Abs(u));
        double bumps = (0.10 * Noise(x, z, 5) + 0.35 * Noise(x, z, 17)) * (1 - 0.75 * onRoad);
        double h = Elevation(z) * east + slope * edge + bumps * edge * Smoothstep(-93, -99, x);
        foreach (var hole in MudHoles)
        {
            h -= hole.Depth * HoleWeight(hole, x, z);
        }

        return h;
    }

    // Váha jamy: 1 v strede úseku na osi cesty, 0 mimo; vyhladzuje sa 2 m na koncoch a od |u| 1.8 do 3.2 m.
    internal static double HoleWeight(MudHole hole, double x, double z)
    {
        double u = x - RoadCentre(z);
        return (1 - Smoothstep(hole.Length / 2 - 2, hole.Length / 2 + 2, Math.Abs(z - hole.Z)))
            * (1 - Smoothstep(1.8, 3.2, Math.Abs(u)));
    }

    // Koľaj je v blatovom úseku až 1.4-násobne hlbšia; na koncoch úseku sa to plynule mení rovnako ako hĺbka jamy, bez schodu v koľaji.
    private static double RutDepthScale(double z)
    {
        double scale = 1;
        foreach (var hole in MudHoles)
        {
            scale = Math.Max(scale, RutDepthInHole - (RutDepthInHole - 1) * Smoothstep(hole.Length / 2 - 2, hole.Length / 2 + 2, Math.Abs(z - hole.Z)));
        }

        return scale;
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static double Elevation(double z) => 9 * Smoothstep(180, 60, z) * (1 - Smoothstep(-20, -180, z));

    internal static double Smoothstep(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // Pseudonáhodné číslo od −1 do 1 pre celočíselnú mriežku. Aritmetika je 32-bitová bez znamienka.
    private static double HashV(int i, int j)
    {
        unchecked
        {
            uint h = (uint)i * 374761393u + (uint)j * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return (double)((h ^ (h >> 16)) & 0xffffff) / 0xffffff * 2 - 1;
        }
    }

    // Hladký šum s vlnovou dĺžkou wl (metre): bilineárna interpolácia hodnôt HashV.
    internal static double Noise(double x, double z, double wl)
    {
        double u = x / wl;
        double v = z / wl;
        double fu = Math.Floor(u);
        double fv = Math.Floor(v);
        int i = (int)fu;
        int j = (int)fv;
        double a = u - fu;
        double b = v - fv;
        a = a * a * (3 - 2 * a);
        b = b * b * (3 - 2 * b);
        return (HashV(i, j) * (1 - a) + HashV(i + 1, j) * a) * (1 - b)
            + (HashV(i, j + 1) * (1 - a) + HashV(i + 1, j + 1) * a) * b;
    }

    // Mriežka po 4.5 m s posunom do ±1.6 m. Vynechá sa pás cesty |u| < 3, okraj oblasti 4 m a každý štvrtý kandidát;
    // na lúke ostane iba každý dvanásty. Pri blatových úsekoch sú stromy po oboch stranách, iné bližšie než 1.2 m odpadnú.
    private static IReadOnlyList<TreeSpot> BuildTrees()
    {
        var flank = FlankTrees();
        var grid = new List<TreeSpot>();
        int meadowCount = 0;
        int candidates = 0;
        for (int j = 0; j < 88; j++)
        {
            for (int i = 0; i < 25; i++)
            {
                double x = -200 + 4.5 * i + 1.6 * HashV(i, j);
                double z = -196 + 4.5 * j + 1.6 * HashV(i, j + 1000);
                if (x < -196 || x > -97 || Math.Abs(z) > 192)
                {
                    continue;
                }

                double u = x - RoadCentre(z);
                if (Math.Abs(u) < 3)
                {
                    continue;
                }

                if (IsMeadow(u, z) && ++meadowCount % 12 != 0)
                {
                    continue;
                }

                if (candidates++ % 4 == 0)
                {
                    continue;
                }

                double t = (HashV(i + 2000, j) + HashV(i, j + 3000) + 2) / 4;
                double radius = 0.04 + 0.18 * t;
                grid.Add(new TreeSpot(x, z, radius, 6 + 60 * radius));
            }
        }

        var trees = new List<TreeSpot>();
        foreach (var tree in grid)
        {
            if (!IsNear(tree, flank, 1.2))
            {
                trees.Add(tree);
            }
        }

        trees.AddRange(flank);
        return trees;
    }

    // Stromy po oboch stranách každého blatového úseku: 3.3 m od osi cesty, rozstup 3.5 m, pravá strana posunutá o polovicu rozstupu,
    // od 9 m pred po 9 m za úsekom.
    private static List<TreeSpot> FlankTrees()
    {
        var trees = new List<TreeSpot>();
        for (int h = 0; h < MudHoles.Count; h++)
        {
            var hole = MudHoles[h];
            double start = hole.Z - hole.Length / 2 - FlankReach;
            double end = hole.Z + hole.Length / 2 + FlankReach;
            for (int k = 0; start + FlankSpacing * k <= end + 1e-9; k++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    double z = start + FlankSpacing * k + (side > 0 ? FlankStagger * FlankSpacing : 0);
                    double t = (HashV(7000 + h, 2 * k + (side > 0 ? 1 : 0)) + 1) / 2;
                    double radius = 0.12 + 0.06 * t;
                    trees.Add(new TreeSpot(RoadCentre(z) + side * FlankOffset, z, radius, 6 + 60 * radius));
                }
            }
        }

        return trees;
    }

    private static bool IsNear(TreeSpot tree, List<TreeSpot> others, double distance)
    {
        foreach (var other in others)
        {
            double dx = tree.X - other.X;
            double dz = tree.Z - other.Z;
            if (Math.Sqrt(dx * dx + dz * dz) < distance)
            {
                return true;
            }
        }

        return false;
    }
}
