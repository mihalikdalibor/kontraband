using System;
using Godot;
using Kontraband.Physics;
using static Kontraband.Game.GodotConvert;

namespace Kontraband.Game;

// Kamera za autom, z kapoty, alebo (len pre snímky) spredu. Sleduje vyhladenú polohu auta, takže sa hýbe spolu s karosériou.
public partial class ChaseCamera : Camera3D
{
    public enum ViewMode
    {
        Chase,
        Hood,
        // Len pre snímku (--shot ... predok): spredu, 45° od auta.
        Front,
    }

    // Kapota: pevne na (0, 0.75, −0.35) od ťažiska; s modelom auta ju určuje model (CarVisual.HoodCamera).
    private static readonly Vector3 HoodOffset = new(0, 0.75f, -0.35f);
    // Bod, na ktorý kamera mieri, nad ťažiskom (m).
    private const float LookHeight = 0.6f;
    // Nad touto rýchlosťou vpred (m/s) sa smer kamery mieša so smerom pohybu, aby bolo vidieť šmyk.
    private const double MotionBlendSpeed = 3;
    private const double MotionBlend = 0.4;
    private const double FovSpeedReference = 40;
    // Zorný uhol sa ohraničí, aby súčet základného uhla a pridania pri rýchlosti nemohol ísť nad 150°.
    private const double MinFov = 1;
    private const double MaxFov = 150;
    // Výška bodu, na ktorý sa kamera díva, sa smie od skutočnej výšky líšiť najviac o toto (m).
    private const double MaxLookLag = 0.5;
    // Kamera nesmie byť nižšie než toto nad terénom (m), ani keď sa skracuje kvôli prekážke.
    private const double MinGroundClearance = 0.4;
    private const double CollisionMargin = 0.1;
    // Radiány na pixel myši; náklon je ohraničený, aby sa kamera nedostala pod zem.
    private const double OrbitSensitivity = 0.008;
    private const double OrbitPitchMin = -0.2;
    private const double OrbitPitchMax = 0.9;
    // Po pustení pravého tlačidla kamera chvíľu ostáva, potom sa vráti za auto.
    private const double OrbitReturnDelay = 2;

    private readonly CarBody _car;
    private readonly IGround _ground;
    private readonly ParamSet _params;
    private ViewMode _mode = ViewMode.Chase;
    private bool _snap = true;
    // Uhol vodorovného smeru od auta ku kamere, vyhladzovaný.
    private double _heading;
    private Vector3 _look;
    private double _orbitYaw;
    private double _orbitPitch;
    private bool _orbiting;
    private double _idleSeconds;

    public ChaseCamera(CarBody car, IGround ground, ParamSet driver)
    {
        ArgumentNullException.ThrowIfNull(car);
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(driver);
        _car = car;
        _ground = ground;
        _params = driver;
    }

    public ViewMode Mode
    {
        get => _mode;
        set
        {
            if (value != _mode)
            {
                _mode = value;
                Snap();
            }
        }
    }

    // Kamera skočí na auto hneď, bez vyhladzovania (po prenesení na stanicu, po zmene pohľadu).
    public void Snap()
    {
        _snap = true;
        _orbitYaw = 0;
        _orbitPitch = 0;
    }

