using System;
using System.Collections.Generic;
using Godot;

namespace Kontraband.Game;

// Model auta z podkladu game/assets/car: karoséria, sklá a štyri kolesá. Podklad je iba na disku režiséra (v repozitári
// ho niet), preto CarVisual ide k modelu iba keď existuje; inak ostáva doterajšia karoséria. Materiály sa priraďujú z kódu
// podľa mena plochy v podklade, farby a lesk sú tu. Osi modelu: zem je y = 0, predok −Z, počiatok kolies v ich strede.
public partial class CarModel : Node3D
{
    public const string ScenePath = "res://assets/car/car.gltf";
    private const string TyreTexturePath = "res://assets/car/tyre.jpg";
    private const string ShaderPath = "res://shaders/car_paint.gdshader";
    // Pred kód skla sa vloží táto definícia, takže sklo je priehľadné (car_paint.gdshader).
    private const string GlassDefine = "#define CAR_GLASS\n";
    // Náhradné auto bez modelu: karoséria má farbu z vrcholov a podiel špiny z alfy vrcholu.
    internal const string VertexColourDefine = "#define CAR_VERTEX_COLOUR\n";
    private static readonly Dictionary<string, Shader> Shaders = new();

    // Názvy parametrov shaderu: StringName sa z textu vytvára pri každom volaní, preto sa vytvorí iba raz.
    internal static readonly StringName CarInverseParam = "car_inverse";
    internal static readonly StringName BodyParam = "body";
    internal static readonly StringName ZonesParam = "zones";
    private static readonly StringName EmissionColourParam = "emission_colour";
    private static readonly StringName EmissionEnergyParam = "emission_energy";

    private const string BodyNode = "body";
    private const string GlassNode = "glass";
    // Poradie ako kolesá jadra: ľavé predné, pravé predné, ľavé zadné, pravé zadné.
    private static readonly string[] WheelNodes = ["wheel_front_left", "wheel_front_right", "wheel_rear_left", "wheel_rear_right"];

    private const string PaintSurface = "paint";
    private const string HeadlampSurface = "headlamp";
    private const string TaillampSurface = "taillamp";

    // Svietivosť svetiel (násobok farby): zapnuté svetlomety, zadné svetlá pri svetlách a pri brzdení.
    private const float HeadlampEnergy = 1.5f;
    private const float TaillampEnergyLights = 0.6f;
    private const float TaillampEnergyBrake = 3.0f;
    private static readonly Vector3 HeadlampGlow = new(1.0f, 0.92f, 0.75f);
    private static readonly Vector3 TaillampGlow = new(1.0f, 0.04f, 0.02f);

    // Kamera z kapoty: miesto v osiach modelu tesne nad kapotou pred spodkom predného skla (mimo kabíny) a sklon nadol (°),
    // aby kapota zaberala dolnú štvrtinu obrazu; rovno by ju tvarom nosa vidno nebolo.
    private static readonly Vector3 HoodCameraInModel = new(0, 1.05f, -1.30f);
    private const float HoodCameraPitchDegrees = 8;

    // Evidenčné čísla vpredu a vzadu: biely plech bez textu 0.52 × 0.11 m na prednom a zadnom nárazníku (osi modelu).
    private const string PlateSurface = "plate";
    private static readonly Vector3 PlateSize = new(0.52f, 0.11f, 0.004f);
    private static readonly Vector3 FrontPlateInModel = new(0, 0.34f, -2.10f);
    private static readonly Vector3 RearPlateInModel = new(0, 0.40f, 2.075f);

    // Materiály plôch podľa mena v podklade; farby sú lineárne. Dirt je podiel špiny: svetlá najviac 60 %, sklo 25 %, interiér nič.
    internal readonly record struct SurfaceLook(
        Vector3 Colour, float Roughness, float Metallic = 0, float Clearcoat = 0, float Peel = 0, float Alpha = 1, bool Tyre = false, float Dirt = 1);

