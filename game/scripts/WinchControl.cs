using System;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Navijak v hre: pripnutie lana ku stromu, hlásenia, lano a obruč pod kurzorom. Ťah a pretrhnutie počíta jadro (Winch);
// tu sa iba čítajú a kreslia. Pretrhnutý strom sa zvalí smerom k autu.
public partial class WinchControl : Node3D
{
    // Páka pri ťahu kmeňa je výška kotvy nad zemou (m).
    private const double LeverArm = 0.5;
    // Pevnosť dreva sa zadáva v MPa, výpočet ide v Pa.
    private const double PascalsPerMegapascal = 1e6;
    // Obruč je o RingGap (m) širšia než kmeň; stred prstenca torusu je vo vzdialenosti RingCentreRadius jednotiek.
    private const double RingGap = 0.12;
    private const double RingCentreRadius = 0.9;
    private const float RopeRadius = 0.012f;

    private readonly CarBody _car;
    private readonly TreeStand _trees;
    private readonly ParamSet _surfaces;
    private readonly Winch _winch;
    private readonly MeshInstance3D _rope;
    private readonly MeshInstance3D _ring;
    private readonly Material _inReachMaterial;
    private readonly Material _outOfReachMaterial;
    private int? _attachedTree;

    public WinchControl(CarBody car, TreeStand trees, DeformableGround ground, ParamSet surfaces)
    {
        ArgumentNullException.ThrowIfNull(car);
        ArgumentNullException.ThrowIfNull(trees);
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(surfaces);
        _car = car;
        _trees = trees;
        _surfaces = surfaces;
        _winch = car.Vehicle.Winch;

        _rope = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = RopeRadius, BottomRadius = RopeRadius, Height = 1, RadialSegments = 6 },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.55f, 0.15f), Roughness = 0.8f },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        _ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.8f, OuterRadius = 1f },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        _inReachMaterial = new StandardMaterial3D { AlbedoColor = new Color(1f, 0.85f, 0.2f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        _outOfReachMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.2f, 0.15f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        _ring.MaterialOverride = _outOfReachMaterial;
        AddChild(_rope);
        AddChild(_ring);
    }

    // Dosah navijaka (m). Jadro ho neprezrádza, preto ho Main nastavuje z ladenia pred každým krokom sveta.
    public double WinchRange { get; set; }

    // Posledné hlásenie navijaka; zobrazí sa cez MessageShown.
    public string Message { get; private set; } = "";

    // Strom, ku ktorému je lano pripnuté; null, keď nie je.
    public int? AttachedTree => _attachedTree;

    public event Action<string>? MessageShown;

    // Pripne lano k stromu bližšiemu hákom. Pevnosť kotvy je podľa hrúbky stromu, ak nie je zadaná (N).
    // Pri neúspechu sa hlási, či je strom ďaleko alebo príliš blízko.
    public bool TryAttach(int tree, double? strength = null)
    {
        var anchor = GodotConvert.ToCore(_trees.AnchorOf(tree));
        double breaking = strength ?? BreakingForce(_trees.Spot(tree));
        if (_winch.Attach(anchor, breaking))
        {
            _attachedTree = tree;
            // Automatická ručná brzda po stanici by navijak brzdila; pripnutie ju zruší.
            _car.ReleaseAutomaticHandbrake();
            return true;
        }

        double near = NearestHookDistance(anchor);
        Say(near > WinchRange
            ? $"Strom je ďaleko: {ShownNumber.Fixed(near, "F1")} m, dosah {ShownNumber.Significant(WinchRange)} m"
            : "Strom je príliš blízko");
        return false;
    }

    // Navíjanie sa zastaví alebo spustí; bez pripnutého lana nič nerobí.
    public void ToggleWinding()
    {
        if (_winch.Attached)
        {
            _winch.Winding = !_winch.Winding;
        }
    }

    // Odháknutie (X): uvoľní lano a ohlási to.
    public void Release()
    {
        if (!_winch.Attached)
        {
            return;
        }

        _winch.Release();
        _attachedTree = null;
        Say("Navijak odhákaný");
    }

    // Odhákne bez hlásenia, napríklad pri zarovnaní terénu alebo pri návrate na stanicu.
    public void Detach()
    {
        _winch.Release();
        _attachedTree = null;
    }

    // Obruč okolo kmeňa pod kurzorom: žltá, keď sa strom dá pripnúť, inak červená; null obruč skryje.
    public void Hover(int? tree)
    {
        if (tree is not { } index)
        {
            _ring.Visible = false;
            return;
        }

        var anchor = _trees.AnchorOf(index);
        double distance = NearestHookDistance(GodotConvert.ToCore(anchor));
        float scale = (float)((_trees.Spot(index).Radius + RingGap) / RingCentreRadius);
        _ring.Transform = new Transform3D(Basis.FromScale(new Vector3(scale, scale, scale)), anchor);
        _ring.MaterialOverride = InReach(distance) ? _inReachMaterial : _outOfReachMaterial;
        _ring.Visible = true;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_attachedTree is not { } tree || _winch.Attached)
        {
            return;
        }

        // Lano sa uvoľnilo. Iba pretrhnutie zvalí strom; odháknutie cez stanicu alebo zarovnanie je tichý koniec.
        _attachedTree = null;
        if (!_winch.Broken)
        {
            return;
        }

        var pull = GodotConvert.ToGodot(_winch.HookPosition(_winch.AtFront)) - _trees.AnchorOf(tree);
        pull.Y = 0;
        _trees.Fell(tree, pull);
        Say("Strom nevydržal");
    }

    public override void _Process(double delta)
    {
        if (!_winch.Attached || _attachedTree is not { } tree)
        {
            _rope.Visible = false;
            return;
        }

        // Koniec lana na háku sa berie z vykresľovanej polohy auta, takže sa lano hýbe spolu s karosériou medzi krokmi sveta.
        var car = _car.Vehicle;
        var local = car.Orientation.Conjugate().Rotate(_winch.HookPosition(_winch.AtFront) - car.Position);
        var hook = _car.VisualTransform * GodotConvert.ToGodot(local);
        var anchor = _trees.AnchorOf(tree);
        var rope = anchor - hook;
        float length = rope.Length();
        if (length < 1e-3f)
        {
            _rope.Visible = false;
            return;
        }

        var basis = new Basis(new Quaternion(Vector3.Up, rope / length)) * Basis.FromScale(new Vector3(1, length, 1));
        _rope.Transform = new Transform3D(basis, (hook + anchor) * 0.5f);
        _rope.Visible = true;
    }

    private void Say(string text)
    {
        Message = text;
        MessageShown?.Invoke(text);
    }

    // Pevnosť kotvy (N): kmeň ako nosník, pevnosť v ohybe × modul prierezu π·d³/32, delené pákou.
    private double BreakingForce(TreeSpot spot)
    {
        double strength = _surfaces["tree.strength"] * PascalsPerMegapascal;
        double diameter = 2 * spot.Radius;
        return Math.PI / 32 * strength * diameter * diameter * diameter / LeverArm;
    }

    // Vzdialenosť kotvy od bližšieho háku (m), rovnako ako ju počíta Winch.Attach.
    private double NearestHookDistance(Vec3 anchor) =>
        Math.Min((anchor - _winch.HookPosition(true)).Length, (anchor - _winch.HookPosition(false)).Length);

    // Strom sa dá pripnúť, keď je bližší hák v dosahu navijaka a nie príliš blízko (Winch.MinRopeLength).
    private bool InReach(double distance) => distance <= WinchRange && distance > Winch.MinRopeLength;
}