    public override void _Process(double delta)
    {
        if (!(delta > 0))
        {
            return;
        }

        var car = _car.VisualTransform;
        if (_mode == ViewMode.Hood)
        {
            var visual = GetTree().GetFirstNodeInGroup(CarVisual.Group) as CarVisual;
            GlobalTransform = car * (visual?.HoodCamera ?? new Transform3D(Basis.Identity, HoodOffset));
        }
        else
        {
            FollowCar(car, delta);
        }

        double speed = _car.Vehicle.LinearVelocity.Length;
        double fov = _params["camera.fov"] + _params["camera.fovSpeedGain"] * Math.Min(1, speed / FovSpeedReference);
        Fov = (float)Math.Clamp(fov, MinFov, MaxFov);
        _snap = false;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } button:
                _orbiting = button.Pressed;
                break;
            case InputEventMouseMotion motion when _orbiting && _mode == ViewMode.Chase:
                _orbitYaw -= motion.Relative.X * OrbitSensitivity;
                _orbitPitch = Math.Clamp(_orbitPitch - motion.Relative.Y * OrbitSensitivity, OrbitPitchMin, OrbitPitchMax);
                break;
        }
    }

    private void FollowCar(Transform3D car, double delta)
    {
        double distance = _params["camera.distance"];
        double height = _params["camera.height"];
        double lookRate = _params["camera.lookRate"];

        var carPosition = car.Origin;
        var lookPoint = carPosition + Vector3.Up * LookHeight;
        var forward = Horizontal(car.Basis * Vector3.Forward);
        Vector3 direction;
        if (_mode == ViewMode.Front)
        {
            direction = (forward + Horizontal(car.Basis * Vector3.Right)).Normalized();
        }
        else
        {
            direction = SmoothedBehind(forward, delta);
            UpdateOrbit(delta);
        }

        // Os náklonu je kolmá na smer od auta; kladný náklon zdvihne kameru.
        var side = Vector3.Up.Cross(direction);
        var orbit = new Basis(Vector3.Up, (float)_orbitYaw) * new Basis(side, (float)-_orbitPitch);
        var desired = carPosition + orbit * (direction * (float)distance + Vector3.Up * (float)height);
        var position = ClearCollisions(lookPoint, desired);
        double ground = _ground.Sample(position.X, position.Z).Height;
        position.Y = Math.Max(position.Y, (float)(ground + MinGroundClearance));

        // Vodorovne sa kamera díva presne na auto; vyhladzuje sa len výška. Inak by sa bod pri rýchlej jazde
        // zaostával za autom a kamera by sa pozerala dole alebo dozadu.
        double lookStep = _snap ? 1 : 1 - Math.Exp(-lookRate * delta);
        double lookY = _look.Y + (lookPoint.Y - _look.Y) * lookStep;
        lookY = Math.Clamp(lookY, lookPoint.Y - MaxLookLag, lookPoint.Y + MaxLookLag);
        _look = new Vector3(lookPoint.X, (float)lookY, lookPoint.Z);
        GlobalPosition = position;
        LookAt(_look, Vector3.Up);
    }

    // Smer za autom sa exponenciálne blíži k smeru auta; pri rýchlej jazde vpred sa mieša so smerom pohybu.
    private Vector3 SmoothedBehind(Vector3 forward, double delta)
    {
        var heading = forward;
        if (_car.Vehicle.ForwardSpeed > MotionBlendSpeed)
        {
            var motion = ToGodot(_car.Vehicle.LinearVelocity);
            motion.Y = 0;
            if (motion.LengthSquared() > 1e-6f)
            {
                heading = (forward * (float)(1 - MotionBlend) + motion.Normalized() * (float)MotionBlend).Normalized();
            }
        }

        var behind = -heading;
        double target = Math.Atan2(behind.X, behind.Z);
        double step = _snap ? 1 : 1 - Math.Exp(-_params["camera.followRate"] * delta);
        _heading = _snap ? target : _heading + WrapAngle(target - _heading) * step;
        return new Vector3((float)Math.Sin(_heading), 0, (float)Math.Cos(_heading));
    }

    // Pravé tlačidlo otáča kamerou okolo auta; po pustení sa po chvíli vráti za auto.
    private void UpdateOrbit(double delta)
    {
        if (_orbiting)
        {
            _idleSeconds = 0;
            return;
        }

        _idleSeconds += delta;
        if (_idleSeconds <= OrbitReturnDelay)
        {
            return;
        }

        double step = 1 - Math.Exp(-_params["camera.followRate"] * delta);
        _orbitYaw -= _orbitYaw * step;
        _orbitPitch -= _orbitPitch * step;
    }

    // Lúč od bodu nad autom ku kamere; čokoľvek okrem auta ju posunie bližšie k autu.
    private Vector3 ClearCollisions(Vector3 from, Vector3 to)
    {
        var query = PhysicsRayQueryParameters3D.Create(from, to);
        query.Exclude = new Godot.Collections.Array<Rid> { _car.GetRid() };
        // Stromy kameru neposúvajú: lúč vidí iba vrstvu 1 (zem, steny, prekážky).
        query.CollisionMask = 1;
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count == 0)
        {
            return to;
        }

        var point = (Vector3)hit["position"];
        return point + (from - point).Normalized() * (float)CollisionMargin;
    }

    private static Vector3 Horizontal(Vector3 v)
    {
        var flat = new Vector3(v.X, 0, v.Z);
        // Auto kolmo nahor nemá vodorovný smer; vtedy sa berie smer dopredu sveta.
        return flat.LengthSquared() > 1e-6f ? flat.Normalized() : Vector3.Forward;
    }

    private static double WrapAngle(double angle) => angle - 2 * Math.PI * Math.Round(angle / (2 * Math.PI));
}
