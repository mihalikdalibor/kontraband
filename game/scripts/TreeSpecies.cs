using System;
using System.Collections.Generic;
using Godot;

namespace Kontraband.Game;

// Druh stromu alebo kríka z game/assets/trees: názov súboru glTF (uzly <názov>_lod0 a <názov>_lod1), výška modelu v metroch,
// textúry kôry (farba a normála) a lístia (farba; názvy súborov v priečinku podkladu), farba, ktorou sa násobia biele listy,
// a výška koruny v osiach siete (od spodných po horné listy), podľa ktorej sa lístie tieni a hýbe vo vetre.
// Druh pre strom vyberá Pick z pevného hashu poradia.
public sealed record TreeSpecies(
    string Name,
    double ModelHeight,
    bool HasLod1,
    string BarkTexture,
    string BarkNormal,
    Color BarkTint,
    string? LeafTexture,
    Color LeafTint,
    float CrownBase,
    float CrownTop)
{
    // Strom na lúke alebo ďalej než 25 m od osi cesty môže byť aj plný smrek a jedľa; pri ceste sú iba štíhle druhy.
    private const double OpenDistance = 25;
    // Najväčší náklon kmeňa od zvislice (rad), 2°.
    private const double MaxTilt = 2 * Math.PI / 180;

    private static readonly Color Pale = new(0.82f, 0.81f, 0.78f);
    private static readonly Color Neutral = new(1, 1, 1);
    private static readonly Color Dark = new(0.8f, 0.78f, 0.74f);
    private static readonly Color Conifer = new(0.7f, 0.67f, 0.62f);

    public static readonly TreeSpecies Beech = new("beech", 11.9, true, "young_beech_bark.jpg", "young_beech_bark_normal.jpg", Pale,
        "leaves_ovate.webp", new Color(0.55f, 0.40f, 0.26f), 3.7f, 12.3f);
    public static readonly TreeSpecies Hornbeam = new("hornbeam", 8.8, true, "young_beech_bark.jpg", "young_beech_bark_normal.jpg", Pale,
        "leaves_ovate.webp", new Color(0.55f, 0.50f, 0.28f), 2.6f, 9.2f);
    public static readonly TreeSpecies Bare = new("bare", 8.75, true, "young_beech_bark.jpg", "young_beech_bark_normal.jpg", Pale,
        null, Neutral, 0, 1);
    public static readonly TreeSpecies Dead = new("dead", 7.7, true, "bark_pine.jpg", "bark_pine_normal.jpg", Dark,
        null, Neutral, 0, 1);
    public static readonly TreeSpecies Spruce = new("spruce", 16.6, true, "spruce_bark.jpg", "spruce_bark_normal.jpg", Conifer,
        "spruce_leaves.webp", new Color(0.74f, 0.76f, 0.66f), 0.8f, 17f);
    public static readonly TreeSpecies SpruceTall = new("spruce_tall", 16.6, true, "spruce_bark.jpg", "spruce_bark_normal.jpg", Conifer,
        "spruce_leaves.webp", new Color(0.74f, 0.76f, 0.66f), 3.7f, 17f);
    public static readonly TreeSpecies Fir = new("fir", 12.1, true, "fir_bark.jpg", "fir_bark_normal.jpg", Conifer,
        "fir_leaves.webp", new Color(0.74f, 0.76f, 0.66f), 0f, 12.6f);
    public static readonly TreeSpecies FirTall = new("fir_tall", 12.1, true, "fir_bark.jpg", "fir_bark_normal.jpg", Conifer,
        "fir_leaves.webp", new Color(0.74f, 0.76f, 0.66f), 2.3f, 12.6f);

    // Kríky a mladé stromy do podrastu (iba _lod0).
    public static readonly TreeSpecies Hazel = new("hazel", 3.5, false, "bark_smooth.jpg", "bark_smooth_normal.jpg", Neutral,
        "leaves_ovate.webp", new Color(0.50f, 0.44f, 0.28f), 0.2f, 3.6f);
    public static readonly TreeSpecies Thicket = new("thicket", 3.0, false, "bark_smooth.jpg", "bark_smooth_normal.jpg", Neutral,
        "leaves_small.webp", new Color(0.48f, 0.34f, 0.25f), -0.4f, 3.1f);
    public static readonly TreeSpecies Bush = new("bush", 2.4, false, "bark_smooth.jpg", "bark_smooth_normal.jpg", Neutral,
        "leaves_small.webp", new Color(0.54f, 0.50f, 0.27f), -0.4f, 2.5f);
    public static readonly TreeSpecies Sapling = new("sapling", 6.6, false, "young_beech_bark.jpg", "young_beech_bark_normal.jpg", Pale,
        "leaves_ovate.webp", new Color(0.50f, 0.42f, 0.29f), 1.8f, 6.7f);
    public static readonly TreeSpecies YoungBeech = new("young_beech", 4.95, false, "young_beech_bark.jpg", "young_beech_bark_normal.jpg", Pale,
        "young_beech_leaves.webp", new Color(1.05f, 0.78f, 0.6f), 1.1f, 5f);

    public bool HasLeaves => LeafTexture != null;

    // Druh stromu podľa pevného hashu poradia: buk 45 %, štíhly smrek 28 %, štíhla jedľa 10 %, hrab 8 %, holý strom 6 %, suchý 3 %.
    // Na otvorenom mieste sa polovica smrekov a jedlí zmení na plné koruny (smrek, jedľa).
    public static TreeSpecies Pick(int index, TreeSpot spot)
    {
        double roll = GrassField.Hash01(index, 0, 0, 31);
        TreeSpecies species;
        if (roll < 0.45)
        {
            species = Beech;
        }
        else if (roll < 0.73)
        {
            species = SpruceTall;
        }
        else if (roll < 0.83)
        {
            species = FirTall;
        }
        else if (roll < 0.91)
        {
            species = Hornbeam;
        }
        else if (roll < 0.97)
        {
            species = Bare;
        }
        else
        {
            species = Dead;
        }

        if ((species == SpruceTall || species == FirTall) && IsOpen(spot) && GrassField.Hash01(index, 0, 0, 32) < 0.5)
        {
            species = species == SpruceTall ? Spruce : Fir;
        }

        return species;
    }

    // Báza stromu: rovnomerná mierka tak, aby model mal výšku stromu, natočenie okolo zvislej osi a náklon do 2° do náhodnej strany;
    // všetko z pevného hashu poradia.
    public Basis BasisFor(int index, double height)
    {
        float scale = (float)(height / ModelHeight);
        double yaw = 2 * Math.PI * GrassField.Hash01(index, 0, 0, 33);
        double tilt = MaxTilt * GrassField.Hash01(index, 0, 0, 34);
        double tiltDirection = 2 * Math.PI * GrassField.Hash01(index, 0, 0, 35);
        var axis = new Vector3((float)Math.Cos(tiltDirection), 0, (float)Math.Sin(tiltDirection));
        return new Basis(axis, (float)tilt) * new Basis(Vector3.Up, (float)yaw) * Basis.FromScale(new Vector3(scale, scale, scale));
    }

    private static bool IsOpen(TreeSpot spot) =>
        ForestArea.MeadowAt(spot.X, spot.Z) > 0.5 || Math.Abs(spot.X - ForestArea.RoadCentre(spot.Z)) > OpenDistance;
}

