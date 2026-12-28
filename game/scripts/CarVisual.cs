using System;
using System.Collections.Generic;
using Godot;
using Kontraband.Physics;
using static Kontraband.Game.GodotConvert;

namespace Kontraband.Game;

// Vzhľad auta: model z podkladu (CarModel), a keď ho niet alebo ide hra bez grafiky, vlastná karoséria s podbehmi, kabína
// a kolesá. Je to samostatný uzol, počiatok je ťažisko, takže sa dá presne porovnať s jadrom. Auto nemá logo ani názov značky.
public partial class CarVisual : Node3D
{
    // Skupina, v ktorej je vzhľad auta; kamera z nej berie miesto kapoty.
    public const string Group = "car_visual";

    // Od tohto brzdenia (0 až 1) svietia brzdové svetlá.
    private const double BrakeLightThreshold = 0.05;

    private const float TyreWidth = 0.175f;
    private const float RimRadius = 0.18f;
    private const float BodyHalfWidth = 0.82f;
    // Podbeh: výrez v boku je kruh okolo osi kolesa; vnútorná plocha siaha 0.30 m od boku dovnútra.
    private const float ArchCutRadius = 0.36f;
    private const float ArchDepth = 0.30f;
    private const int CutSegments = 48;
    private const int ArchSegments = 24;
    // Spodok medzi kolesami nesiaha k bokom, aby nezakrýval kolesá; pás medzi podbehmi sa uzavrie zvlášť.
    private const float UnderbodyHalfWidth = 0.5f;
    // Rovný spodok profilu (výška nad zemou) a hrany pod UnderHeight tvoria spodok.
    private const float BottomHeight = 0.17f;
    private const float UnderHeight = 0.33f;
    // Spodných 0.25 m karosérie je zaprášených.
    private const double DirtHeight = 0.25;

    // Bočný profil trupu (z, výška nad zemou) v poradí okolo obrysu; obrys je konvexný.
    private static readonly (float Z, float H)[] Profile =
    [
        (-1.92f, 0.30f), (-1.93f, 0.62f), (-1.80f, 0.72f), (-0.95f, 0.92f), (1.55f, 0.95f),
        (2.18f, 0.92f), (2.22f, 0.40f), (2.20f, 0.32f), (1.30f, 0.17f), (-0.90f, 0.17f),
    ];

    private static readonly Color Paint = new(0.50f, 0.13f, 0.11f);
    private static readonly Color Dirt = new(0.30f, 0.22f, 0.14f);
    // Sklo má alfu 0.25: to je podiel špiny na skle, ktorý shader dostane z vrcholu (náhradné auto).
    private static readonly Color Glass = new(0.06f, 0.07f, 0.08f, 0.25f);
    private static readonly Color Arch = new(0.03f, 0.03f, 0.03f);
    private static readonly Color Chrome = new(0.42f, 0.42f, 0.44f);
    private static readonly Color HeadLight = new(0.95f, 0.95f, 0.88f);
    private static readonly Color TailLight = new(0.70f, 0.05f, 0.04f);
    // Svetlá sa špinia najviac na 60 % (ako v CarModel).
    private const float LampDirt = 0.6f;

    private readonly CarBody _car;
    private readonly DirtModel _dirt;
    private readonly ParamSet _look;
    private readonly Node3D[] _wheels = new Node3D[4];
    private readonly CarModel? _model;
    // Materiály náhradného auta (karoséria, svetlá, kolesá); bez modelu sa im nastavuje špina a inverzia auta.
    private readonly List<ShaderMaterial> _fallback = new();
    private CarModel.DirtSent _fallbackDirt;
    private ShaderMaterial? _headLamp;
    private ShaderMaterial? _tailLamp;
    private CarLights? _lights;

