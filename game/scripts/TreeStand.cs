using System;
using System.Collections.Generic;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Stromy v lese: modely druhov z game/assets/trees (buk, hrab, smrek, jedľa, holý a suchý strom). Stromy sa zoskupia do buniek
// 16 × 16 m a v každej je pre druh MultiMesh s podrobnou sieťou (do TreeNear od kamery) a MultiMesh s jednoduchšou sieťou
// (od TreeNear do TreeFar). Dosahy sú z kvality grafiky a ApplyQuality ich nastaví na existujúcich uzloch.
// Tieň do TreeShadow vrhá jednoduchá sieť v samostatnom uzle s plným materiálom, kreslené uzly tieň nevrhajú.
// Každý strom má vlastné teleso na kolíziu. Zvalený strom nie je v MultiMesh, je to samostatný uzol, ktorý padá za 1.2 s.
// V --headless sa siete nevytvárajú, iba kolízie.
public partial class TreeStand : Node3D
{
    // Výber sa berie od zeme do 2.5 m; os kmeňa pre navijak je vo výške 0.5 m.
    private const double PickHeight = 2.5;
    private const double AnchorHeight = 0.5;
    // Teleso stromu je valec výšky 4 m, stojí na zemi.
    private const double ColliderHeight = 4;
    private const double MinPickReach = 28;
    private const double PickMargin = 10;
    private const double FallSeconds = 1.2;

    private const double CellSize = 16;
    // Hysteréza (m) prechodu medzi podrobnou a jednoduchou sieťou a na konci dosahu.
    private const float RangeMargin = 2;
    // Rezerva obalu skupiny na vietor (m): najväčší výkyv kôry a lístia (wind_strength 0,1) je 0,1 · 6 · 1,4 · 1,33 ≈ 1,1 m.
    private const float WindMargin = 1.1f;
    // Vrstva 2 je stromy: auto na ne naráža, lúč kamery ich ignoruje.
    private const uint TreeLayer = 2;

    // Nulová mierka skryje inštanciu, lebo MultiMesh jednu inštanciu inak skryť nevie.
    private static readonly Transform3D Hidden = new(Basis.FromScale(Vector3.Zero), Vector3.Zero);

    private readonly IReadOnlyList<TreeSpot> _spots;
    private readonly double[] _baseHeights;
    private readonly TreeSpecies[] _species;
    // Báza stromu (mierka, natočenie, náklon) a poloha jeho päty vo svete.
    private readonly Basis[] _bases;
    private readonly Vector3[] _roots;
    private readonly CollisionShape3D[] _shapes;
    // Kde je strom v MultiMesh; bez grafiky prázdne.
    private readonly Slot[] _slots;
    private readonly TreeModels? _models;
    // Spoločný plný materiál tieňových uzlov: bez alfa výrezu, dvojstranný.
    private readonly Material? _shadowMaterial;
    // Uzly podľa úlohy: podrobná sieť (do TreeNear), jednoduchá sieť (od TreeNear do TreeFar) a tieň (do TreeShadow).
    private readonly List<MultiMeshInstance3D> _nearNodes = new();
    private readonly List<MultiMeshInstance3D> _farNodes = new();
    private readonly List<MultiMeshInstance3D> _shadowNodes = new();
    private readonly Dictionary<int, FallenTree> _fallen = new();

