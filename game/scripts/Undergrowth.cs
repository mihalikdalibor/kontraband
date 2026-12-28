using System;
using System.Collections.Generic;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Podrast lesa: papraď, kríky, burina, žihľava, suché konáre, kamene, pne, ležiace kmene, na lúke trsy trávy a drobné kamene
// a pri ceste lieskové kry, húštiny, kríky a mladé stromy (modely z game/assets/trees cez TreeModels).
// Rozmiestnenie je z pevného hashu (žiadna náhoda): po blokoch 10 × 10 m sa pre každý druh vyberie podľa hustoty niekoľko
// miest, ktoré sa ešte skontrolujú (les alebo lúka, vzdialenosť od cesty a stromov, blato). Veci sa zoskupia do buniek 16 × 16 m
// a sietí; každá skupina je jeden MultiMeshInstance3D, ktorý sa kreslí iba do svojho dosahu. Pevné veci (veľké kamene,
// pne, kmene) majú aj teleso na kolíziu ako stromy a prekážku pre kolesá v jadre (Vehicle.Obstacles). V --headless sa vytvoria iba tie telesá.
public partial class Undergrowth : Node3D
{
    private const double CellSize = 16;
    private const double BlockSize = 10;
    // Podrast je v lese od západnej hranice oblasti po východný okraj, kde sa les mení na skúšobnú dráhu, a na sever aj juh po okraj stromov.
    private const double WestLimit = -199;
    private const double EastLimit = -97;
    private const double ZLimit = 192;
    // Vzdialenosť od osi cesty (m): bežný podrast, burina od do, kamienky a pevné veci.
    private const double NearestPlant = 2.6;
    private const double NearestShrub = 3;
    private const double WeedNear = 2.3;
    private const double WeedFar = 4;
    private const double NearestPebble = 1.05;
    private const double NearestSolid = 4.5;
    private const double TreeClearance = 1.5;
    // Druhy s RoadBoost sú pri okraji cesty hustejšie: plná hustota do RoadBoostFull od osi cesty, od tam sa do RoadBoostEnd znižuje.
    private const double RoadBoostFull = 7;
    private const double RoadBoostEnd = 12;
    // Váha lúky nad touto hodnotou je lúka; blato nad touto hodnotou podrast nepustí.
    private const double MeadowThreshold = 0.5;
    private const double MaxMud = 0.25;
    // Kamienky na lúke sú menšie než v lese.
    private const double MeadowPebbleMin = 0.05;
    private const double MeadowPebbleMax = 0.15;
    private const int FernGroupSize = 3;
    private const double FernGroupRadius = 1.1;
    private const float RangeMargin = 0.1f;
    // Rezerva obalu na vietor (m): najväčší výkyv = wind_strength · 6 (najväčší tlak) · 1,4 (rezerva nad pozdĺžnym výkyvom 1,3)
    // · 1,33 (najväčšia dĺžka smeru a bočného výkyvu). Kry a mladé stromy majú kôru a lístie so silou 0,1 (≈ 1,1 m),
    // malé rastliny 0,03 (≈ 0,35 m).
    private const float WindMarginTree = 1.1f;
    private const float WindMarginPlant = 0.35f;
    private const uint SolidLayer = 2;
    private const GeometryInstance3D.VisibilityRangeFadeModeEnum FadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
    private const string Root = "res://assets/undergrowth";
    private const string FoliagePath = "res://shaders/foliage.gdshader";

    private enum Kind
    {
        Fern,
        Shrub,
        Weed,
        Nettle,
        Branches,
        Pebble,
        Boulder,
        Stump,
        Trunk,
        MeadowGrass,
        Hazel,
        Thicket,
        Bush,
        Sapling,
        YoungBeech,
    }

    // Druh podrastu: sieť z glTF (priečinok a názvy uzlov), hustota na 100 m², veľkosť (mierka, alebo najdlhší rozmer v m, ak je BySize),
    // zapustenie do zeme ako podiel výšky, sklon podľa zeme (0 stojí zvisle, 1 sleduje svah), dosah kreslenia a vlastnosti.
    // Brighten zosvetlí materiál z glTF (1 = bez zmeny), lebo mokré kamene a drevo sú v textúrach tmavšie než na referencii.
    // Species je druh z game/assets/trees (kríky a mladé stromy): sieť aj materiály kôry a lístia dá TreeModels, päta kmeňa je
    // v počiatku siete a Folder a Meshes sa nepoužijú. RoadBoost je o koľko viac je druhu pri okraji cesty než v lese (0 rovnako,
    // 1 dvojnásobok); rate je hustota pri okraji a v lese sa zníži na rate / (1 + RoadBoost).
    private sealed record Spec(
        string Folder,
        string[] Meshes,
        double Rate,
        double SizeMin,
        double SizeMax,
        bool BySize,
        double EmbedMin,
        double EmbedMax,
        double Align,
        float Range,
        bool Solid,
        bool Shadows,
        float PlantHeight,
        float Brighten = 1,
        TreeSpecies? Species = null,
        double RoadBoost = 0);