    // Plochy podľa mena; WheelBlur z nich berie farbu, kovovosť a drsnosť ráfika.
    internal static readonly Dictionary<string, SurfaceLook> Looks = new()
    {
        [PaintSurface] = new(new Vector3(0.24f, 0.02f, 0.018f), 0.32f, Clearcoat: 0.6f, Peel: 0.02f),
        ["plastic"] = new(new Vector3(0.03f, 0.03f, 0.03f), 0.75f),
        ["interior"] = new(new Vector3(0.05f, 0.05f, 0.05f), 0.85f, Dirt: 0),
        ["chrome"] = new(new Vector3(0.45f, 0.45f, 0.45f), 0.35f, Metallic: 0.8f),
        ["black_glass"] = new(new Vector3(0.01f, 0.01f, 0.012f), 0.15f, Dirt: 0.25f),
        [GlassNode] = new(new Vector3(0.02f, 0.025f, 0.025f), 0.08f, Alpha: 0.55f, Dirt: 0.25f),
        [HeadlampSurface] = new(new Vector3(0.75f, 0.75f, 0.72f), 0.12f, Metallic: 0.4f, Dirt: 0.6f),
        [TaillampSurface] = new(new Vector3(0.25f, 0.008f, 0.008f), 0.2f, Dirt: 0.6f),
        ["indicator"] = new(new Vector3(0.35f, 0.10f, 0.01f), 0.25f, Dirt: 0.6f),
        ["rim"] = new(new Vector3(0.35f, 0.35f, 0.35f), 0.45f, Metallic: 0.7f),
        ["rim_dark"] = new(new Vector3(0.06f, 0.06f, 0.06f), 0.6f, Metallic: 0.5f),
        ["tyre"] = new(new Vector3(0.25f, 0.25f, 0.25f), 0.9f, Tyre: true),
        [PlateSurface] = new(new Vector3(0.72f, 0.72f, 0.70f), 0.45f),
    };

    // Kľúč materiálu je meno plochy; kolesá majú vlastný materiál na každé koleso (index), lebo zóna špiny je pre každé svoja.
    private readonly Dictionary<string, ShaderMaterial> _materials = new();
    private readonly MeshInstance3D[] _wheels = new MeshInstance3D[WheelNodes.Length];
    // Rozmazaný disk každého kolesa (krytie pri rýchlom točení); stojí v osiach kolesa, bez otáčania.
    private readonly WheelBlur[] _blur = new WheelBlur[WheelNodes.Length];
    private readonly Vector3 _shift;
    private readonly float _wheelScale;
    private readonly float _groundY;
    private readonly IReadOnlyList<Vector3> _rest;
    private readonly Vector3[] _headlamps;
    private readonly Vector3[] _taillamps;
    private Texture2D? _tyreTexture;
    private bool _headlightsOn;
    private bool _braking;
    private DirtSent _dirtSent;

    // Model sa používa iba s grafikou a keď je podklad na disku; v --headless je doterajšia karoséria (rýchlejšie, bez zdrojov).
    public static bool IsAvailable => DisplayServer.GetName() != "headless" && ResourceLoader.Exists(ScenePath);