    // Špina čerpá z DirtModel; look dáva hodnoty svetiel (headlight.energy). Obe sú od Main.
    public CarVisual(CarBody car, VehicleConfig config, DirtModel dirt, ParamSet look)
    {
        ArgumentNullException.ThrowIfNull(car);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(dirt);
        ArgumentNullException.ThrowIfNull(look);
        _car = car;
        _dirt = dirt;
        _look = look;
        float cg = (float)config.BodyCgHeight;
        AddToGroup(Group);

        var rest = new Vector3[4];
        for (int i = 0; i < rest.Length; i++)
        {
            rest[i] = RestPosition(car, i);
        }

        if (CarModel.IsAvailable)
        {
            _model = new CarModel(rest, (float)config.TyreRadius, cg);
            AddChild(_model);
            AddLights(_model.HeadlampPositions, _model.TaillampPositions);
            return;
        }

        // Náhradné auto: karoséria s farbou z vrcholov (variant shadera), svetlá a kolesá majú vlastné materiály s tou istou špinou.
        float groundY = -cg;
        var bodyPaint = CarModel.NewMaterial(CarModel.VertexColourDefine, Vector3.One, 0.6f, 0, 1, groundY, rest);
        _fallback.Add(bodyPaint);
        AddChild(BuildBody(cg, rest, bodyPaint));
        _headLamp = FallbackPaint(Linear(HeadLight), 0.2f, LampDirt, -1);
        _tailLamp = FallbackPaint(Linear(TailLight), 0.2f, LampDirt, -1);
        AddChild(BuildLamp(cg, true));
        AddChild(BuildLamp(cg, false));
        AddLights(
            new[] { HeadAt(-1, cg), HeadAt(1, cg) },
            new[] { TailAt(-1, cg), TailAt(1, cg) });

        var rubber = new Color(0.07f, 0.07f, 0.07f);
        var rim = new Color(0.80f, 0.81f, 0.83f);
        var hole = new Color(0.02f, 0.02f, 0.02f);
        for (int i = 0; i < 4; i++)
        {
            _wheels[i] = BuildWheel(
                i,
                (float)config.TyreRadius,
                FallbackPaint(Linear(rubber), 0.9f, 1, i),
                FallbackPaint(Linear(rim), 0.4f, 1, i),
                FallbackPaint(Linear(hole), 0.8f, 1, i));
            AddChild(_wheels[i]);
        }

        ShaderMaterial FallbackPaint(Vector3 colour, float roughness, float share, int wheel)
        {
            var material = CarModel.NewMaterial("", colour, roughness, 0, share, groundY, rest, wheel);
            _fallback.Add(material);
            return material;
        }
    }

    // Model auta z podkladu; bez neho (chýba podklad, --headless) je null a kreslí sa náhradné auto.
    public CarModel? Model => _model;

    // Svetlomety sú zapnuté (kláves L); ovláda ich hra, model ich rozsvieti a svetlá v scéne sa zapnú.
    public bool Headlights { get; set; }

    // Poloha a natočenie kamery z kapoty v osiach auta, ak je model; inak null a kamera berie svoju pevnú polohu.
    public Transform3D? HoodCamera => _model?.HoodCamera;

    // Vzhľad kolesa: najprv natočenie volantom okolo zvislej osi, potom otočenie okolo osi kolesa (X).
    // Natočenie je kladné doprava: predné koleso pri volante doprava smeruje k +X.
    public static Basis WheelBasis(WheelPose pose) => SteerBasis(pose) * new Basis(Vector3.Right, (float)-pose.SpinAngle);

    // Len natočenie volantom, bez otáčania kolesa; rozmazaný disk kolesa sa podľa neho natáča, ale netočí.
    public static Basis SteerBasis(WheelPose pose) => new Basis(Vector3.Up, (float)-pose.SteerAngle);

    public override void _Process(double delta)
    {
        var transform = _car.VisualTransform;
        GlobalTransform = transform;
        for (int i = 0; i < _wheels.Length; i++)
        {
            var pose = _car.GetVisualWheel(i);
            if (_model != null)
            {
                _model.PoseWheel(i, WheelBasis(pose), SteerBasis(pose), ToGodot(pose.LocalPosition), _car.Vehicle.GetWheel(i).SpinRate);
            }
            else
            {
                _wheels[i].Transform = new Transform3D(WheelBasis(pose), ToGodot(pose.LocalPosition));
            }
        }

        bool brake = _car.Vehicle.Inputs.Brake > BrakeLightThreshold;
        float body = (float)_dirt.Body;
        var zones = new Vector4((float)_dirt.Zone(0), (float)_dirt.Zone(1), (float)_dirt.Zone(2), (float)_dirt.Zone(3));
        if (_model != null)
        {
            _model.Update(transform, Headlights, brake, body, zones);
        }
        else
        {
            UpdateFallback(transform, brake, body, zones);
        }

        _lights?.Set(Headlights, brake);
    }