// Siete a materiály druhov stromov. Každý druh sa načíta raz; kôra a lístie majú materiál priamo na plochách siete
// (plocha s materiálom „leaves“ je lístie, ostatné je kôra), takže ten istý materiál majú stojaci strom v MultiMesh aj padajúci strom.
public sealed class TreeModels
{
    private const string Root = "res://assets/trees";
    private const string BarkShaderPath = "res://shaders/bark.gdshader";
    private const string LeavesShaderPath = "res://shaders/leaves.gdshader";
    private const string LeavesSurface = "leaves";

    private readonly Dictionary<TreeSpecies, Model> _models = new();
    private Shader? _barkShader;
    private Shader? _leavesShader;

    public Mesh Lod0(TreeSpecies species) => Get(species).Lod0;

    // Sieť pre veľkú vzdialenosť; null, ak druh má iba _lod0.
    public Mesh? Lod1(TreeSpecies species) => Get(species).Lod1;

    private Model Get(TreeSpecies species)
    {
        ArgumentNullException.ThrowIfNull(species);
        if (!_models.TryGetValue(species, out var model))
        {
            model = Load(species);
            _models[species] = model;
        }

        return model;
    }

    private Model Load(TreeSpecies species)
    {
        string path = $"{Root}/{species.Name}.gltf";
        var scene = GD.Load<PackedScene>(path)
            ?? throw new InvalidOperationException($"Podklad {path} sa nedá načítať; spusti hru cez spusti.sh, ktorý podklady naimportuje.");
        var root = scene.Instantiate<Node3D>();
        try
        {
            var bark = BarkMaterial(species);
            var leaves = species.HasLeaves ? LeavesMaterial(species) : null;
            var lod0 = MeshOf(root, path, $"{species.Name}_lod0", species, bark, leaves);
            var lod1 = species.HasLod1 ? MeshOf(root, path, $"{species.Name}_lod1", species, bark, leaves) : null;
            return new Model(lod0, lod1);
        }
        finally
        {
            root.Free();
        }
    }

