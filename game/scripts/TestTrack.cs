using System;
using System.Collections.Generic;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Stanica skúšobnej dráhy. Heading v radiánoch, 0 smeruje k −Z, kladný sa otáča doprava (k +X).
public sealed record Station(string Name, double X, double Z, double Heading);

// Skúšobná dráha. Výška a povrch sú čisté funkcie (x, z); z tých istých polí sa stavajú jadro (DeformableGround)
// a kolízia, sieť zeme stavia TerrainView z jadra, takže kolesá, karoséria a to, čo vidno, sa nemôžu rozísť.
public partial class TestTrack : Node3D
{
    public const int GridSize = 401;
    public const double GridOrigin = -200;
    // Čelo betónového múru z druhej iterácie (v strede x = 0).
    public const double WallZ = -196;

    public const byte Asphalt = 0;
    public const byte Grass = 1;
    public const byte Dirt = 2;
    public const byte Slick = 3;

    // Hustota trávy (0 až 1) na trávnatej časti dráhy; na ňu pri okraji lesa prechádza aj les.
    public const double GrassDensity = 0.6;

    private const float TrunkRadius = 0.22f;
    private const float TrunkLength = 7;

    // Na mäkkej zemi karosériu nesie jadro; keby Jolt ležal na zemi v tej istej výške, karosériu by niesli dvakrát.
    // Mapa kolízie je preto pod mäkkými vrcholmi o toto (m) nižšie, Jolt je iba poistka.
    private const float SoftCollisionDrop = 0.6f;

    // Stanice v poradí kláves 1–9 a 0; sú to jediné miesta, kam hráč auto prenesie.
    public static IReadOnlyList<Station> Stations { get; } =
    [
        new Station("Rovinka", 0, 180, 0),
        new Station("Plocha", 80, 130, 0),
        new Station("Kopec", -60, 110, 0),
        new Station("Priečny svah", 45, 10, 0),
        new Station("Zráz 45°", 67.5, -10, 0),
        new Station("Poľná cesta", -20, 170, 0),
        new Station("Prekážky", 138, 75, 0),
        new Station("Lesná cesta", ForestArea.RoadCentre(172), 172, ForestArea.RoadHeading(172)),
        new Station("Mokrá lúka", ForestArea.RoadCentre(-15) - 7, -15, -Math.PI / 2),
        new Station("Blatová jama", ForestArea.RoadCentre(56), 56, ForestArea.RoadHeading(56)),
    ];

    // Zóny sa neprekrývajú. Okraje, kde výška klesá k nule alebo sa povrch mení, sú vnútri ich hraníc.
    private static readonly Zone StraightZone = new(-8, 8, -200, 200);
    private static readonly Zone PlazaZone = new(20, 100, 60, 140);
    private static readonly Zone HillZone = new(-85, -35, -3, 100);
    private static readonly Zone CrossZone = new(30, 84, -70, 30);
    private static readonly Zone RoadZone = new(-26, -14, -180, 180);
    private static readonly Zone[] Zones = [StraightZone, PlazaZone, HillZone, CrossZone, RoadZone];

    // Výška a povrch sa berú z jadra pri stavbe mriežky; vlhkosť je z MoistureAt.
    private readonly float[] _heights;
    private readonly byte[] _surfaces;

    public TestTrack(SoilConfig soil)
    {
        ArgumentNullException.ThrowIfNull(soil);
        _heights = new float[GridSize * GridSize];
        _surfaces = new byte[GridSize * GridSize];
        var moisture = new float[GridSize * GridSize];
        for (int row = 0; row < GridSize; row++)
        {
            for (int column = 0; column < GridSize; column++)
            {
                double x = GridOrigin + column;
                double z = GridOrigin + row;
                _heights[row * GridSize + column] = (float)HeightAt(x, z);
                _surfaces[row * GridSize + column] = SurfaceAt(x, z);
                moisture[row * GridSize + column] = (float)MoistureAt(x, z);
            }
        }

        Ground = new DeformableGround(GridOrigin, GridOrigin, 1, GridSize, GridSize, _heights, _surfaces, moisture, soil);
        ForestArea.CarveRuts(Ground);
    }