    // rest: pokojové polohy kolies z jadra v osiach auta (počiatok v ťažisku); tyreRadius a cg z konfigurácie auta.
    // Karoséria sa posunie tak, aby stred medzi nápravami modelu sedel so stredom kolies z jadra a jej zem bola cg pod
    // ťažiskom (pri inom polomere kolesa o rozdiel vyššie). Kolesá sú na polohách z jadra, s mierkou podľa polomeru.
    public CarModel(IReadOnlyList<Vector3> rest, float tyreRadius, float cg)
    {
        ArgumentNullException.ThrowIfNull(rest);
        if (rest.Count != WheelNodes.Length)
        {
            throw new ArgumentException("Pokojové polohy kolies musia byť štyri.", nameof(rest));
        }

        // Zem je v osiach auta na −výške ťažiska; od nej sa počíta výška špiny.
        _groundY = -cg;
        _rest = rest;
        var scene = GD.Load<PackedScene>(ScenePath)
            ?? throw new InvalidOperationException($"Podklad {ScenePath} sa nedá načítať; spusti hru cez spusti.sh, ktorý podklady naimportuje.");
        var root = scene.Instantiate<Node3D>();
        try
        {
            var body = TakeMesh(root, BodyNode);
            var glass = TakeMesh(root, GlassNode);
            for (int i = 0; i < _wheels.Length; i++)
            {
                _wheels[i] = TakeMesh(root, WheelNodes[i]);
            }

            float modelRadius = _wheels[0].Mesh.GetAabb().Size.Y / 2;
            if (!(modelRadius > 0.01f))
            {
                throw new InvalidOperationException($"Podklad {ScenePath}: pneumatika má nulový polomer.");
            }

            float modelMidZ = (_wheels[0].Position.Z + _wheels[2].Position.Z) / 2;
            float restMidZ = (rest[0].Z + rest[1].Z + rest[2].Z + rest[3].Z) / 4;
            _shift = new Vector3(0, -cg + (tyreRadius - modelRadius), restMidZ - modelMidZ);
            _wheelScale = tyreRadius / modelRadius;

            body.Position = _shift;
            glass.Position = _shift;
            glass.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            AddChild(body);
            AddChild(glass);
            foreach (var wheel in _wheels)
            {
                wheel.Scale = Vector3.One * _wheelScale;
                AddChild(wheel);
            }

            ApplyMaterials(body, -1);
            ApplyMaterials(glass, -1);
            AddPlate(body, FrontPlateInModel);
            AddPlate(body, RearPlateInModel);
            for (int i = 0; i < _wheels.Length; i++)
            {
                ApplyMaterials(_wheels[i], i);
                // Ľavé kolesá sú v osiach auta na −X, takže vonkajšia strana je −X; pravé na +X.
                float outward = rest[i].X < 0 ? -1 : 1;
                _blur[i] = new WheelBlur(WheelBlur.BuildProfile(_wheels[i], outward), outward);
                AddChild(_blur[i]);
            }

            _headlamps = LampCentres(body, HeadlampSurface, modelMidZ, front: true);
            _taillamps = LampCentres(body, TaillampSurface, modelMidZ, front: false);
        }
        finally
        {
            root.Free();
        }

        SetLamps(false, false);
    }

    // Miesta svetlometov v osiach auta (počiatok v ťažisku): ľavý a pravý.
    public IReadOnlyList<Vector3> HeadlampPositions => _headlamps;

    // Miesta zadných svetiel v osiach auta: ľavé a pravé.
    public IReadOnlyList<Vector3> TaillampPositions => _taillamps;

    // Poloha a natočenie kamery z kapoty v osiach auta.
    public Transform3D HoodCamera =>
        new(new Basis(Vector3.Right, Mathf.DegToRad(-HoodCameraPitchDegrees)), HoodCameraInModel + _shift);

    // Svetlomety a zadné svetlá: zapnutie ich rozsvieti, zadné svetlá svietia slabšie pri svetlách a silnejšie pri brzdení.
    public void SetLamps(bool headlights, bool brake)
    {
        _headlightsOn = headlights;
        _braking = brake;
        SetLampEmission(_materials[HeadlampSurface], _materials[TaillampSurface], headlights, brake);
    }

    // Žiara svetiel pre dva materiály (model aj náhradné auto).
    internal static void SetLampEmission(ShaderMaterial head, ShaderMaterial tail, bool headlights, bool brake)
    {
        head.SetShaderParameter(EmissionColourParam, HeadlampGlow);
        head.SetShaderParameter(EmissionEnergyParam, headlights ? HeadlampEnergy : 0f);
        tail.SetShaderParameter(EmissionColourParam, TaillampGlow);
        tail.SetShaderParameter(EmissionEnergyParam, brake ? TaillampEnergyBrake : headlights ? TaillampEnergyLights : 0f);
    }

    // Špina poslaná materiálom naposledy. Posiela sa znova, až keď sa karoséria alebo niektorá zóna zmení o viac ako 0,001
    // od poslednej poslanej hodnoty (aj návrat na nulu). Nový objekt začína neposlaný, takže sa pošle pri prvom snímku a po stavbe.
    internal struct DirtSent
    {
        private const float Tolerance = 0.001f;
        private bool _sent;
        private float _body;
        private Vector4 _zones;