    public TreeStand(IReadOnlyList<TreeSpot> spots, DeformableGround ground)
    {
        ArgumentNullException.ThrowIfNull(spots);
        ArgumentNullException.ThrowIfNull(ground);
        _spots = spots;
        int count = spots.Count;
        _baseHeights = new double[count];
        _species = new TreeSpecies[count];
        _bases = new Basis[count];
        _roots = new Vector3[count];
        _shapes = new CollisionShape3D[count];
        _slots = new Slot[count];
        // Siete a materiály sa načítajú tu, nie v _Ready, aby chyba prišla do Main a Main ju ohlási po slovensky.
        _models = DisplayServer.GetName() != "headless" ? new TreeModels() : null;
        if (_models != null)
        {
            _shadowMaterial = new StandardMaterial3D { CullMode = BaseMaterial3D.CullModeEnum.Disabled, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        }

        for (int i = 0; i < count; i++)
        {
            var spot = spots[i];
            double baseHeight = ground.BaseHeight(spot.X, spot.Z);
            _baseHeights[i] = baseHeight;
            var species = TreeSpecies.Pick(i, spot);
            _species[i] = species;
            _bases[i] = species.BasisFor(i, spot.Height);
            _roots[i] = new Vector3((float)spot.X, (float)baseHeight, (float)spot.Z);
            _shapes[i] = AddBody(spot, baseHeight);
        }

        if (_models != null)
        {
            BuildVisuals(_models);
        }
    }

    public TreeSpot Spot(int index)
    {
        CheckIndex(index);
        return _spots[index];
    }

    // Os kmeňa vo výške 0.5 m nad zemou.
    public Vector3 AnchorOf(int index)
    {
        CheckIndex(index);
        var spot = _spots[index];
        return new Vector3((float)spot.X, (float)(_baseHeights[index] + AnchorHeight), (float)spot.Z);
    }

    public bool IsStanding(int index)
    {
        CheckIndex(index);
        return !_fallen.ContainsKey(index);
    }

    // Teleso stromu na kolíziu: stojaci strom ho má, zvalený nie.
    public bool HasCollision(int index)
    {
        CheckIndex(index);
        return !_shapes[index].Disabled;
    }

    // Stojaci strom, ktorého os je najbližšie k niektorému z hákov, a to najviac do maxDistance; inak null.
    public int? NearestInReach(Vector3 frontHook, Vector3 rearHook, double maxDistance)
    {
        int? best = null;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < _spots.Count; i++)
        {
            if (_fallen.ContainsKey(i))
            {
                continue;
            }

            var anchor = AnchorOf(i);
            double distance = Math.Min(anchor.DistanceTo(frontHook), anchor.DistanceTo(rearHook));
            if (distance <= maxDistance && distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    // Vyberie stojaci strom, ktorého kmeň (úsečka od zeme do 2.5 m) je na obrazovke najbližšie ku kliknutiu.
    // Dosah je väčší z 28 px a polovice šírky kmeňa na obrazovke + 10 px; stromy za kamerou a ďalej než maxDistance od auta sa nevyberú.
    public int? Pick(Camera3D camera, Vector2 screen, Vector3 carPosition, double maxDistance)
    {
        ArgumentNullException.ThrowIfNull(camera);
        Vector3 right = camera.GlobalBasis.X;
        int? best = null;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < _spots.Count; i++)
        {
            if (_fallen.ContainsKey(i))
            {
                continue;
            }

            var anchor = AnchorOf(i);
            if (anchor.DistanceTo(carPosition) > maxDistance)
            {
                continue;
            }

            var spot = _spots[i];
            var root = new Vector3((float)spot.X, (float)_baseHeights[i], (float)spot.Z);
            var top = root + Vector3.Up * (float)PickHeight;
            if (camera.IsPositionBehind(root) || camera.IsPositionBehind(top))
            {
                continue;
            }

            var rootScreen = camera.UnprojectPosition(root);
            var topScreen = camera.UnprojectPosition(top);
            double distance = DistanceToSegment(screen, rootScreen, topScreen);
            // Šírka kmeňa na obrazovke: rozdiel bodov na osi posunutých o polomer do oboch strán v smere pravej strany kamery.
            var leftEdge = camera.UnprojectPosition(anchor - right * (float)spot.Radius);
            var rightEdge = camera.UnprojectPosition(anchor + right * (float)spot.Radius);
            double halfWidth = leftEdge.DistanceTo(rightEdge) / 2;
            double reach = Math.Max(MinPickReach, halfWidth + PickMargin);
            if (distance <= reach && distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    // Strom padne v smere direction (vodorovný vektor) za 1.2 s. Kolízia sa vypne, jeho inštancie v MultiMesh (v podrobnej aj
    // jednoduchej sieti) dostanú nulovú mierku a strom sa postaví ako samostatný uzol z podrobnej siete s tými istými materiálmi
    // a natočením, ktorý sa otáča okolo päty.
    public void Fell(int index, Vector3 direction)
    {
        CheckIndex(index);
        var horizontal = new Vector3(direction.X, 0, direction.Z);
        if (horizontal.LengthSquared() < 1e-6f)
        {
            throw new ArgumentException("Smer pádu musí byť vodorovný a nenulový.", nameof(direction));
        }

        if (_fallen.ContainsKey(index))
        {
            return;
        }

        var root = _roots[index];
        var pivot = new Node3D { Transform = new Transform3D(Basis.Identity, root) };
        if (_models != null)
        {
            pivot.AddChild(new MeshInstance3D { Mesh = _models.Lod0(_species[index]), Transform = new Transform3D(_bases[index], Vector3.Zero) });
        }

        AddChild(pivot);
        SetSlot(index, Hidden);
        _shapes[index].Disabled = true;
        _fallen[index] = new FallenTree(pivot, Vector3.Up.Cross(horizontal.Normalized()), root);
    }

    // Všetky zvalené stromy vrátia pôvodné inštancie a kolíziu; ich padnuté uzly zmiznú.
    public void RestoreAll()
    {
        foreach (var (index, fallen) in _fallen)
        {
            fallen.Pivot.QueueFree();
            SetSlot(index, _slots[index].Rest);
            _shapes[index].Disabled = false;
        }

        _fallen.Clear();
    }

    public override void _Process(double delta)
    {
        foreach (var fallen in _fallen.Values)
        {
            if (fallen.Elapsed >= FallSeconds)
            {
                continue;
            }

            fallen.Elapsed = Math.Min(fallen.Elapsed + delta, FallSeconds);
            double t = fallen.Elapsed / FallSeconds;
            // Padá zrýchlene: uhol rastie s druhou mocninou času a na konci je 90°.
            fallen.Pivot.Transform = new Transform3D(new Basis(fallen.Axis, (float)(Math.PI / 2 * t * t)), fallen.Root);
        }
    }

    // Nastaví transformáciu stromu v oboch sieťach jeho skupiny.
    private void SetSlot(int index, Transform3D transform)
    {
        var slot = _slots[index];
        slot.Near?.SetInstanceTransform(slot.Index, transform);
        slot.Far?.SetInstanceTransform(slot.Index, transform);
    }

    // Stromy sa zoskupia po bunkách a druhoch; každá skupina má MultiMesh pre podrobnú a pre jednoduchú sieť.
    private void BuildVisuals(TreeModels models)
    {
        var groups = new Dictionary<(int Cx, int Cz, TreeSpecies Species), List<int>>();
        for (int i = 0; i < _spots.Count; i++)
        {
            var key = ((int)Math.Floor(_spots[i].X / CellSize), (int)Math.Floor(_spots[i].Z / CellSize), _species[i]);
            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<int>();
                groups[key] = list;
            }

            list.Add(i);
        }

        foreach (var (key, list) in groups)
        {
            AddGroup(models, key.Species, list);
        }
    }

    private void AddGroup(TreeModels models, TreeSpecies species, List<int> trees)
    {
        var nearMesh = models.Lod0(species);
        var farMesh = models.Lod1(species);
        var box = farMesh == null ? nearMesh.GetAabb() : nearMesh.GetAabb().Merge(farMesh.GetAabb());
        // Uzol stojí v strede svojich stromov, aby dosah kreslenia sedel s ich polohou.
        var centre = Vector3.Zero;
        foreach (int tree in trees)
        {
            centre += _roots[tree];
        }

        centre /= trees.Count;
        var buffer = new float[trees.Count * 12];
        Aabb bounds = default;
        bool first = true;
        var rests = new Transform3D[trees.Count];
        for (int k = 0; k < trees.Count; k++)
        {
            var rest = new Transform3D(_bases[trees[k]], _roots[trees[k]] - centre);
            rests[k] = rest;
            WriteTransform(buffer, k, rest);
            for (int corner = 0; corner < 8; corner++)
            {
                var point = rest * box.GetEndpoint(corner);
                bounds = first ? new Aabb(point, Vector3.Zero) : bounds.Expand(point);
                first = false;
            }
        }

        bounds = bounds.Grow(WindMargin);
        // Podrobná sieť kreslí do TreeNear, jednoduchá od TreeNear do TreeFar, obe bez tieňov. Tieň vrhá samostatný uzol do
        // TreeShadow: jednoduchá sieť s plným (nie alfa) materiálom, takže sa v mape tieňov nečíta žiadna textúra listov.
        // Dosahy nastaví ApplyQuality, uzly sa stavajú len raz.
        var near = NewMultiMesh(nearMesh, trees.Count, buffer);
        _nearNodes.Add(AddNode(near, centre, bounds, GeometryInstance3D.ShadowCastingSetting.Off));
        MultiMesh? far = null;
        if (farMesh != null)
        {
            far = NewMultiMesh(farMesh, trees.Count, buffer);
            _farNodes.Add(AddNode(far, centre, bounds, GeometryInstance3D.ShadowCastingSetting.Off));
        }

        _shadowNodes.Add(AddNode(far ?? near, centre, bounds, GeometryInstance3D.ShadowCastingSetting.ShadowsOnly, _shadowMaterial));

        for (int k = 0; k < trees.Count; k++)
        {
            _slots[trees[k]] = new Slot(near, far, k, rests[k]);
        }
    }

    private static MultiMesh NewMultiMesh(Mesh mesh, int count, float[] buffer) => new()
    {
        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
        Mesh = mesh,
        InstanceCount = count,
        Buffer = buffer,
    };

    // Jeden uzol so zadanou MultiMesh; rozsah vzdialeností nastaví ApplyQuality. Prechod medzi sieťami je skok s hysterézou,
    // nie prelínanie. Ten istý MultiMesh má viac uzlov (kreslenie a tieň), takže Fell a RestoreAll ho menia naraz vo všetkých.
    private MultiMeshInstance3D AddNode(MultiMesh multimesh, Vector3 centre, Aabb bounds, GeometryInstance3D.ShadowCastingSetting shadow,
        Material? material = null)
    {
        var node = new MultiMeshInstance3D
        {
            Multimesh = multimesh,
            Position = centre,
            CustomAabb = bounds,
            CastShadow = shadow,
            MaterialOverride = material,
        };
        AddChild(node);
        return node;
    }

    // Kvalita (F3): dosahy existujúcich uzlov. Podrobná sieť končí na TreeNear, jednoduchá je od TreeNear do TreeFar a tieň
    // končí na TreeShadow. Uzly sa nestavajú nanovo.
    public void ApplyQuality(GraphicsLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);
        float near = (float)level.TreeNear;
        foreach (var node in _nearNodes)
        {
            node.VisibilityRangeEnd = near;
            node.VisibilityRangeEndMargin = RangeMargin;
        }

        foreach (var node in _farNodes)
        {
            node.VisibilityRangeBegin = near;
            node.VisibilityRangeBeginMargin = RangeMargin;
            node.VisibilityRangeEnd = (float)level.TreeFar;
            node.VisibilityRangeEndMargin = RangeMargin;
        }

        foreach (var node in _shadowNodes)
        {
            node.VisibilityRangeEnd = (float)level.TreeShadow;
            node.VisibilityRangeEndMargin = RangeMargin;
        }
    }

    private static void WriteTransform(float[] buffer, int index, Transform3D transform)
    {
        var basis = transform.Basis;
        var origin = transform.Origin;
        int o = index * 12;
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
    }

    private CollisionShape3D AddBody(TreeSpot spot, double baseHeight)
    {
        var shape = new CollisionShape3D
        {
            Shape = new CylinderShape3D { Radius = (float)spot.Radius, Height = (float)ColliderHeight },
        };
        var body = new StaticBody3D
        {
            Position = new Vector3((float)spot.X, (float)(baseHeight + ColliderHeight / 2), (float)spot.Z),
            CollisionLayer = TreeLayer,
            CollisionMask = 0,
        };
        body.AddChild(shape);
        AddChild(body);
        return shape;
    }

    private void CheckIndex(int index)
    {
        if ((uint)index >= (uint)_spots.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    private static double DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float lengthSquared = ab.LengthSquared();
        float t = lengthSquared > 0 ? Math.Clamp((point - a).Dot(ab) / lengthSquared, 0f, 1f) : 0f;
        return (point - (a + ab * t)).Length();
    }

    // Miesto stromu v MultiMesh podrobnej (Near) a jednoduchej (Far) siete: poradie a pôvodná transformácia voči uzlu skupiny.
    private readonly record struct Slot(MultiMesh? Near, MultiMesh? Far, int Index, Transform3D Rest);

    private sealed record FallenTree(Node3D Pivot, Vector3 Axis, Vector3 Root)
    {
        public double Elapsed { get; set; }
    }
}
