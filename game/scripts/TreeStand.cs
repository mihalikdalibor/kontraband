using System;
using System.Collections.Generic;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Stromy v lese. Kmene, ihličnanové kužele a listnáčové koruny sú tri MultiMesh; každý strom má vlastné teleso na kolíziu.
// Zvalený strom nie je v MultiMesh, je to samostatný uzol, ktorý padá za 1.2 s.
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

    // Ihličnan: kužele začínajú 2.8 m nad zemou (metre), polomer 0.11 H (H je výška stromu), kmeň končí vnútri koruny (0.8 H).
    // Listnáč: holý kmeň do 0.62 H, riedka koruna okolo 0.72 H, polomer 0.2 H vodorovne a 0.16 H zvisle.
    private const double ConiferCrownBase = 2.8;
    private const double ConiferCrownRadius = 0.11;
    private const double ConiferTrunkTop = 0.8;
    private const double BroadleafTrunkTop = 0.62;
    private const double BroadleafCrownCentre = 0.72;
    private const double BroadleafCrownRadius = 0.2;
    private const double BroadleafCrownHeight = 0.16;

    private const int TrunkSides = 7;
    private const int ConeSides = 7;
    // Vrstva 2 je stromy: auto na ne naráža, lúč kamery ich ignoruje.
    private const uint TreeLayer = 2;

    private const int PartCount = 3;
    private const int TrunkPart = 0;
    private const int ConiferPart = 1;
    private const int BroadleafPart = 2;

    // Nulová mierka skryje inštanciu, lebo MultiMesh jednu inštanciu inak skryť nevie.
    private static readonly Transform3D Hidden = new(Basis.FromScale(Vector3.Zero), Vector3.Zero);

    private readonly IReadOnlyList<TreeSpot> _spots;
    private readonly double[] _baseHeights;
    private readonly bool[] _broadleaf;
    private readonly CollisionShape3D[] _shapes;
    private readonly MultiMesh[] _parts = new MultiMesh[PartCount];
    // Pôvodné transformácie inštancií, aby ich RestoreAll mohol vrátiť.
    private readonly Transform3D[][] _rest = new Transform3D[PartCount][];
    private readonly Dictionary<int, FallenTree> _fallen = new();
    private readonly Mesh _trunkMesh;
    private readonly Mesh _coniferMesh;
    private readonly Mesh _broadleafMesh;
    private readonly Material _trunkMaterial;
    private readonly Material _coniferMaterial;
    private readonly Material _broadleafMaterial;

    public TreeStand(IReadOnlyList<TreeSpot> spots, DeformableGround ground)
    {
        ArgumentNullException.ThrowIfNull(spots);
        ArgumentNullException.ThrowIfNull(ground);
        _spots = spots;
        int count = spots.Count;
        _baseHeights = new double[count];
        _broadleaf = new bool[count];
        _shapes = new CollisionShape3D[count];

        _trunkMesh = new CylinderMesh { TopRadius = 1, BottomRadius = 1, Height = 1, RadialSegments = TrunkSides };
        _coniferMesh = BuildConiferMesh();
        _broadleafMesh = new SphereMesh { Radius = 1, Height = 2, RadialSegments = 6, Rings = 4 };
        _trunkMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.24f, 0.20f, 0.17f), Roughness = 0.95f };
        _coniferMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.10f, 0.24f, 0.13f), Roughness = 0.95f };
        _broadleafMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.20f, 0.24f, 0.12f), Roughness = 0.95f };

        Mesh[] meshes = [_trunkMesh, _coniferMesh, _broadleafMesh];
        Material[] materials = [_trunkMaterial, _coniferMaterial, _broadleafMaterial];
        for (int part = 0; part < PartCount; part++)
        {
            _rest[part] = new Transform3D[count];
            _parts[part] = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = meshes[part],
                InstanceCount = count,
            };
            AddChild(new MultiMeshInstance3D { Multimesh = _parts[part], MaterialOverride = materials[part] });
        }

        for (int i = 0; i < count; i++)
        {
            var spot = spots[i];
            double baseHeight = ground.BaseHeight(spot.X, spot.Z);
            _baseHeights[i] = baseHeight;
            bool broadleaf = IsBroadleaf(i);
            _broadleaf[i] = broadleaf;
            var shape = ShapeOf(spot, broadleaf);
            var root = new Vector3((float)spot.X, (float)baseHeight, (float)spot.Z);
            SetRest(i, TrunkPart, Shift(shape.Trunk, root));
            SetRest(i, broadleaf ? BroadleafPart : ConiferPart, Shift(shape.Crown, root));
            SetRest(i, broadleaf ? ConiferPart : BroadleafPart, Hidden);
            _shapes[i] = AddBody(spot, baseHeight);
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

    // Strom padne v smere direction (vodorovný vektor) za 1.2 s. Kolízia sa vypne, jeho inštancie v MultiMesh dostanú
    // nulovú mierku a kmeň s korunou sa stavia ako samostatný uzol, ktorý sa otáča okolo päty.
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

        var spot = _spots[index];
        bool broadleaf = _broadleaf[index];
        var shape = ShapeOf(spot, broadleaf);
        var root = new Vector3((float)spot.X, (float)_baseHeights[index], (float)spot.Z);

        var pivot = new Node3D { Transform = new Transform3D(Basis.Identity, root) };
        pivot.AddChild(new MeshInstance3D { Mesh = _trunkMesh, MaterialOverride = _trunkMaterial, Transform = shape.Trunk });
        pivot.AddChild(new MeshInstance3D
        {
            Mesh = broadleaf ? _broadleafMesh : _coniferMesh,
            MaterialOverride = broadleaf ? _broadleafMaterial : _coniferMaterial,
            Transform = shape.Crown,
        });
        AddChild(pivot);

        for (int part = 0; part < PartCount; part++)
        {
            _parts[part].SetInstanceTransform(index, Hidden);
        }

        _shapes[index].Disabled = true;
        _fallen[index] = new FallenTree(pivot, Vector3.Up.Cross(horizontal.Normalized()), root);
    }

    // Všetky zvalené stromy vrátia pôvodné inštancie a kolíziu; ich padnuté uzly zmiznú.
    public void RestoreAll()
    {
        foreach (var (index, fallen) in _fallen)
        {
            fallen.Pivot.QueueFree();
            for (int part = 0; part < PartCount; part++)
            {
                _parts[part].SetInstanceTransform(index, _rest[part][index]);
            }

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

    private void SetRest(int index, int part, Transform3D transform)
    {
        _rest[part][index] = transform;
        _parts[part].SetInstanceTransform(index, transform);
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

    // Tretina stromov je holý listnáč. Výber je pevný podľa poradia, takže sa rozdelí rovnomerne a dá zopakovať.
    private static bool IsBroadleaf(int index)
    {
        unchecked
        {
            uint hash = (uint)index * 2654435761u;
            return (hash >> 16) % 3 == 0;
        }
    }

    // Miestne transformácie kmeňa a koruny: päta je v počiatku, os Y ide nahor.
    private static TreeShape ShapeOf(TreeSpot spot, bool broadleaf)
    {
        double height = spot.Height;
        double trunkTop = (broadleaf ? BroadleafTrunkTop : ConiferTrunkTop) * height;
        var trunk = new Transform3D(
            Basis.FromScale(new Vector3((float)spot.Radius, (float)trunkTop, (float)spot.Radius)),
            new Vector3(0, (float)(trunkTop / 2), 0));
        if (broadleaf)
        {
            double radius = BroadleafCrownRadius * height;
            var crown = new Transform3D(
                Basis.FromScale(new Vector3((float)radius, (float)(BroadleafCrownHeight * height), (float)radius)),
                new Vector3(0, (float)(BroadleafCrownCentre * height), 0));
            return new TreeShape(trunk, crown);
        }

        double coneRadius = ConiferCrownRadius * height;
        var cones = new Transform3D(
            Basis.FromScale(new Vector3((float)coneRadius, (float)(height - ConiferCrownBase), (float)coneRadius)),
            new Vector3(0, (float)ConiferCrownBase, 0));
        return new TreeShape(trunk, cones);
    }

    private static Transform3D Shift(Transform3D local, Vector3 root) => new(local.Basis, local.Origin + root);

    // Dva kužele nad sebou v jednotkovej mierke: spodný od podstavy s polomerom 1 do výšky 0.75, horný od 0.3 do 1.0 s polomerom 0.6.
    private static ArrayMesh BuildConiferMesh()
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        AddCone(tool, 0, 0.75, 1);
        AddCone(tool, 0.3, 1.0, 0.6);
        return tool.Commit();
    }

    private static void AddCone(SurfaceTool tool, double baseY, double apexY, double baseRadius)
    {
        double height = apexY - baseY;
        var apex = new Vector3(0, (float)apexY, 0);
        var centre = new Vector3(0, (float)baseY, 0);
        for (int k = 0; k < ConeSides; k++)
        {
            // Plášť je rovný: normála je kolmá na sklon v strede steny.
            double middle = 2 * Math.PI * (k + 0.5) / ConeSides;
            tool.SetNormal(new Vector3((float)(height * Math.Cos(middle)), (float)baseRadius, (float)(height * Math.Sin(middle))).Normalized());
            // Godot má prednú stranu v smere hodinových ručičiek, takže vrcholy idú tak, aby vonkajšia strana bola predná.
            var a = RingPoint(k, baseY, baseRadius);
            var b = RingPoint(k + 1, baseY, baseRadius);
            tool.AddVertex(a);
            tool.AddVertex(b);
            tool.AddVertex(apex);
            tool.SetNormal(Vector3.Down);
            tool.AddVertex(centre);
            tool.AddVertex(b);
            tool.AddVertex(a);
        }
    }

    private static Vector3 RingPoint(int k, double y, double radius)
    {
        double angle = 2 * Math.PI * k / ConeSides;
        return new Vector3((float)(radius * Math.Cos(angle)), (float)y, (float)(radius * Math.Sin(angle)));
    }

    private static double DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float lengthSquared = ab.LengthSquared();
        float t = lengthSquared > 0 ? Math.Clamp((point - a).Dot(ab) / lengthSquared, 0f, 1f) : 0f;
        return (point - (a + ab * t)).Length();
    }

    private readonly record struct TreeShape(Transform3D Trunk, Transform3D Crown);

    private sealed record FallenTree(Node3D Pivot, Vector3 Axis, Vector3 Root)
    {
        public double Elapsed { get; set; }
    }
}