    public DeformableGround Ground { get; }

    public static Vector3 ForwardOf(double heading) => new((float)Math.Sin(heading), 0, (float)-Math.Cos(heading));

    public static Vector3 RightOf(double heading) => new((float)Math.Cos(heading), 0, (float)Math.Sin(heading));

    public static double HeightAt(double x, double z)
    {
        if (ForestArea.Contains(x, z))
        {
            return ForestArea.HeightAt(x, z, SurroundingHeight(x, z));
        }

        if (RoadZone.Contains(x, z))
        {
            return RoadHeight(x, z);
        }

        if (HillZone.Contains(x, z))
        {
            return HillHeight(x, z);
        }

        if (CrossZone.Contains(x, z))
        {
            return CrossHeight(x, z);
        }

        if (StraightZone.Contains(x, z) || PlazaZone.Contains(x, z))
        {
            return 0;
        }

        return SurroundingHeight(x, z);
    }

    // Okolie je trávnaté zvlnenie, ktoré sa k okrajom zón zbieha na nulu do 6 m. Je aj základom výšky lesa.
    private static double SurroundingHeight(double x, double z)
    {
        double nearest = double.MaxValue;
        foreach (var zone in Zones)
        {
            nearest = Math.Min(nearest, zone.DistanceTo(x, z));
        }

        return 0.15 * Math.Sin(x / 9) * Math.Cos(z / 11) * Smoothstep(0, 6, nearest);
    }

    public static byte SurfaceAt(double x, double z)
    {
        if (ForestArea.Contains(x, z))
        {
            return ForestArea.SurfaceAt(x, z);
        }

        if (RoadZone.Contains(x, z) || HillZone.Contains(x, z))
        {
            return Dirt;
        }

        if (CrossZone.Contains(x, z))
        {
            return IsConcrete(x, z) ? Asphalt : Grass;
        }

        if (PlazaZone.Contains(x, z))
        {
            return x >= 60 && z <= 100 ? Slick : Asphalt;
        }

        return StraightZone.Contains(x, z) ? Asphalt : Grass;
    }

    // Vlhkosť (0 až 1) podľa povrchu: tráva a hlina sú takmer suché (0.15 a 0.12), asfalt, betón a klzká plocha nie sú zem.
    public static double MoistureAt(double x, double z)
    {
        if (ForestArea.Contains(x, z))
        {
            return ForestArea.MoistureAt(x, z);
        }

        return SurfaceAt(x, z) switch
        {
            Grass => 0.15,
            Dirt => 0.12,
            _ => 0,
        };
    }

    public override void _Ready()
    {
        AddChild(BuildCollision());
        AddChild(BuildCentreLine());
        BuildDistanceSigns();
        BuildObstacles();
        AddChild(BuildRoadPosts());
        BuildBoundary();
        BuildStationLabels();
    }

    // Profil kopca po z: 20 % stúpanie do z = 50, rovina na 10 m, potom 30 % klesanie do z = −3.3.
    private static double HillProfile(double z) =>
        Math.Clamp(Math.Min(10, Math.Min(0.2 * (100 - z), 10 - 0.3 * (30 - z))), 0, 10);

    // Priečny profil po x: 30 % stúpanie do x = 60, rovina do x = 75, 45° klesanie do x = 84.
    private static double CrossProfile(double x) => Math.Clamp(Math.Min(0.3 * (x - 30), Math.Min(9, 84 - x)), 0, 9);

    private static double HillHeight(double x, double z)
    {
        double edgeX = Smoothstep(-85, -73, x) * (1 - Smoothstep(-47, -35, x));
        double edgeZ = Smoothstep(-3, -2, z) * (1 - Smoothstep(99, 100, z));
        return Blend(HillProfile, z) * edgeX * edgeZ;
    }

    private static double CrossHeight(double x, double z)
    {
        double edgeX = Smoothstep(30, 31, x) * (1 - Smoothstep(83, 84, x));
        double edgeZ = Smoothstep(-70, -60, z) * (1 - Smoothstep(20, 30, z));
        return Blend(CrossProfile, x) * edgeX * edgeZ;
    }