        // Vráti true, ak sa majú hodnoty poslať, a zapamätá si ich.
        public bool Changed(float body, Vector4 zones)
        {
            if (_sent
                && Math.Abs(body - _body) <= Tolerance
                && Math.Abs(zones.X - _zones.X) <= Tolerance
                && Math.Abs(zones.Y - _zones.Y) <= Tolerance
                && Math.Abs(zones.Z - _zones.Z) <= Tolerance
                && Math.Abs(zones.W - _zones.W) <= Tolerance)
            {
                return false;
            }

            _sent = true;
            _body = body;
            _zones = zones;
            return true;
        }
    }

    // Vzhľad, stav svetiel a špina v tomto snímku. Inverzia auta ide všetkým materiálom v každom snímku; špina (body, zones)
    // iba vtedy, keď sa zmenila (DirtSent); svetlá sa menia iba pri zmene.
    public void Update(Transform3D car, bool headlights, bool brake, float body, Vector4 zones)
    {
        if (headlights != _headlightsOn || brake != _braking)
        {
            SetLamps(headlights, brake);
        }

        var inverse = car.AffineInverse();
        bool sendDirt = _dirtSent.Changed(body, zones);
        foreach (var material in _materials.Values)
        {
            material.SetShaderParameter(CarInverseParam, inverse);
            if (sendDirt)
            {
                material.SetShaderParameter(BodyParam, body);
                material.SetShaderParameter(ZonesParam, zones);
            }
        }

        if (sendDirt)
        {
            _blur[0].SetZone(zones.X);
            _blur[1].SetZone(zones.Y);
            _blur[2].SetZone(zones.Z);
            _blur[3].SetZone(zones.W);
        }
    }

    // Koleso na polohe a otočení z jadra, s mierkou podľa polomeru. Rozmazaný disk stojí na natočení volantom (steer) bez
    // otáčania a dostane rýchlosť otáčania (rad/s), z ktorej sa určí krytie.
    public void PoseWheel(int index, Basis orientation, Basis steer, Vector3 position, double spinRate)
    {
        _wheels[index].Transform = new Transform3D(orientation.Scaled(Vector3.One * _wheelScale), position);
        _blur[index].Pose(steer.Scaled(Vector3.One * _wheelScale), position, spinRate);
    }

    // Evidenčné číslo je pri karosérii (posúva sa s ňou); tieň nevrhá, je malé.
    private void AddPlate(MeshInstance3D body, Vector3 position)
    {
        body.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = PlateSize },
            Position = position,
            MaterialOverride = MaterialFor(PlateSurface),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    private static MeshInstance3D TakeMesh(Node root, string name)
    {
        var node = root.FindChild(name, true, false) as MeshInstance3D
            ?? throw new InvalidOperationException($"Podklad {ScenePath} neobsahuje sieť {name}.");
        node.GetParent().RemoveChild(node);
        node.Owner = null;
        return node;
    }