    private static Mesh MeshOf(Node root, string path, string nodeName, TreeSpecies species, Material bark, Material? leaves)
    {
        var mesh = (root.FindChild(nodeName, true, false) as MeshInstance3D)?.Mesh
            ?? throw new InvalidOperationException($"Podklad {path} neobsahuje sieť {nodeName}.");
        bool leavesFound = false;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            bool isLeaves = mesh.SurfaceGetMaterial(surface)?.ResourceName == LeavesSurface;
            if (isLeaves && leaves == null)
            {
                throw new InvalidOperationException($"Podklad {path}: druh {species.Name} nemá textúru lístia, ale sieť {nodeName} má plochu lístia.");
            }

            mesh.SurfaceSetMaterial(surface, isLeaves ? leaves : bark);
            leavesFound |= isLeaves;
        }

        if (leaves != null && !leavesFound)
        {
            throw new InvalidOperationException($"Podklad {path}: sieť {nodeName} nemá plochu lístia (materiál „{LeavesSurface}“).");
        }

        return mesh;
    }

    private Material BarkMaterial(TreeSpecies species)
    {
        _barkShader ??= LoadShader(BarkShaderPath);
        var material = new ShaderMaterial { Shader = _barkShader };
        material.SetShaderParameter("albedo_tex", LoadTexture(species.BarkTexture));
        material.SetShaderParameter("normal_tex", LoadTexture(species.BarkNormal));
        material.SetShaderParameter("bark_tint", species.BarkTint);
        material.SetShaderParameter("model_height", (float)species.ModelHeight);
        return material;
    }

    private Material LeavesMaterial(TreeSpecies species)
    {
        _leavesShader ??= LoadShader(LeavesShaderPath);
        var material = new ShaderMaterial { Shader = _leavesShader };
        material.SetShaderParameter("albedo_tex", LoadTexture(species.LeafTexture!));
        material.SetShaderParameter("leaf_tint", species.LeafTint);
        material.SetShaderParameter("model_height", (float)species.ModelHeight);
        material.SetShaderParameter("crown_base", species.CrownBase);
        material.SetShaderParameter("crown_top", species.CrownTop);
        return material;
    }

    private static Shader LoadShader(string path) =>
        GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Shader {path} sa nedá načítať.");

    private static Texture2D LoadTexture(string file)
    {
        string path = $"{Root}/{file}";
        return GD.Load<Texture2D>(path)
            ?? throw new InvalidOperationException($"Podklad {path} sa nedá načítať; spusti hru cez spusti.sh, ktorý podklady naimportuje.");
    }

    private sealed record Model(Mesh Lod0, Mesh? Lod1);
}