    // Vlny sa k okrajom cesty zbiehajú na nulu v pásme 2 m, inak by vznikol schod k okoliu.
    private static double RoadHeight(double x, double z)
    {
        double edgeX = Smoothstep(-26, -24, x) * (1 - Smoothstep(-16, -14, x));
        double waves = Math.Abs(z) <= 60 ? 0.05 * Math.Sin(2 * Math.PI * z / 4) : 0;
        double ruts = 0;
        for (int k = 0; k < 7; k++)
        {
            double rutX = k % 2 == 0 ? -22 : -18;
            double rutZ = 70 + 15 * k;
            ruts += RutDepth(x - rutX, z - rutZ) + RutDepth(x - rutX, z + rutZ);
        }

        return waves * edgeX + ruts;
    }

    // Výmoľ je hladká miska hlboká 0.12 m s polomerom 1.5 m.
    private static double RutDepth(double dx, double dz)
    {
        double t = 1 - (dx * dx + dz * dz) / (1.5 * 1.5);
        return t > 0 ? -0.12 * t * t : 0;
    }

    // Lomy profilu sa zaoblia priemerom piatich vzoriek po 0.5 m v rozpätí ±1 m.
    private static double Blend(Func<double, double> profile, double s)
    {
        double sum = 0;
        for (int k = -2; k <= 2; k++)
        {
            sum += profile(s + 0.5 * k);
        }

        return sum / 5;
    }

    private static double Smoothstep(double edge0, double edge1, double value)
    {
        double t = Math.Clamp((value - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // Betón je pásmo x 75 až 84 na zraze; na nič iné sa nevzťahuje.
    private static bool IsConcrete(double x, double z) => CrossZone.Contains(x, z) && x >= 75;

    // Farba povrchu pre mapu farieb v TerrainView.
    public static Color ColourAt(double x, double z)
    {
        // Farby sú sRGB (hex z referencie), mapa ich číta ako sRGB, inak by vyzerali vybielené.
        if (ForestArea.Contains(x, z))
        {
            return ForestArea.ColourAt(x, z);
        }

        if (IsConcrete(x, z))
        {
            return new Color(0.541f, 0.541f, 0.522f);
        }

        return SurfaceAt(x, z) switch
        {
            Asphalt => new Color(0.271f, 0.278f, 0.290f),
            Grass => new Color(0.357f, 0.388f, 0.251f),
            Dirt => new Color(0.353f, 0.275f, 0.204f),
            _ => new Color(0.239f, 0.275f, 0.314f),
        };
    }

    // Zmes povrchov pre mapu zmesi v TerrainView: v lese podľa lesa, inak tráva alebo hlina (cesta); pevný povrch nemá nič z mäkkých materiálov.
    public static GroundMix MixAt(double x, double z)
    {
        if (ForestArea.Contains(x, z))
        {
            return ForestArea.MixAt(x, z);
        }

        return SurfaceAt(x, z) switch
        {
            Grass => new GroundMix(1, 0, 0, 0),
            Dirt => new GroundMix(0, 0, 1, 0),
            _ => default,
        };
    }

    // Hustota trávy 0 až 1: v lese podľa lesa, na skúšobnej dráhe tráva 0.6 a inde nič (asfalt, betón, hlina).
    public static double GrassAt(double x, double z)
    {
        if (ForestArea.Contains(x, z))
        {
            return ForestArea.GrassAt(x, z);
        }

        return SurfaceAt(x, z) == Grass ? GrassDensity : 0;
    }

    // Porast trávy (podiely druhov, farba, podiel trávnatej zeme): v lese podľa lesa, inak otvorená tráva dráhy.
    public static Growth GrowthAt(double x, double z) =>
        ForestArea.Contains(x, z) ? ForestArea.GrowthAt(x, z) : ForestArea.OpenGrowthAt(x, z);

    // Výšková mriežka v počiatku s bunkou 1 m pokrýva presne tie isté vrcholy ako jadro.
    private StaticBody3D BuildCollision()
    {
        var map = new float[_heights.Length];
        for (int i = 0; i < map.Length; i++)
        {
            map[i] = SoilConfig.IsSoft(_surfaces[i]) ? _heights[i] - SoftCollisionDrop : _heights[i];
        }

        var body = new StaticBody3D();
        body.AddChild(new CollisionShape3D
        {
            Shape = new HeightMapShape3D { MapWidth = GridSize, MapDepth = GridSize, MapData = map },
        });
        return body;
    }

    private MeshInstance3D BuildCentreLine()
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        tool.SetNormal(Vector3.Up);
        for (int z = -199; z < 199; z++)
        {
            AddFlatQuad(tool, -0.12, 0.12, z, z + 1);
        }

        return new MeshInstance3D
        {
            Mesh = tool.Commit(),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.82f, 0.82f, 0.78f), Roughness = 0.8f },
        };
    }