    private static readonly Spec[] Specs =
    [
        new("fern_02", ["fern_02_a", "fern_02_b", "fern_02_c", "fern_02_d"], 5, 1.1, 1.9, false, 0, 0.05, 0.3, 60, false, false, 0.4f, RoadBoost: 0.6),
        new("shrub_03", ["shrub_03_a", "shrub_03_b", "shrub_03_c", "shrub_03_d"], 1, 1.5, 3, false, 0, 0.05, 0.3, 60, false, false, 0.4f, RoadBoost: 0.6),
        new("weed_plant_02", ["weed_plant_02_a_LOD0", "weed_plant_02_b_LOD0", "weed_plant_02_c_LOD0", "weed_plant_02_d_LOD0", "weed_plant_02_e_LOD0"], 2, 2.5, 4.5, false, 0, 0.05, 0.3, 45, false, false, 0.07f),
        new("nettle_plant", ["nettle_plant_medium_a_LOD0", "nettle_plant_medium_b_LOD0", "nettle_plant_tall_a_LOD0", "nettle_plant_tall_b_LOD0"], 0.5, 3, 5, false, 0, 0.05, 0.3, 45, false, false, 0.2f),
        new("dry_branches_medium_01", ["dry_branches_medium_01_a", "dry_branches_medium_01_b", "dry_branches_medium_01_c"], 1.5, 0.8, 1.3, false, 0.15, 0.3, 0.9, 45, false, false, 0, 1.3f),
        new("rock_moss_set_01", ["rock_moss_set_01_rock01", "rock_moss_set_01_rock02", "rock_moss_set_01_rock03", "rock_moss_set_01_rock05"], 1.5, 0.06, 0.25, true, 0.15, 0.3, 0.8, 45, false, false, 0, 1.3f),
        new("rock_moss_set_02", ["rock_moss_set_02_rock07", "rock_moss_set_02_rock08", "rock_moss_set_02_rock09", "rock_moss_set_02_rock11", "rock_moss_set_02_rock12"], 0.15, 0.4, 0.9, true, 0.15, 0.3, 0.7, 110, true, true, 0, 1.4f),
        new("tree_stump_01", ["tree_stump_01"], 0.12, 0.5, 0.9, true, 0.15, 0.3, 0.5, 110, true, true, 0, 1.2f),
        new("dead_tree_trunk", ["dead_tree_trunk"], 0.05, 0.9, 1.5, false, 0.25, 0.4, 0.9, 110, true, true, 0, 1.5f),
        new("grass_medium_01", ["grass_medium_01_tall_a_LOD0", "grass_medium_01_tall_b_LOD0", "grass_medium_01_tall_c_LOD0", "grass_medium_01_mid_b_LOD0", "grass_medium_01_mid_c_LOD0"], 6, 1.3, 2.2, false, 0, 0.05, 0.3, 45, false, false, 0.3f),
        ShrubSpec(TreeSpecies.Hazel, 0.4, 30, 0.4),
        ShrubSpec(TreeSpecies.Thicket, 0.3, 30, 0),
        ShrubSpec(TreeSpecies.Bush, 0.3, 30, 0.4),
        ShrubSpec(TreeSpecies.Sapling, 0.3, 40, 0.5),
        ShrubSpec(TreeSpecies.YoungBeech, 0.2, 40, 0.3),
    ];

    // Kry a mladé stromy: mierka 0.7 až 1.2, päta kmeňa sa zapustí do zeme o 0 až 1 % výšky, sklon podľa svahu z pätiny.
    private static Spec ShrubSpec(TreeSpecies species, double rate, float range, double roadBoost) =>
        new(species.Name, [species.Name], rate, 0.7, 1.2, false, 0, 0.01, 0.2, range, false, false, (float)species.ModelHeight, 1, species, roadBoost);