    // Náhradné auto: každý materiál dostane inverziu auta (pre špinu) a stav špiny; svetlá svietia ako na modeli.
    private void UpdateFallback(Transform3D transform, bool brake, float body, Vector4 zones)
    {
        var inverse = transform.AffineInverse();
        bool sendDirt = _fallbackDirt.Changed(body, zones);
        foreach (var material in _fallback)
        {
            material.SetShaderParameter(CarModel.CarInverseParam, inverse);
            if (sendDirt)
            {
                material.SetShaderParameter(CarModel.BodyParam, body);
                material.SetShaderParameter(CarModel.ZonesParam, zones);
            }
        }

        if (_headLamp != null && _tailLamp != null)
        {
            CarModel.SetLampEmission(_headLamp, _tailLamp, Headlights, brake);
        }
    }

    // Svetlá v scéne (CarLights); v --headless sa nevytvárajú a ostáva len stav Headlights.
    private void AddLights(IReadOnlyList<Vector3> heads, IReadOnlyList<Vector3> tails)
    {
        if (DisplayServer.GetName() == "headless")
        {
            return;
        }

        _lights = new CarLights(heads, tails, _look);
        AddChild(_lights);
    }

    // Stredy svetiel náhradného auta v osiach auta; side je −1 ľavé, 1 pravé. Miesta sa zhodujú s plochami svetiel.
    private static Vector3 HeadAt(int side, float cg) => new(side * 0.52f, 0.56f - cg, -1.93f);

    private static Vector3 TailAt(int side, float cg) => new(side * 0.56f, 0.62f - cg, 2.21f);

    // Barva zo sRGB do lineárnej (pre shader); mocnina 2.2 na náhradnom aute stačí.
    private static Vector3 Linear(Color colour) => new(Mathf.Pow(colour.R, 2.2f), Mathf.Pow(colour.G, 2.2f), Mathf.Pow(colour.B, 2.2f));

    // Svetlá náhradného auta: predná a zadná dvojica obdĺžnikov, každá s vlastným materiálom (žiara podľa stavu).
    private MeshInstance3D BuildLamp(float cg, bool front)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        var half = front ? new Vector3(0.14f, 0.04f, 0.02f) : new Vector3(0.15f, 0.06f, 0.02f);
        foreach (int side in new[] { -1, 1 })
        {
            AddBox(tool, front ? HeadAt(side, cg) : TailAt(side, cg), half, Colors.White);
        }