    private void AddFlatQuad(SurfaceTool tool, double x0, double x1, double z0, double z1)
    {
        var a = FlatPoint(x0, z0);
        var b = FlatPoint(x1, z0);
        var c = FlatPoint(x0, z1);
        var d = FlatPoint(x1, z1);
        // Rovnaká orientácia ako pri mriežke: (a, b, d) a (a, d, c).
        tool.AddVertex(a);
        tool.AddVertex(b);
        tool.AddVertex(d);
        tool.AddVertex(a);
        tool.AddVertex(d);
        tool.AddVertex(c);
    }

    // Čiara leží 3 cm nad zemou, aby z nej nebikal povrch.
    private Vector3 FlatPoint(double x, double z) =>
        new((float)x, (float)(Ground.Sample(x, z).Height + 0.03), (float)z);

    private void BuildDistanceSigns()
    {
        // Tabuľky po 50 m od štartu na rovinke (z = 180).
        for (int k = 1; k <= 7; k++)
        {
            double z = 180 - 50 * k;
            AddChild(new Label3D
            {
                Text = $"{50 * k} m",
                FontSize = 96,
                PixelSize = 0.01f,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                Position = new Vector3(-10, (float)(Ground.Sample(-10, z).Height + 1.5), (float)z),
            });
        }
    }