    // Rastliny s alfa výrezom idú cez foliage.gdshader.
    private static bool IsFoliage(Kind kind) => kind is Kind.Fern or Kind.Shrub or Kind.Weed or Kind.Nettle or Kind.MeadowGrass;

    private readonly DeformableGround _ground;
    private readonly IReadOnlyList<TreeSpot> _trees;
    private readonly bool _visual;
    private readonly Dictionary<(Kind Kind, int Variant), Mesh> _meshes = new();
    private readonly Dictionary<Kind, Material> _materials = new();
    private readonly List<Placement> _placements = new();
    private readonly List<SolidShape> _solids = new();
    private Shader? _foliage;
    private TreeModels? _treeModels;
    // Uzly skupín s dosahom kreslenia a ich základný dosah z druhu; ApplyQuality ho násobí PlantRange.
    private readonly List<(MultiMeshInstance3D Node, float Range)> _ranged = new();

    // Podklady sa načítajú tu, nie v _Ready, aby chyba prišla do Main a Main ju ohlási po slovensky.
    public Undergrowth(DeformableGround ground, IReadOnlyList<TreeSpot> trees)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(trees);
        _ground = ground;
        _trees = trees;
        _visual = DisplayServer.GetName() != "headless";
        Generate();
        if (_visual)
        {
            BuildVisuals();
        }