        return new MeshInstance3D
        {
            Mesh = tool.Commit(),
            MaterialOverride = front ? _headLamp : _tailLamp,
        };
    }

    // Pokojová poloha kolesa: aktuálna poloha bez pruženia, takže podbehy stoja na karosérii.
    private static Vector3 RestPosition(CarBody car, int index)
    {
        var pose = car.Vehicle.GetWheelPose(index);
        double travel = car.Vehicle.GetWheel(index).SuspensionTravel;
        return ToGodot(new Vec3(pose.LocalPosition.X, pose.LocalPosition.Y - travel, pose.LocalPosition.Z));
    }

    // Karoséria náhradného auta: farba z vrcholov, alfa vrcholu je podiel špiny (sklo 0.25); svetlá sú zvlášť (BuildLamp).
    private static MeshInstance3D BuildBody(float cg, Vector3[] rest, Material paint)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        // Vnútro karosérie a kabíny: podľa neho sa otáča smer stien (Godot má prednú stranu v smere hodinových ručičiek).
        var interior = new Vector3(0, 0.5f - cg, 0.15f);

        int count = Profile.Length;
        for (int i = 0; i < count; i++)
        {
            var a = Profile[i];
            var b = Profile[(i + 1) % count];
            float half = a.H < UnderHeight && b.H < UnderHeight ? UnderbodyHalfWidth : BodyHalfWidth;
            AddQuad(
                tool,
                Point(-half, a, cg),
                Point(half, a, cg),
                Point(half, b, cg),
                Point(-half, b, cg),
                interior,
                PaintAt((a.H + b.H) / 2));
        }

        AddSideWalls(tool, cg, rest);
        AddUnderbodySkirt(tool, cg, rest, interior);
        for (int i = 0; i < rest.Length; i++)
        {
            AddArch(tool, rest[i], cg, i % 2 == 0 ? -BodyHalfWidth : BodyHalfWidth);
        }

        // Kabína: lichobežník z dvoch obdĺžnikov; strecha je vo farbe auta, ostatné steny sú tmavé sklo.
        var lowerY = 0.93f - cg;
        var upperY = 1.42f - cg;
        var lfl = new Vector3(-0.75f, lowerY, -0.85f);
        var lfr = new Vector3(0.75f, lowerY, -0.85f);
        var lrr = new Vector3(0.75f, lowerY, 1.60f);
        var lrl = new Vector3(-0.75f, lowerY, 1.60f);
        var ufl = new Vector3(-0.60f, upperY, -0.15f);
        var ufr = new Vector3(0.60f, upperY, -0.15f);
        var urr = new Vector3(0.60f, upperY, 1.10f);
        var url = new Vector3(-0.60f, upperY, 1.10f);
        var cabinInterior = new Vector3(0, (lowerY + upperY) / 2, 0.375f);
        AddQuad(tool, lfl, lfr, ufr, ufl, cabinInterior, Glass);
        AddQuad(tool, lfr, lrr, urr, ufr, cabinInterior, Glass);
        AddQuad(tool, lrr, lrl, url, urr, cabinInterior, Glass);
        AddQuad(tool, lrl, lfl, ufl, url, cabinInterior, Glass);
        AddQuad(tool, ufl, ufr, urr, url, cabinInterior, Paint);

        // Nárazníky; svetlá sú zvlášť (BuildLamp), aby svietili.
        AddBox(tool, new Vector3(0, 0.24f - cg, -1.95f), new Vector3(0.74f, 0.06f, 0.06f), Chrome);
        AddBox(tool, new Vector3(0, 0.26f - cg, 2.25f), new Vector3(0.74f, 0.07f, 0.05f), Chrome);

        return new MeshInstance3D
        {
            Mesh = tool.Commit(),
            MaterialOverride = paint,
        };
    }

    // Bočné steny: obrys profilu bez kruhových výrezov podbehov (otvorené dolu). Ľavá strana sa vystrihne
    // a pravá je zrkadlovo rovnaká; výrezy idú z pokojových polôh ľavých kolies (indexy 0 a 2).
    private static void AddSideWalls(SurfaceTool tool, float cg, Vector3[] rest)
    {
        var wall = new Vector2[Profile.Length];
        for (int i = 0; i < Profile.Length; i++)
        {
            wall[i] = new Vector2(Profile[i].Z, Profile[i].H);
        }

        var pieces = new List<Vector2[]> { wall };
        foreach (int wheel in new[] { 0, 2 })
        {
            var cut = Circle(rest[wheel].Z, rest[wheel].Y + cg, ArchCutRadius, CutSegments);
            var next = new List<Vector2[]>();
            foreach (var piece in pieces)
            {
                foreach (var part in Geometry2D.ClipPolygons(piece, cut))
                {
                    next.Add(part);
                }
            }

            pieces = next;
        }

        foreach (var piece in pieces)
        {
            int[] triangles = Geometry2D.TriangulatePolygon(piece);
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                var a = piece[triangles[t]];
                var b = piece[triangles[t + 1]];
                var c = piece[triangles[t + 2]];
                double height = (a.Y + b.Y + c.Y) / 3;
                foreach (float side in new[] { -BodyHalfWidth, BodyHalfWidth })
                {
                    AddTriangle(tool, WallPoint(side, a, cg), WallPoint(side, b, cg), WallPoint(side, c, cg), new Vector3(Math.Sign(side), 0, 0), PaintAt(height));
                }
            }
        }
    }

    // Spodok medzi podbehmi: pás od kraja spodku ku kolesám, aby pod autom nebola diera bokom. Medzi kolesami sa
    // nerozlieza, takže kolesá sú z pod auta vidieť.
    private static void AddUnderbodySkirt(SurfaceTool tool, float cg, Vector3[] rest, Vector3 interior)
    {
        float frontHalf = ArchHalfWidth(rest[0], cg);
        float rearHalf = ArchHalfWidth(rest[2], cg);
        // Rovná časť spodku je medzi zadnou a prednou hranou profilu.
        float flatFront = Profile[9].Z;
        float flatRear = Profile[8].Z;
        float z0 = Math.Max(rest[0].Z + frontHalf, flatFront);
        float z1 = Math.Min(rest[2].Z - rearHalf, flatRear);
        if (z1 <= z0)
        {
            return;
        }

        float y = BottomHeight - cg;
        foreach (float side in new[] { -1f, 1f })
        {
            float x0 = side * UnderbodyHalfWidth;
            float x1 = side * BodyHalfWidth;
            AddQuad(tool, new(x0, y, z0), new(x1, y, z0), new(x1, y, z1), new(x0, y, z1), interior, Dirt);
        }
    }

    // Polovica výrezu v spodnej rovine: vzdialenosť od osi kolesa k spodku, kde kruh pretína rovný spodok.
    private static float ArchHalfWidth(Vector3 centre, float cg)
    {
        double dh = centre.Y + cg - BottomHeight;
        return (float)Math.Sqrt(Math.Max(0, ArchCutRadius * ArchCutRadius - dh * dh));
    }

    // Podbeh: polovica valca okolo osi kolesa, od boku 0.30 m dovnútra, vnútorný koniec uzavretý. Vidno cez výrez v boku.
    // Oblúk ide od spodku vpravo cez vrch k spodku vľavo; je tmavý, aby sa koleso čítalo ako jeho súčasť.
    private static void AddArch(SurfaceTool tool, Vector3 centre, float cg, float side)
    {
        float hc = centre.Y + cg;
        double start = Math.Asin(Math.Clamp((BottomHeight - hc) / ArchCutRadius, -1, 1));
        double end = Math.PI - start;
        float xInner = side - Math.Sign(side) * ArchDepth;
        var inner = new Vector3(xInner, centre.Y, centre.Z);
        var sideNormal = new Vector3(Math.Sign(side), 0, 0);

        for (int k = 0; k < ArchSegments; k++)
        {
            double a0 = start + (end - start) * k / ArchSegments;
            double a1 = start + (end - start) * (k + 1) / ArchSegments;
            // Vnútorná plocha patrí osi, takže jej vonkajšia strana smeruje k osi kolesa.
            double mid = (a0 + a1) / 2;
            var towardAxis = new Vector3(0, -(float)Math.Sin(mid), -(float)Math.Cos(mid));
            var o0 = ArchPoint(centre, a0, side);
            var o1 = ArchPoint(centre, a1, side);
            var i0 = ArchPoint(centre, a0, xInner);
            var i1 = ArchPoint(centre, a1, xInner);
            AddTriangle(tool, o0, o1, i1, towardAxis, Arch);
            AddTriangle(tool, o0, i1, i0, towardAxis, Arch);
            AddTriangle(tool, inner, i0, i1, sideNormal, Arch);
        }
    }

    private static Vector3 ArchPoint(Vector3 centre, double angle, float x) =>
        new(x, centre.Y + ArchCutRadius * (float)Math.Sin(angle), centre.Z + ArchCutRadius * (float)Math.Cos(angle));

    // Koleso: pneumatika, svetlý disk a päť tmavých otvorov na vonkajšej strane, aby bolo vidieť otáčanie.
    private static Node3D BuildWheel(int index, float radius, Material rubber, Material rim, Material hole)
    {
        // Párne koleso je vľavo (−X), nepárne vpravo (+X); disk a otvory sú na strane od stredu auta.
        float side = index % 2 == 0 ? -1 : 1;
        float face = side * (TyreWidth / 2);
        var axle = new Vector3(0, 0, 90);
        var wheel = new Node3D();
        wheel.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = TyreWidth },
            RotationDegrees = axle,
            MaterialOverride = rubber,
        });
        // Vonkajšia plocha disku je 5 mm pred bokom pneumatiky.
        wheel.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = RimRadius, BottomRadius = RimRadius, Height = 0.005f },
            RotationDegrees = axle,
            Position = new Vector3(face + side * 0.0025f, 0, 0),
            MaterialOverride = rim,
        });
        for (int k = 0; k < 5; k++)
        {
            double angle = 2 * Math.PI * k / 5;
            wheel.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.025f, Height = 0.002f },
                RotationDegrees = axle,
                Position = new Vector3(face + side * 0.005f, (float)(0.11 * Math.Cos(angle)), (float)(0.11 * Math.Sin(angle))),
                MaterialOverride = hole,
            });
        }

        return wheel;
    }

    private static Vector2[] Circle(double centreZ, double centreH, float radius, int segments)
    {
        var points = new Vector2[segments];
        for (int k = 0; k < segments; k++)
        {
            double angle = 2 * Math.PI * k / segments;
            points[k] = new Vector2((float)(centreZ + radius * Math.Cos(angle)), (float)(centreH + radius * Math.Sin(angle)));
        }

        return points;
    }

    private static Vector3 Point(float x, (float Z, float H) profile, float cg) => new(x, profile.H - cg, profile.Z);

    // Bod bočnej steny: súradnice (z, výška nad zemou) premietnuté do roviny x.
    private static Vector3 WallPoint(float x, Vector2 p, float cg) => new(x, p.Y - cg, p.X);

    private static Color PaintAt(double height) => height < DirtHeight ? Dirt : Paint;

    // Stena konvexného telesa: normála sa otočí von od vnútra, takže sa netreba starať o poradie vrcholov.
    private static void AddQuad(SurfaceTool tool, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 interior, Color colour)
    {
        var centre = (a + b + c + d) / 4;
        var normal = (b - a).Cross(c - a).Normalized();
        if (normal.Dot(centre - interior) < 0)
        {
            normal = -normal;
        }

        AddTriangle(tool, a, b, c, normal, colour);
        AddTriangle(tool, a, c, d, normal, colour);
    }

    // Kváder s osami v smere súradníc; centre je vnútro a polovičné rozmery sú half.
    internal static void AddBox(SurfaceTool tool, Vector3 centre, Vector3 half, Color colour)
    {
        float x0 = centre.X - half.X;
        float x1 = centre.X + half.X;
        float y0 = centre.Y - half.Y;
        float y1 = centre.Y + half.Y;
        float z0 = centre.Z - half.Z;
        float z1 = centre.Z + half.Z;
        AddQuad(tool, new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1), new(x1, y0, z1), centre, colour);
        AddQuad(tool, new(x0, y0, z0), new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0), centre, colour);
        AddQuad(tool, new(x0, y1, z0), new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, z0), centre, colour);
        AddQuad(tool, new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1), new(x0, y0, z1), centre, colour);
        AddQuad(tool, new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1), centre, colour);
        AddQuad(tool, new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0), new(x1, y0, z0), centre, colour);
    }

    // Godot má prednú stranu v smere hodinových ručičiek: vektor (b − a) × (c − a) má smerovať dovnútra telesa,
    // preto sa trojuholník otočí, ak smeruje von. Normála vrcholov je vonkajšia.
    private static void AddTriangle(SurfaceTool tool, Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Color colour)
    {
        if ((b - a).Cross(c - a).Dot(outward) > 0)
        {
            (b, c) = (c, b);
        }

        tool.SetColor(colour);
        tool.SetNormal(outward.Normalized());
        tool.AddVertex(a);
        tool.AddVertex(b);
        tool.AddVertex(c);
    }
}