    private void BuildObstacles()
    {
        // Kmene sú ležiace valce, stred 0.2 m nad zemou; uhol je otočenie okolo zvislej osi v stupňoch.
        (double X, double Z, double Degrees)[] trunks =
        [
            (125, 40, 20), (132, 20, 75), (138, -5, 100), (145, 30, 45), (150, -25, 10),
            (155, 10, 90), (128, -35, 60), (160, 45, 130), (165, -10, 30), (140, -50, 85),
        ];
        var bark = new Color(0.30f, 0.22f, 0.15f);
        var lying = new Vector3(0, 0, 90);
        foreach (var (x, z, degrees) in trunks)
        {
            var body = new StaticBody3D
            {
                Position = new Vector3((float)x, (float)(Ground.Sample(x, z).Height + 0.2), (float)z),
                RotationDegrees = new Vector3(0, (float)degrees, 0),
            };
            body.AddChild(new CollisionShape3D
            {
                Shape = new CylinderShape3D { Radius = TrunkRadius, Height = TrunkLength },
                RotationDegrees = lying,
            });
            body.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = TrunkRadius, BottomRadius = TrunkRadius, Height = TrunkLength },
                RotationDegrees = lying,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = bark, Roughness = 0.9f },
            });
            AddChild(body);
        }

        var concrete = new Color(0.55f, 0.55f, 0.52f);
        foreach (double z in new[] { 80.0, 100, 120, 140 })
        {
            AddBlock(new Vector3(122, (float)(Ground.Sample(122, z).Height + 0.5), (float)z), new Vector3(2, 1, 1), concrete);
        }

        // Múr z druhej iterácie, 12 × 1.2 × 0.6 m, stojí na zemi.
        AddBlock(
            new Vector3(0, (float)(Ground.Sample(0, WallZ).Height + 0.6), (float)WallZ),
            new Vector3(12, 1.2f, 0.6f),
            new Color(0.55f, 0.5f, 0.45f));
    }

    // Neviditeľná stena okolo celej mriežky, od −3 do 40 m: pod najnižšou zemou aj nad najvyššou, aby nezostala medzera.
    private void BuildBoundary()
    {
        const float edge = 200.5f;
        AddBlock(new Vector3(0, 18.5f, -edge), new Vector3(402, 43, 1), null);
        AddBlock(new Vector3(0, 18.5f, edge), new Vector3(402, 43, 1), null);
        AddBlock(new Vector3(-edge, 18.5f, 0), new Vector3(1, 43, 402), null);
        AddBlock(new Vector3(edge, 18.5f, 0), new Vector3(1, 43, 402), null);
    }

    private void AddBlock(Vector3 centre, Vector3 size, Color? colour)
    {
        var body = new StaticBody3D { Position = centre };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        if (colour is Color c)
        {
            body.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = size },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.9f },
            });
        }

        AddChild(body);
    }

    private void BuildStationLabels()
    {
        foreach (var station in Stations)
        {
            // Názov vo výške 4 m nad zemou, o 3 m doprava od stanice, aby nebránil vo výhľade.
            var right = RightOf(station.Heading);
            double ground = Ground.Sample(station.X, station.Z).Height;
            AddChild(new Label3D
            {
                Text = station.Name,
                FontSize = 64,
                PixelSize = 0.01f,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                // Na stanici by názov zaplnil výhľad; od 15 m je čitateľný a HUD ho ukazuje tiež.
                VisibilityRangeBegin = 15,
                Position = new Vector3(
                    (float)(station.X + 3 * right.X),
                    (float)(ground + 4),
                    (float)(station.Z + 3 * right.Z)),
            });
        }
    }

    // Stĺpiky pozdĺž rovinky a poľnej cesty kvôli pocitu rýchlosti. Sú bez kolízie a stoja na výške dráhy.
    private MultiMeshInstance3D BuildRoadPosts()
    {
        var positions = new List<(double X, double Z)>();
        for (double z = -200; z <= 200; z += 25)
        {
            positions.Add((9.5, z));
            positions.Add((-9.5, z));
        }

        for (double z = -180; z <= 180; z += 20)
        {
            positions.Add((-27.5, z));
            positions.Add((-12.5, z));
        }

        var multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = BuildPostMesh(),
            InstanceCount = positions.Count,
        };
        for (int i = 0; i < positions.Count; i++)
        {
            var (x, z) = positions[i];
            multimesh.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3((float)x, (float)HeightAt(x, z), (float)z)));
        }

        return new MultiMeshInstance3D
        {
            Multimesh = multimesh,
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.7f },
        };
    }

    // Stĺpik 0.12 × 1.0 × 0.12 m so základňou v počiatku; tmavý pás je od 0.62 do 0.80 m.
    private static ArrayMesh BuildPostMesh()
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        var white = new Color(0.93f, 0.93f, 0.90f);
        var dark = new Color(0.12f, 0.12f, 0.13f);
        CarVisual.AddBox(tool, new Vector3(0, 0.31f, 0), new Vector3(0.06f, 0.31f, 0.06f), white);
        CarVisual.AddBox(tool, new Vector3(0, 0.71f, 0), new Vector3(0.06f, 0.09f, 0.06f), dark);
        CarVisual.AddBox(tool, new Vector3(0, 0.90f, 0), new Vector3(0.06f, 0.10f, 0.06f), white);
        return tool.Commit();
    }

    // Zóna je obdĺžnik v súradniciach x a z; vzdialenosť je od jeho najbližšieho bodu.
    private readonly record struct Zone(double X0, double X1, double Z0, double Z1)
    {
        public bool Contains(double x, double z) => x >= X0 && x <= X1 && z >= Z0 && z <= Z1;

        public double DistanceTo(double x, double z)
        {
            double dx = Math.Max(Math.Max(X0 - x, 0), x - X1);
            double dz = Math.Max(Math.Max(Z0 - z, 0), z - Z1);
            return Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