        BuildCollisions();
    }

    // Počet vecí, ktoré majú teleso na kolíziu (veľké kamene, pne, ležiace kmene).
    public int SolidCount { get; private set; }

    // Počet vecí podrastu spolu.
    public int ItemCount => _placements.Count;

    // Polohy pevných vecí (kamene, pne, kmene) v osiach sveta; skúška vzhľadu z nich overuje odstup od cesty a od lúky.
    internal IReadOnlyList<Vector3> SolidOrigins
    {
        get
        {
            var origins = new List<Vector3>();
            foreach (var placement in _placements)
            {
                if (Specs[(int)placement.Kind].Solid)
                {
                    origins.Add(placement.Transform.Origin);
                }
            }

            return origins;
        }
    }

    // Opis pevnej veci, z ktorého sa odvodí tvar v Jolte aj v jadre. Frame je ortonormálna báza tvaru (stĺpce sú jeho osi X, Y, Z vo svete),
    // Half polovičné rozmery v týchto osiach: Ellipsoid elipsoid s tromi polosami (X, Y, Z; guľa, ak sú rovnaké), Box kváder, Stump zvislý
    // valec (polomer, polovica výšky, polomer, os Y), Log ležiaci valec (polovica dĺžky, polomer, polomer, os X). Stone je kameň, inak drevo.
    internal readonly record struct SolidShape(ObstacleShape Shape, bool Stone, Vector3 Centre, Basis Frame, Vector3 Half);

    // Opisy pevných vecí v poradí rozmiestnenia, rovnaké v hre aj v --headless.
    internal IReadOnlyList<SolidShape> Solids => _solids;

    // Jedno rozmiestnené miesto: druh, sieť, poloha a natočenie (mierka je v báze), veľkosť siete a jej obal na výpočet obalu skupiny.
    private readonly record struct Placement(Kind Kind, int Variant, Transform3D Transform, Aabb Box);

    private void Generate()
    {
        var placedSolids = new List<(double X, double Z, double Radius)>();
        int blocksX = (int)Math.Ceiling((EastLimit - TestTrack.GridOrigin) / BlockSize);
        int blocksZ = (int)Math.Ceiling(2 * (ZLimit + 4) / BlockSize);
        double firstZ = -(ZLimit + 4);
        for (int bz = 0; bz < blocksZ; bz++)
        {
            for (int bx = 0; bx < blocksX; bx++)
            {
                double x0 = TestTrack.GridOrigin + bx * BlockSize;
                double z0 = firstZ + bz * BlockSize;
                for (int k = 0; k < Specs.Length; k++)
                {
                    var kind = (Kind)k;
                    var spec = Specs[k];
                    if (!_visual && !spec.Solid)
                    {
                        continue;
                    }

                    // Papraď rastie v skupinách: hustota sa delí na skupiny a každá dá FernGroupSize papradí okolo svojho stredu.
                    bool grouped = kind == Kind.Fern;
                    double rate = (grouped ? spec.Rate / FernGroupSize : spec.Rate) * (1 + spec.RoadBoost);
                    int count = (int)Math.Floor(rate) + (GrassField.Hash01(bx, bz, k, 100) < rate - Math.Floor(rate) ? 1 : 0);
                    for (int i = 0; i < count; i++)
                    {
                        double x = x0 + BlockSize * GrassField.Hash01(bx, bz, k * 64 + i * 8, 1);
                        double z = z0 + BlockSize * GrassField.Hash01(bx, bz, k * 64 + i * 8, 2);
                        if (!grouped)
                        {
                            TryPlace(kind, x, z, bx, bz, k * 64 + i * 8, placedSolids);
                            continue;
                        }

                        for (int m = 0; m < FernGroupSize; m++)
                        {
                            int id = k * 64 + i * 8 + m;
                            double angle = Math.PI * 2 * GrassField.Hash01(bx, bz, id, 3);
                            double radius = FernGroupRadius * Math.Sqrt(GrassField.Hash01(bx, bz, id, 4));
                            TryPlace(kind, x + Math.Cos(angle) * radius, z + Math.Sin(angle) * radius, bx, bz, id, placedSolids);
                        }
                    }
                }
            }
        }
    }

    // Skontroluje miesto podľa pravidiel druhu a ak vyhovuje, pridá ho do zoznamu.
    private void TryPlace(Kind kind, double x, double z, int bx, int bz, int id, List<(double X, double Z, double Radius)> placedSolids)
    {
        if (x < WestLimit || x > EastLimit || Math.Abs(z) > ZLimit)
        {
            return;
        }

        var spec = Specs[(int)kind];
        double u = x - ForestArea.RoadCentre(z);
        double axis = Math.Abs(u);
        bool meadow = ForestArea.MeadowAt(x, z) > MeadowThreshold;
        // Na lúke sú iba trsy trávy a kamienky, v lese všetko okrem trsov.
        if (meadow ? kind is not (Kind.MeadowGrass or Kind.Pebble) : kind == Kind.MeadowGrass)
        {
            return;
        }

        bool fits = kind switch
        {
            Kind.Weed => axis >= WeedNear && axis <= WeedFar,
            Kind.Pebble => axis >= NearestPebble,
            Kind.Boulder or Kind.Stump or Kind.Trunk => axis >= NearestSolid,
            Kind.Hazel or Kind.Thicket or Kind.Bush or Kind.Sapling or Kind.YoungBeech => axis >= NearestShrub,
            _ => axis >= NearestPlant,
        };
        if (!fits || ForestArea.MixAt(x, z).Mud > MaxMud)
        {
            return;
        }

        // Hustota pri okraji cesty je (1 + RoadBoost)-násobná; ďalej od cesty sa časť miest vyradí.
        if (spec.RoadBoost > 0)
        {
            double t = Math.Clamp((axis - RoadBoostFull) / (RoadBoostEnd - RoadBoostFull), 0, 1);
            double edge = 1 - t * t * (3 - 2 * t);
            if (GrassField.Hash01(bx, bz, id, 14) >= (1 + spec.RoadBoost * edge) / (1 + spec.RoadBoost))
            {
                return;
            }
        }

        // Kmeň kra ani mladého stromu nesmie ležať v kmeni stromu.
        if (spec.Species != null && NearTree(x, z, TreeClearance))
        {
            return;
        }

        int variant = Math.Min((int)(GrassField.Hash01(bx, bz, id, 13) * spec.Meshes.Length), spec.Meshes.Length - 1);
        var mesh = MeshFor(kind, variant);
        var box = mesh.GetAabb();
        double sizeT = GrassField.Hash01(bx, bz, id, 11);
        double scale;
        if (spec.BySize)
        {
            double target = meadow && kind == Kind.Pebble
                ? MeadowPebbleMin + (MeadowPebbleMax - MeadowPebbleMin) * sizeT
                : spec.SizeMin + (spec.SizeMax - spec.SizeMin) * sizeT;
            scale = target / Math.Max(box.Size.X, box.Size.Z);
        }
        else
        {
            scale = spec.SizeMin + (spec.SizeMax - spec.SizeMin) * sizeT;
        }

        if (spec.Solid)
        {
            double radius = 0.5 * Math.Max(box.Size.X, box.Size.Z) * scale;
            if (NearTree(x, z, TreeClearance) || OverlapsSolid(placedSolids, x, z, radius))
            {
                return;
            }

            placedSolids.Add((x, z, radius));
        }

        var sample = _ground.Sample(x, z);
        var normal = GodotConvert.ToGodot(sample.Normal);
        double embed = spec.EmbedMin + (spec.EmbedMax - spec.EmbedMin) * GrassField.Hash01(bx, bz, id, 12);
        double yaw = Math.PI * 2 * GrassField.Hash01(bx, bz, id, 10);
        // Kry a mladé stromy majú pätu kmeňa v počiatku siete (listy siahajú aj pod ňu), ostatné veci dno obalu.
        double bottom = spec.Species != null ? 0 : box.Position.Y;
        var transform = Orient(new Vector3((float)x, (float)sample.Height, (float)z), normal, spec.Align, yaw, scale, box, embed, bottom);
        _placements.Add(new Placement(kind, variant, transform, box));
    }

    private bool NearTree(double x, double z, double clearance)
    {
        foreach (var tree in _trees)
        {
            double dx = tree.X - x;
            double dz = tree.Z - z;
            double reach = clearance + tree.Radius;
            if (dx * dx + dz * dz < reach * reach)
            {
                return true;
            }
        }

        return false;
    }

    private static bool OverlapsSolid(List<(double X, double Z, double Radius)> solids, double x, double z, double radius)
    {
        foreach (var solid in solids)
        {
            double dx = solid.X - x;
            double dz = solid.Z - z;
            double reach = solid.Radius + radius;
            if (dx * dx + dz * dz < reach * reach)
            {
                return true;
            }
        }

        return false;
    }

    // Poloha na zemi, náklon podľa sklonu zeme (align 0 až 1), otočenie okolo zvislej osi a mierka. Dno siete (bottom, výška v osiach
    // siete) sa zdvihne na zem a zapustí o embed výšky obalu.
    private static Transform3D Orient(Vector3 ground, Vector3 normal, double align, double yaw, double scale, Aabb box, double embed, double bottom)
    {
        var up = Vector3.Up.Lerp(normal, (float)align).Normalized();
        var axis = Vector3.Up.Cross(up);
        var tilt = axis.LengthSquared() < 1e-10f
            ? Basis.Identity
            : new Basis(axis.Normalized(), Mathf.Acos(Mathf.Clamp(Vector3.Up.Dot(up), -1f, 1f)));
        var basis = tilt * new Basis(Vector3.Up, (float)yaw) * Basis.FromScale(new Vector3((float)scale, (float)scale, (float)scale));
        double lift = (-bottom - embed * box.Size.Y) * scale;
        return new Transform3D(basis, ground + up * (float)lift);
    }

    // Sieť druhu a variantu z glTF; načíta sa raz.
    private Mesh MeshFor(Kind kind, int variant)
    {
        if (_meshes.TryGetValue((kind, variant), out var cached))
        {
            return cached;
        }

        var spec = Specs[(int)kind];
        if (spec.Species != null)
        {
            _treeModels ??= new TreeModels();
            _meshes[(kind, 0)] = _treeModels.Lod0(spec.Species);
            return _meshes[(kind, 0)];
        }

        string path = $"{Root}/{spec.Folder}/{spec.Folder}.gltf";
        var scene = GD.Load<PackedScene>(path)
            ?? throw new InvalidOperationException($"Podklad {path} sa nedá načítať; spusti hru cez spusti.sh, ktorý podklady naimportuje.");
        var root = scene.Instantiate<Node3D>();
        try
        {
            // Jeden súbor drží všetky varianty vedľa seba; berie sa iba sieť, poloha uzla sa zahodí.
            for (int i = 0; i < spec.Meshes.Length; i++)
            {
                string name = spec.Meshes[i];
                var node = root.FindChild(name, true, false) as MeshInstance3D;
                _meshes[(kind, i)] = node?.Mesh
                    ?? throw new InvalidOperationException($"Podklad {path} neobsahuje sieť {name}.");
            }
        }
        finally
        {
            root.Free();
        }

        return _meshes[(kind, variant)];
    }

    // Materiál druhu: rastliny majú alfa výrez z textúr v priečinku podkladu (foliage.gdshader), ostatné veci materiál z glTF,
    // ktorý sa zosvetlí o Brighten. Null znamená materiál siete bez zmeny.
    private Material? MaterialFor(Kind kind)
    {
        var spec = Specs[(int)kind];
        if (!IsFoliage(kind) && spec.Brighten == 1)
        {
            return null;
        }

        if (_materials.TryGetValue(kind, out var cached))
        {
            return cached;
        }

        Material material;
        if (IsFoliage(kind))
        {
            _foliage ??= GD.Load<Shader>(FoliagePath)
                ?? throw new InvalidOperationException($"Shader {FoliagePath} sa nedá načítať.");
            var shader = new ShaderMaterial { Shader = _foliage };
            shader.SetShaderParameter("albedo_tex", LoadTexture(spec.Folder, "diff_1k.png"));
            shader.SetShaderParameter("normal_tex", LoadTexture(spec.Folder, "nor_gl_1k.jpg"));
            shader.SetShaderParameter("arm_tex", LoadTexture(spec.Folder, "arm_1k.jpg"));
            shader.SetShaderParameter("plant_height", spec.PlantHeight);
            material = shader;
        }
        else
        {
            var source = MeshFor(kind, 0).SurfaceGetMaterial(0) as BaseMaterial3D
                ?? throw new InvalidOperationException($"Sieť {spec.Folder} nemá materiál z glTF.");
            var lifted = (BaseMaterial3D)source.Duplicate();
            lifted.AlbedoColor = new Color(spec.Brighten, spec.Brighten, spec.Brighten);
            material = lifted;
        }

        _materials[kind] = material;
        return material;
    }

    private static Texture2D LoadTexture(string folder, string suffix)
    {
        string path = $"{Root}/{folder}/{folder}_{suffix}";
        return GD.Load<Texture2D>(path)
            ?? throw new InvalidOperationException($"Podklad {path} sa nedá načítať; spusti hru cez spusti.sh, ktorý podklady naimportuje.");
    }

    // Veci sa zoskupia po bunkách a sieťach a každá skupina je jeden MultiMesh.
    private void BuildVisuals()
    {
        var groups = new Dictionary<(int Cx, int Cz, Kind Kind, int Variant), List<Placement>>();
        foreach (var placement in _placements)
        {
            var origin = placement.Transform.Origin;
            int cx = (int)Math.Floor((origin.X - TestTrack.GridOrigin) / CellSize);
            int cz = (int)Math.Floor((origin.Z - TestTrack.GridOrigin) / CellSize);
            var key = (cx, cz, placement.Kind, placement.Variant);
            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<Placement>();
                groups[key] = list;
            }

            list.Add(placement);
        }

        foreach (var (key, list) in groups)
        {
            AddGroup(key.Kind, key.Variant, list);
        }
    }

    private void AddGroup(Kind kind, int variant, List<Placement> items)
    {
        var spec = Specs[(int)kind];
        // Uzol stojí v strede svojich vecí, aby dosah kreslenia sedel s ich polohou.
        var centre = Vector3.Zero;
        foreach (var item in items)
        {
            centre += item.Transform.Origin;
        }

        centre /= items.Count;
        var buffer = new float[items.Count * 12];
        Aabb bounds = default;
        bool first = true;
        for (int i = 0; i < items.Count; i++)
        {
            var transform = items[i].Transform;
            var basis = transform.Basis;
            var origin = transform.Origin - centre;
            int o = i * 12;
            buffer[o] = basis.Row0.X;
            buffer[o + 1] = basis.Row0.Y;
            buffer[o + 2] = basis.Row0.Z;
            buffer[o + 3] = origin.X;
            buffer[o + 4] = basis.Row1.X;
            buffer[o + 5] = basis.Row1.Y;
            buffer[o + 6] = basis.Row1.Z;
            buffer[o + 7] = origin.Y;
            buffer[o + 8] = basis.Row2.X;
            buffer[o + 9] = basis.Row2.Y;
            buffer[o + 10] = basis.Row2.Z;
            buffer[o + 11] = origin.Z;
            var box = items[i].Box;
            for (int corner = 0; corner < 8; corner++)
            {
                var point = new Transform3D(basis, origin) * box.GetEndpoint(corner);
                bounds = first ? new Aabb(point, Vector3.Zero) : bounds.Expand(point);
                first = false;
            }
        }

        var multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = MeshFor(kind, variant),
            InstanceCount = items.Count,
            Buffer = buffer,
        };
        var node = new MultiMeshInstance3D
        {
            Multimesh = multimesh,
            Position = centre,
            // Vietor hýbe vrcholmi: kry a mladé stromy (materiály stromov) majú väčšiu rezervu než malé rastliny.
            CustomAabb = bounds.Grow(spec.Species is not null ? WindMarginTree : WindMarginPlant),
            CastShadow = spec.Shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = spec.Range,
            VisibilityRangeEndMargin = spec.Range * RangeMargin,
            VisibilityRangeFadeMode = FadeMode,
        };
        node.MaterialOverride = MaterialFor(kind);
        _ranged.Add((node, spec.Range));

        AddChild(node);
    }

    // Kvalita (F3): dosah kreslenia každej skupiny sa násobí PlantRange z úrovne; skupiny sa nestavajú nanovo.
    public void ApplyQuality(GraphicsLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);
        foreach (var (node, range) in _ranged)
        {
            float end = (float)(range * level.PlantRange);
            node.VisibilityRangeEnd = end;
            node.VisibilityRangeEndMargin = end * RangeMargin;
        }
    }

    // Pevná vec je teleso na vrstve stromov: auto na ňu naráža, lúč kamery ju ignoruje. Každá vec má jeden opis (SolidShape),
    // z ktorého sa odvodí tvar v Jolte (teleso) aj v jadre (Obstacle, po ňom chodia kolesá), takže sa nemôžu rozísť.
    // Tvar: kameň elipsoid, peň valec, ležiaci kmeň valec, inak kváder.
    private void BuildCollisions()
    {
        foreach (var placement in _placements)
        {
            if (!Specs[(int)placement.Kind].Solid)
            {
                continue;
            }

            var solid = Describe(placement);
            _solids.Add(solid);
            AddChild(CreateBody(solid));
            SolidCount++;
        }
    }

    // Kameň je elipsoid vpísaný do obalu siete: vodorovné polosi sú BoulderFit-násobok polovice obalu, zvislá je celá polovica výšky.
    // Dôvod: obal je kváder, ale viditeľný kameň je okrúhly a nižší. Merané na všetkých 13 sieťach kameňov (odchýlka od viditeľného vrchu
    // siete, stredná kvadratická): kváder sa líši o 54 až 81 % výšky kameňa, elipsoid s týmto pomerom o 23 až 36 %. Kváder tvoril neviditeľný
    // múr, o ktorý sa auto rázne zastavilo skôr, než sa ho kolesá dotkli.
    private const float BoulderFit = 0.9f;

    // Opis pevnej veci z jej rozmiestnenia: stred obalu, jeho báza a rozmery po mierke.
    private static SolidShape Describe(Placement placement)
    {
        var transform = placement.Transform;
        float scale = transform.Basis.Scale.X;
        var size = placement.Box.Size * scale;
        var centre = transform * placement.Box.GetCenter();
        var frame = transform.Basis.Orthonormalized();
        switch (placement.Kind)
        {
            case Kind.Boulder:
                return new SolidShape(ObstacleShape.Ellipsoid, true, centre, frame,
                    new Vector3(BoulderFit * size.X * 0.5f, size.Y * 0.5f, BoulderFit * size.Z * 0.5f));
            case Kind.Stump:
                // Obálka zahŕňa korene, samotný peň je užší.
                float stumpRadius = 0.5f * 0.7f * (size.X + size.Z) / 2;
                return new SolidShape(ObstacleShape.Stump, false, centre, frame, new Vector3(stumpRadius, size.Y * 0.5f, stumpRadius));
            default:
                return DescribeTrunk(centre, frame, size);
        }
    }

    // Ležiaci kmeň je valec, ak je najdlhší rozmer obalu aspoň 3-krát väčší než oba ostatné a tie sa líšia najviac 1,4-krát:
    // os valca je najdlhší rozmer (v jadre miestna X, preto sa osi bázy otočia cyklicky), polomer je štvrtina súčtu dvoch kratších.
    private static SolidShape DescribeTrunk(Vector3 centre, Basis frame, Vector3 size)
    {
        int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        float length = size[axis];
        float first = size[(axis + 1) % 3];
        float second = size[(axis + 2) % 3];
        if (length >= 3 * Math.Max(first, second) && Math.Max(first, second) <= 1.4f * Math.Min(first, second))
        {
            float radius = (first + second) / 4;
            var axes = new Basis(AxisOf(frame, axis), AxisOf(frame, (axis + 1) % 3), AxisOf(frame, (axis + 2) % 3));
            return new SolidShape(ObstacleShape.Log, false, centre, axes, new Vector3(length * 0.5f, radius, radius));
        }

        return new SolidShape(ObstacleShape.Box, false, centre, frame, size * 0.5f);
    }

    private static Vector3 AxisOf(Basis basis, int axis) => axis switch
    {
        0 => basis.Column0,
        1 => basis.Column1,
        _ => basis.Column2,
    };

    // Body jednotkovej gule pre elipsoid v Jolte: dvakrát rozdelený dvadsaťsten (12 → 42 → 162 bodov), postavený tak, že bod (0, 1, 0)
    // je medzi nimi, takže vrch elipsoidu je presný. Počíta sa raz.
    private const int EllipsoidSubdivisions = 2;
    private static readonly Vector3[] EllipsoidPoints = BuildEllipsoidPoints();

    private static Vector3[] BuildEllipsoidPoints()
    {
        float golden = (1 + MathF.Sqrt(5)) / 2;
        var points = new List<Vector3>
        {
            new(-1, golden, 0), new(1, golden, 0), new(-1, -golden, 0), new(1, -golden, 0),
            new(0, -1, golden), new(0, 1, golden), new(0, -1, -golden), new(0, 1, -golden),
            new(golden, 0, -1), new(golden, 0, 1), new(-golden, 0, -1), new(-golden, 0, 1),
        };
        for (int i = 0; i < points.Count; i++)
        {
            points[i] = points[i].Normalized();
        }

        var faces = new List<(int A, int B, int C)>
        {
            (0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11), (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
            (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9), (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1),
        };
        for (int level = 0; level < EllipsoidSubdivisions; level++)
        {
            var middles = new Dictionary<(int, int), int>();
            int Middle(int a, int b)
            {
                var key = a < b ? (a, b) : (b, a);
                if (!middles.TryGetValue(key, out int index))
                {
                    index = points.Count;
                    points.Add(((points[a] + points[b]) * 0.5f).Normalized());
                    middles[key] = index;
                }

                return index;
            }

            var next = new List<(int A, int B, int C)>(faces.Count * 4);
            foreach (var (a, b, c) in faces)
            {
                int ab = Middle(a, b);
                int bc = Middle(b, c);
                int ca = Middle(c, a);
                next.Add((a, ab, ca));
                next.Add((b, bc, ab));
                next.Add((c, ca, bc));
                next.Add((ab, bc, ca));
            }

            faces = next;
        }

        return points.ToArray();
    }

    // Teleso v Jolte z opisu veci. Valec v Jolte má os Y, kmeň v jadre os X, preto sa jeho tvar otočí o −90° okolo Z.
    internal static StaticBody3D CreateBody(SolidShape solid)
    {
        var node = new CollisionShape3D();
        switch (solid.Shape)
        {
            case ObstacleShape.Ellipsoid:
                // Jolt nemá elipsoid: obal je konvexný mnohosten z bodov jednotkovej gule (EllipsoidPoints) roztiahnutých na polosi.
                var points = new Vector3[EllipsoidPoints.Length];
                for (int i = 0; i < points.Length; i++)
                {
                    points[i] = EllipsoidPoints[i] * solid.Half;
                }

                node.Shape = new ConvexPolygonShape3D { Points = points };
                break;
            case ObstacleShape.Box:
                node.Shape = new BoxShape3D { Size = solid.Half * 2 };
                break;
            case ObstacleShape.Stump:
                node.Shape = new CylinderShape3D { Radius = solid.Half.X, Height = solid.Half.Y * 2 };
                break;
            default:
                node.Shape = new CylinderShape3D { Radius = solid.Half.Y, Height = solid.Half.X * 2 };
                node.Basis = new Basis(Vector3.Back, -Mathf.Pi / 2);
                break;
        }

        var body = new StaticBody3D
        {
            Position = solid.Centre,
            Basis = solid.Frame,
            CollisionLayer = SolidLayer,
            CollisionMask = 0,
        };
        body.AddChild(node);
        return body;
    }

    // Prekážka pre jadro z opisu veci; drevo (pne, kmene) a kameň majú rôzne trenie.
    internal static Obstacle ToObstacle(SolidShape solid, double wood, double stone) =>
        new(solid.Shape, GodotConvert.ToCore(solid.Centre), GodotConvert.ToCore(solid.Half), GodotConvert.ToCore(solid.Frame.GetRotationQuaternion()), solid.Stone ? stone : wood);

    // Pole prekážok jadra zo všetkých pevných vecí a vecí navyše (skúška); pole je nemenné, takže zmena trenia ho staví nanovo.
    internal ObstacleField BuildField(double wood, double stone, IReadOnlyList<SolidShape>? extra = null)
    {
        var obstacles = new List<Obstacle>(_solids.Count + (extra?.Count ?? 0));
        foreach (var solid in _solids)
        {
            obstacles.Add(ToObstacle(solid, wood, stone));
        }

        if (extra is not null)
        {
            foreach (var solid in extra)
            {
                obstacles.Add(ToObstacle(solid, wood, stone));
            }
        }

        return new ObstacleField(obstacles);
    }
}