    // Každej ploche siete sa priradí materiál podľa mena z podkladu; neznáme meno je chyba, aby sa nič nezobrazilo naslepo.
    // wheel je index kolesa (0 až 3) pre sieť kolesa, inak −1.
    private void ApplyMaterials(MeshInstance3D node, int wheel)
    {
        var mesh = node.Mesh;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            string name = mesh.SurfaceGetMaterial(surface)?.ResourceName ?? "";
            if (!Looks.ContainsKey(name))
            {
                throw new InvalidOperationException($"Podklad {ScenePath}: sieť {node.Name} má plochu s neznámym materiálom „{name}“.");
            }

            node.SetSurfaceOverrideMaterial(surface, MaterialFor(name, wheel));
        }
    }

    private ShaderMaterial MaterialFor(string name, int wheel = -1)
    {
        string key = wheel < 0 ? name : $"{name}/{wheel}";
        if (_materials.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var look = Looks[name];
        var material = NewMaterial(
            name == GlassNode ? GlassDefine : "", look.Colour, look.Roughness, look.Metallic, look.Dirt, _groundY, _rest, wheel);
        material.ResourceName = name;
        material.SetShaderParameter("clearcoat", look.Clearcoat);
        material.SetShaderParameter("peel", look.Peel);
        material.SetShaderParameter("alpha", look.Alpha);
        if (look.Tyre)
        {
            _tyreTexture ??= GD.Load<Texture2D>(TyreTexturePath)
                ?? throw new InvalidOperationException($"Podklad {TyreTexturePath} sa nedá načítať; spusti hru cez spusti.sh, ktorý podklady naimportuje.");
            material.SetShaderParameter("albedo_tex", _tyreTexture);
        }

        _materials[key] = material;
        return material;
    }

    // Materiál plochy s daným shaderom (define: "" karoséria, CAR_GLASS sklo, CAR_VERTEX_COLOUR náhradné auto), farbou,
    // drsnosťou a podielom špiny. Stav okolia auta (výška zeme, kolesá) sa nastaví rovnako pre model aj náhradné auto.
    internal static ShaderMaterial NewMaterial(
        string define, Vector3 colour, float roughness, float metallic, float dirtShare, float groundY, IReadOnlyList<Vector3> wheels, int wheel = -1)
    {
        var material = new ShaderMaterial { Shader = PaintShader(define) };
        material.SetShaderParameter("base_colour", colour);
        material.SetShaderParameter("roughness", roughness);
        material.SetShaderParameter("metallic", metallic);
        material.SetShaderParameter("dirt_share", dirtShare);
        if (wheel >= 0)
        {
            material.SetShaderParameter("dirt_wheel", wheel);
        }

        ConfigureDirt(material, groundY, wheels);
        return material;
    }

    // Výška zeme a stredy kolies v osiach auta; zmenia sa iba pri novom tvare auta, takže sa nastavia pri stavbe.
    internal static void ConfigureDirt(ShaderMaterial material, float groundY, IReadOnlyList<Vector3> wheels)
    {
        material.SetShaderParameter("ground_y", groundY);
        for (int i = 0; i < WheelNodes.Length; i++)
        {
            material.SetShaderParameter($"wheel{i}", wheels[i]);
        }
    }

    // Shader karosérie s definíciou na začiatku (prázdna = bez definície); každá varianta sa načíta iba raz.
    internal static Shader PaintShader(string define)
    {
        if (!Shaders.TryGetValue(define, out var shader))
        {
            var source = GD.Load<Shader>(ShaderPath)
                ?? throw new InvalidOperationException($"Shader {ShaderPath} sa nedá načítať.");
            shader = define.Length == 0 ? source : new Shader { Code = define + source.Code };
            Shaders[define] = shader;
        }

        return shader;
    }

    // Stred svetla na jednej strane auta: obálka bodov plochy v danej polovici (predok alebo zadok) a na strane podľa x,
    // v osiach auta. Berie sa z vrcholov siete, takže model nemá miesta svetiel zapísané v kóde.
    private Vector3[] LampCentres(MeshInstance3D body, string surfaceName, float modelMidZ, bool front)
    {
        var mesh = body.Mesh;
        int surface = -1;
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
        {
            if (mesh.SurfaceGetMaterial(i)?.ResourceName == surfaceName)
            {
                surface = i;
                break;
            }
        }

        if (surface < 0)
        {
            throw new InvalidOperationException($"Podklad {ScenePath}: sieť {BodyNode} nemá plochu „{surfaceName}“.");
        }

        var vertices = mesh.SurfaceGetArrays(surface)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var centres = new Vector3[2];
        for (int side = 0; side < 2; side++)
        {
            bool any = false;
            var low = Vector3.Zero;
            var high = Vector3.Zero;
            foreach (var v in vertices)
            {
                if ((v.Z < modelMidZ) != front || (v.X < 0) != (side == 0))
                {
                    continue;
                }

                low = any ? low.Min(v) : v;
                high = any ? high.Max(v) : v;
                any = true;
            }

            if (!any)
            {
                throw new InvalidOperationException(
                    $"Podklad {ScenePath}: plocha „{surfaceName}“ nemá {(front ? "predné" : "zadné")} svetlo na {(side == 0 ? "ľavej" : "pravej")} strane.");
            }

            centres[side] = (low + high) / 2 + _shift;
        }

        return centres;
    }
}
